using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Data;
using NginxManager.Api.Models;

namespace NginxManager.Api.Services;

public sealed record PublishResult(bool Success, int? VersionId, string Version, string Message, string? Config = null);

public sealed class ConfigPublicationService(
    AppDbContext db,
    NginxEnvironmentService environment,
    NginxConfigRenderer renderer,
    AuditService audit,
    ILogger<ConfigPublicationService> logger)
{
    private static readonly SemaphoreSlim OperationLock = new(1, 1);

    public async Task<PublishResult> PreviewAsync(CancellationToken ct = default)
    {
        var settings = await environment.GetSettingsAsync(ct);
        var config = await renderer.RenderAsync(settings, ct);
        return new(true, null, "preview", "配置预览生成成功。", config);
    }

    public async Task<PublishResult> PublishAsync(int? userId, CancellationToken ct = default)
    {
        if (!await OperationLock.WaitAsync(TimeSpan.FromSeconds(1), ct)) return new(false, null, "", "已有运维任务正在执行，请稍后重试。");
        try
        {
            var settings = await environment.GetSettingsAsync(ct);
            EnsureConfigured(settings);
            var config = await renderer.RenderAsync(settings, ct);
            var versionName = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff");
            var versionDir = Path.Combine(settings.NginxRoot, "conf", "nginx-manager", "versions", versionName);
            Directory.CreateDirectory(versionDir);
            var candidate = Path.Combine(versionDir, "nginx.conf");
            await File.WriteAllTextAsync(candidate, config, new UTF8Encoding(false), ct);

            var version = new ConfigVersion
            {
                Version = versionName,
                Mode = "generated",
                Status = "validating",
                ConfigContent = config,
                ModelSnapshotJson = await CreateModelSnapshotAsync(ct),
                CreatedByUserId = userId
            };
            db.ConfigVersions.Add(version);
            await db.SaveChangesAsync(ct);

            var validation = await environment.TestConfigAsync(candidate, ct);
            version.ValidationOutput = $"{validation.Output}\n{validation.Error}".Trim();
            if (!validation.Success)
            {
                version.Status = "failed";
                version.FailureReason = "nginx -t 校验失败";
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("publish", "config", version.Id.ToString(), "failed", version.ValidationOutput, ct);
                return new(false, version.Id, versionName, "候选配置校验失败，线上配置未改变。", config);
            }

            var activePath = Path.GetFullPath(settings.MainConfigPath);
            Directory.CreateDirectory(Path.GetDirectoryName(activePath)!);
            var previous = File.Exists(activePath) ? await File.ReadAllTextAsync(activePath, ct) : null;
            var entry = $"# Managed entry - do not edit\ninclude \"{NginxEnvironmentService.NormalizePath(candidate)}\";\n";
            await AtomicWriteAsync(activePath, entry, ct);

            var status = await environment.GetStatusAsync(ct);
            CommandResult apply;
            if (status.State == "running") apply = await environment.ExecuteActionAsync("reload", ct);
            else apply = new(true, 0, "", "Nginx 当前已停止；配置将在下次启动时生效。");

            if (!apply.Success)
            {
                if (previous is not null) await AtomicWriteAsync(activePath, previous, ct);
                version.Status = "failed";
                version.FailureReason = apply.Error;
                await db.SaveChangesAsync(ct);
                await audit.WriteAsync("publish", "config", version.Id.ToString(), "failed", apply.Error, ct);
                return new(false, version.Id, versionName, "平滑重载失败，已恢复上一配置入口。", config);
            }

            foreach (var item in await db.ConfigVersions.Where(x => x.Status == "published").ToListAsync(ct)) item.Status = "superseded";
            version.Status = "published";
            version.PublishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("publish", "config", version.Id.ToString(), "success", apply.Error, ct);
            await PruneVersionsAsync(settings, ct);
            return new(true, version.Id, versionName, status.State == "running" ? "配置已发布并平滑重载。" : "配置已发布，将在 Nginx 下次启动时生效。", config);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Configuration publication failed");
            return new(false, null, "", ex.Message);
        }
        finally { OperationLock.Release(); }
    }

    public async Task<PublishResult> RollbackAsync(int versionId, CancellationToken ct = default)
    {
        if (!await OperationLock.WaitAsync(TimeSpan.FromSeconds(1), ct)) return new(false, null, "", "已有运维任务正在执行，请稍后重试。");
        try
        {
            var settings = await environment.GetSettingsAsync(ct);
            var version = await db.ConfigVersions.SingleOrDefaultAsync(x => x.Id == versionId, ct) ?? throw new KeyNotFoundException("配置版本不存在。");
            var candidate = Path.Combine(settings.NginxRoot, "conf", "nginx-manager", "versions", version.Version, "nginx.conf");
            if (!File.Exists(candidate)) throw new FileNotFoundException("配置版本文件不存在。", candidate);
            var validation = await environment.TestConfigAsync(candidate, ct);
            if (!validation.Success) return new(false, version.Id, version.Version, "历史配置已无法通过当前 Nginx 校验。", version.ConfigContent);
            await AtomicWriteAsync(settings.MainConfigPath, $"# Managed entry - do not edit\ninclude \"{NginxEnvironmentService.NormalizePath(candidate)}\";\n", ct);
            var status = await environment.GetStatusAsync(ct);
            var applied = status.State != "running" || (await environment.ExecuteActionAsync("reload", ct)).Success;
            if (!applied) return new(false, version.Id, version.Version, "入口已切换，但平滑重载失败，请人工检查。", version.ConfigContent);
            foreach (var item in await db.ConfigVersions.Where(x => x.Status == "published").ToListAsync(ct)) item.Status = "superseded";
            version.Status = "published";
            version.PublishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("rollback", "config", version.Id.ToString(), "success", ct: ct);
            return new(true, version.Id, version.Version, "已回滚到所选配置版本。", version.ConfigContent);
        }
        finally { OperationLock.Release(); }
    }

    public async Task<PublishResult> ImportAsync(string sourcePath, string? displayName, int? userId, CancellationToken ct = default)
    {
        if (!await OperationLock.WaitAsync(TimeSpan.FromSeconds(1), ct)) return new(false, null, "", "已有运维任务正在执行，请稍后重试。");
        try
        {
            var settings = await environment.GetSettingsAsync(ct);
            EnsureConfigured(settings);
            var source = Path.GetFullPath(sourcePath);
            var root = Path.GetFullPath(settings.NginxRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!source.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("只能导入 Nginx 根目录内的配置文件。");
            if (!File.Exists(source)) throw new FileNotFoundException("待导入配置不存在。", source);
            var content = await File.ReadAllTextAsync(source, ct);
            var versionName = $"import-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}";
            var versionDir = Path.Combine(settings.NginxRoot, "conf", "nginx-manager", "versions", versionName);
            Directory.CreateDirectory(versionDir);
            var target = Path.Combine(versionDir, "nginx.conf");
            await File.WriteAllTextAsync(target, content, new UTF8Encoding(false), ct);
            var manifest = await BuildDependencyManifestAsync(source, root, versionDir, ct);
            var validation = await environment.TestConfigAsync(source, ct);
            var version = new ConfigVersion
            {
                Version = versionName,
                Mode = "imported",
                Status = validation.Success ? "validated" : "failed",
                ConfigContent = content,
                DependencyManifestJson = JsonSerializer.Serialize(manifest),
                ValidationOutput = $"{validation.Output}\n{validation.Error}".Trim(),
                FailureReason = validation.Success ? null : "导入配置校验失败",
                CreatedByUserId = userId
            };
            db.ConfigVersions.Add(version);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("import", "config", version.Id.ToString(), validation.Success ? "success" : "failed", displayName ?? source, ct);
            return new(validation.Success, version.Id, version.Version, validation.Success ? "现有配置已作为原样版本导入。" : "配置已记录，但校验失败，不能启用。", content);
        }
        finally { OperationLock.Release(); }
    }

    private async Task<List<object>> BuildDependencyManifestAsync(string source, string root, string versionDir, CancellationToken ct)
    {
        var results = new List<object>();
        var pending = new Queue<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        pending.Enqueue(source);
        while (pending.Count > 0)
        {
            var file = Path.GetFullPath(pending.Dequeue());
            if (!seen.Add(file)) continue;
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"配置引用了根目录外文件：{file}");
            if (!File.Exists(file)) throw new FileNotFoundException("配置依赖不存在。", file);
            var bytes = await File.ReadAllBytesAsync(file, ct);
            var relative = Path.GetRelativePath(root, file);
            var snapshot = Path.Combine(versionDir, "dependencies", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(snapshot)!);
            await File.WriteAllBytesAsync(snapshot, bytes, ct);
            results.Add(new { path = relative.Replace('\\', '/'), sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });

            if (!Path.GetExtension(file).Equals(".conf", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(file).Equals("mime.types", StringComparison.OrdinalIgnoreCase)) continue;
            var text = Encoding.UTF8.GetString(bytes);
            foreach (Match match in Regex.Matches(text, @"(?m)^\s*(?:include|ssl_certificate|ssl_certificate_key)\s+([^;]+);"))
            {
                var raw = match.Groups[1].Value.Trim().Trim('"', '\'');
                if (raw.Contains('*') || raw.Contains('?'))
                {
                    var baseDir = Path.GetDirectoryName(ResolveDependency(file, settingsRoot: root, raw))!;
                    var pattern = Path.GetFileName(raw);
                    if (Directory.Exists(baseDir)) foreach (var matched in Directory.GetFiles(baseDir, pattern)) pending.Enqueue(matched);
                }
                else pending.Enqueue(ResolveDependency(file, root, raw));
            }
        }
        return results;
    }

    private static string ResolveDependency(string includingFile, string settingsRoot, string raw)
    {
        var normalized = raw.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized)) return Path.GetFullPath(normalized);
        var fromRoot = Path.Combine(settingsRoot, normalized);
        if (File.Exists(fromRoot) || Directory.Exists(Path.GetDirectoryName(fromRoot))) return Path.GetFullPath(fromRoot);
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(includingFile)!, normalized));
    }

    private async Task<string> CreateModelSnapshotAsync(CancellationToken ct)
    {
        var snapshot = new
        {
            httpServices = await db.HttpServices.AsNoTracking().Include(x => x.Routes).Include(x => x.AccessRules).ToListAsync(ct),
            upstreamGroups = await db.UpstreamGroups.AsNoTracking().Include(x => x.Nodes).ToListAsync(ct),
            tcpServices = await db.TcpServices.AsNoTracking().ToListAsync(ct)
        };
        return JsonSerializer.Serialize(snapshot);
    }

    private async Task PruneVersionsAsync(SystemSetting settings, CancellationToken ct)
    {
        var stale = await db.ConfigVersions.Where(x => x.Status == "superseded").OrderByDescending(x => x.Id).Skip(settings.KeepConfigVersions).ToListAsync(ct);
        foreach (var item in stale)
        {
            var dir = Path.Combine(settings.NginxRoot, "conf", "nginx-manager", "versions", item.Version);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            db.ConfigVersions.Remove(item);
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task AtomicWriteAsync(string target, string content, CancellationToken ct)
    {
        var full = Path.GetFullPath(target);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp-" + Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false), ct);
        File.Move(temp, full, true);
    }

    private static void EnsureConfigured(SystemSetting settings)
    {
        if (string.IsNullOrWhiteSpace(settings.NginxRoot)) throw new InvalidOperationException("请先配置 Nginx 根目录。");
    }
}
