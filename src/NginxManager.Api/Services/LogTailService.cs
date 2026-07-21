using NginxManager.Api.Models;

namespace NginxManager.Api.Services;

public sealed class LogTailService
{
    public async Task<IReadOnlyList<string>> TailAsync(SystemSetting settings, string kind, int lineCount, string? search, CancellationToken ct = default)
    {
        var configured = kind.Equals("access", StringComparison.OrdinalIgnoreCase) ? settings.AccessLogPath : settings.ErrorLogPath;
        if (string.IsNullOrWhiteSpace(configured) || !File.Exists(configured)) return [];
        var rootLogs = Path.GetFullPath(Path.Combine(settings.NginxRoot, "logs")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(configured);
        if (!path.StartsWith(rootLogs, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("日志路径超出 Nginx logs 目录。");
        lineCount = Math.Clamp(lineCount, 1, 2000);
        var queue = new Queue<string>(lineCount);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!string.IsNullOrWhiteSpace(search) && !line.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            if (queue.Count == lineCount) queue.Dequeue();
            queue.Enqueue(line);
        }
        return queue.ToArray();
    }
}

