using System.Security.Cryptography;

namespace NginxManager.Api.Security;

public sealed class BootstrapService(IWebHostEnvironment environment, ILogger<BootstrapService> logger)
{
    private readonly string _path = Path.Combine(environment.ContentRootPath, "data", "bootstrap.token");
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<string> GetOrCreateAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (File.Exists(_path)) return (await File.ReadAllTextAsync(_path, ct)).Trim();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            await File.WriteAllTextAsync(_path, token, ct);
            logger.LogWarning("首次初始化令牌：{BootstrapToken}", token);
            return token;
        }
        finally { _lock.Release(); }
    }

    public void Complete()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }
}

