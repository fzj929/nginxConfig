using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Data;
using NginxManager.Api.Models;

namespace NginxManager.Api.Services;

public sealed record CommandResult(bool Success, int ExitCode, string Output, string Error);
public sealed record NginxStatus(string State, string? Version, int? ProcessId, string ExecutablePath, string ConfigPath, bool StreamSupported, bool ConfigReady, string? Message);

public sealed class NginxEnvironmentService(AppDbContext db, ILogger<NginxEnvironmentService> logger)
{
    public async Task<SystemSetting> GetSettingsAsync(CancellationToken ct = default)
    {
        var settings = await db.Settings.SingleOrDefaultAsync(x => x.Id == 1, ct);
        if (settings is not null) return settings;
        settings = new SystemSetting();
        db.Settings.Add(settings);
        await db.SaveChangesAsync(ct);
        return settings;
    }

    public async Task<SystemSetting> ConfigureRootAsync(string input, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input)) throw new ArgumentException("Nginx 根目录不能为空。");
        var root = Path.GetFullPath(input.Trim());
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Nginx 根目录不存在：{root}");

        var executable = Path.Combine(root, OperatingSystem.IsWindows() ? "nginx.exe" : "sbin/nginx");
        if (!File.Exists(executable))
        {
            var fallback = Path.Combine(root, "nginx");
            if (File.Exists(fallback)) executable = fallback;
            else throw new FileNotFoundException("未在根目录中找到 Nginx 可执行文件。", executable);
        }

        var confDir = Path.Combine(root, "conf");
        Directory.CreateDirectory(confDir);
        Directory.CreateDirectory(Path.Combine(root, "cert"));
        Directory.CreateDirectory(Path.Combine(confDir, "nginx-manager", "versions"));
        Directory.CreateDirectory(Path.Combine(root, "backups"));

        var settings = await GetSettingsAsync(ct);
        settings.NginxRoot = root;
        settings.ExecutablePath = executable;
        settings.MainConfigPath = Path.Combine(confDir, "nginx-manager.conf");
        settings.AccessLogPath = Path.Combine(root, "logs", "access.log");
        settings.ErrorLogPath = Path.Combine(root, "logs", "error.log");
        settings.PidPath = Path.Combine(root, "logs", "nginx.pid");
        settings.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        var version = await RunAsync(settings, ["-v"], TimeSpan.FromSeconds(10), ct);
        if (!version.Success) throw new InvalidOperationException($"Nginx 可执行文件验证失败：{version.Error}");
        return settings;
    }

    public async Task<NginxStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        if (string.IsNullOrWhiteSpace(settings.ExecutablePath) || !File.Exists(settings.ExecutablePath))
            return new("unconfigured", null, null, settings.ExecutablePath, settings.MainConfigPath, false, false, "尚未配置有效的 Nginx 根目录。");

        var versionResult = await RunAsync(settings, ["-V"], TimeSpan.FromSeconds(10), ct);
        var combined = $"{versionResult.Output}\n{versionResult.Error}".Trim();
        var firstLine = combined.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        var pid = ReadManagedPid(settings);
        var running = pid.HasValue && IsExpectedProcess(pid.Value, settings);
        var configReady = IsManagedConfigReady(settings, out var configIssue);
        return new(running ? "running" : "stopped", firstLine, running ? pid : null,
            settings.ExecutablePath, settings.MainConfigPath,
            combined.Contains("--with-stream", StringComparison.OrdinalIgnoreCase) || combined.Contains("ngx_stream", StringComparison.OrdinalIgnoreCase),
            configReady,
            configIssue ?? (versionResult.Success ? null : versionResult.Error));
    }

    public async Task<CommandResult> TestConfigAsync(string configPath, CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        EnsureManaged(settings);
        var path = Path.GetFullPath(configPath);
        if (!File.Exists(path))
            return new(false, -1, "", $"配置文件不存在：{path}。请先在“配置发布”页面发布当前草稿。");
        if (string.Equals(path, Path.GetFullPath(settings.MainConfigPath), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            && !IsManagedConfigReady(settings, out var configIssue))
            return new(false, -1, "", configIssue!);
        return await RunAsync(settings, ["-t", "-p", NormalizePrefix(settings.NginxRoot), "-c", NormalizePath(path)], TimeSpan.FromSeconds(20), ct);
    }

    public async Task<CommandResult> ExecuteActionAsync(string action, CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        EnsureManaged(settings);
        return action.ToLowerInvariant() switch
        {
            "test" => await TestConfigAsync(settings.MainConfigPath, ct),
            "start" => await StartAsync(settings, ct),
            "reload" => await SignalAsync(settings, "reload", ct),
            "quit" => await SignalAsync(settings, "quit", ct),
            "stop" => await SignalAsync(settings, "stop", ct),
            "restart" => await RestartAsync(settings, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(action), "不支持的 Nginx 操作。")
        };
    }

    private async Task<CommandResult> StartAsync(SystemSetting settings, CancellationToken ct)
    {
        var pid = ReadManagedPid(settings);
        if (pid.HasValue && IsExpectedProcess(pid.Value, settings)) return new(false, -1, "", "受管 Nginx 已经在运行。");
        if (!IsManagedConfigReady(settings, out var configIssue))
            return new(false, -1, "", configIssue!);

        var configTest = await TestConfigAsync(settings.MainConfigPath, ct);
        if (!configTest.Success) return configTest;
        if (OperatingSystem.IsWindows()) return await StartWindowsAsync(settings, ct);
        return await RunAsync(settings, ["-p", NormalizePrefix(settings.NginxRoot), "-c", NormalizePath(settings.MainConfigPath)], TimeSpan.FromSeconds(20), ct);
    }

    private async Task<CommandResult> StartWindowsAsync(SystemSetting settings, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(settings.ExecutablePath),
            WorkingDirectory = Path.GetFullPath(settings.NginxRoot),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(NormalizePrefix(settings.NginxRoot));
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(NormalizePath(settings.MainConfigPath));

        try
        {
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Nginx 进程。");
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                var pid = ReadManagedPid(settings);
                if (pid.HasValue && IsExpectedProcess(pid.Value, settings))
                    return new(true, 0, $"Nginx 已启动，PID: {pid.Value}。", "");
                if (process.HasExited)
                    return new(false, process.ExitCode, "", $"Nginx 启动失败，进程退出码：{process.ExitCode}。请查看 error.log。");
                await Task.Delay(200, ct);
            }
            return new(false, -1, "", "Nginx 进程已创建，但 10 秒内未检测到受管 PID。请查看 error.log。");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Nginx start failed");
            return new(false, -1, "", ex.Message);
        }
    }

    private async Task<CommandResult> SignalAsync(SystemSetting settings, string signal, CancellationToken ct)
    {
        var pid = ReadManagedPid(settings);
        if (!pid.HasValue || !IsExpectedProcess(pid.Value, settings)) return new(false, -1, "", "未找到与当前配置匹配的受管 Nginx 进程。");
        return await RunAsync(settings, ["-p", NormalizePrefix(settings.NginxRoot), "-c", NormalizePath(settings.MainConfigPath), "-s", signal], TimeSpan.FromSeconds(20), ct);
    }

    private async Task<CommandResult> RestartAsync(SystemSetting settings, CancellationToken ct)
    {
        var quit = await SignalAsync(settings, "quit", ct);
        if (!quit.Success) return quit;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var pid = ReadManagedPid(settings);
            if (!pid.HasValue || !IsExpectedProcess(pid.Value, settings)) return await StartAsync(settings, ct);
            await Task.Delay(250, ct);
        }
        return new(false, -1, quit.Output, "Nginx 正常停止超时，未执行强制终止或重新启动。");
    }

    public async Task<CommandResult> RunAsync(SystemSetting settings, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        EnsureManaged(settings);
        var psi = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(settings.ExecutablePath),
            WorkingDirectory = Path.GetFullPath(settings.NginxRoot),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Nginx 进程。");
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            await process.WaitForExitAsync(timeoutCts.Token);
            return new(process.ExitCode == 0, process.ExitCode, await stdout, await stderr);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, -1, "", $"Nginx 命令执行超过 {timeout.TotalSeconds:0} 秒。");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Nginx command failed");
            return new(false, -1, "", ex.Message);
        }
    }

    private static int? ReadManagedPid(SystemSetting settings)
    {
        try
        {
            if (!File.Exists(settings.PidPath)) return null;
            return int.TryParse(File.ReadAllText(settings.PidPath).Trim(), out var pid) ? pid : null;
        }
        catch { return null; }
    }

    private static bool IsExpectedProcess(int pid, SystemSetting settings)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited) return false;
            var expectedName = Path.GetFileNameWithoutExtension(settings.ExecutablePath);
            if (!string.Equals(process.ProcessName, expectedName, StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                var actual = process.MainModule?.FileName;
                return actual is null || string.Equals(Path.GetFullPath(actual), Path.GetFullPath(settings.ExecutablePath), StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }
        catch { return false; }
    }

    private static bool IsManagedConfigReady(SystemSetting settings, out string? issue)
    {
        issue = null;
        if (!File.Exists(settings.MainConfigPath))
        {
            issue = $"受管配置文件不存在：{settings.MainConfigPath}。请先在“配置发布”页面发布当前草稿。";
            return false;
        }

        try
        {
            var entry = File.ReadAllText(settings.MainConfigPath);
            var match = Regex.Match(entry, "(?im)^\\s*include\\s+[\"'](?<path>[^\"']+)[\"']\\s*;");
            if (!match.Success)
            {
                issue = "受管配置入口格式无效。请在“配置发布”页面重新发布当前草稿。";
                return false;
            }

            var includedConfig = Path.GetFullPath(match.Groups["path"].Value);
            var versionsRoot = Path.GetFullPath(Path.Combine(settings.NginxRoot, "conf", "nginx-manager", "versions"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!includedConfig.StartsWith(versionsRoot, comparison))
            {
                issue = $"受管配置仍引用旧 Nginx 根目录：{includedConfig}。请在“配置发布”页面重新发布当前草稿。";
                return false;
            }
            if (!File.Exists(includedConfig))
            {
                issue = $"受管配置引用的版本文件不存在：{includedConfig}。请在“配置发布”页面重新发布当前草稿。";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            issue = $"无法读取受管配置入口：{ex.Message}。请在“配置发布”页面重新发布当前草稿。";
            return false;
        }
    }

    private static void EnsureManaged(SystemSetting settings)
    {
        if (string.IsNullOrWhiteSpace(settings.NginxRoot) || string.IsNullOrWhiteSpace(settings.ExecutablePath))
            throw new InvalidOperationException("请先配置 Nginx 根目录。");
    }

    public static string NormalizePath(string path) => Path.GetFullPath(path).Replace('\\', '/');
    private static string NormalizePrefix(string path) => NormalizePath(path).TrimEnd('/') + "/";
}
