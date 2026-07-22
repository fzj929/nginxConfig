using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NginxManager.Api.Controllers;
using NginxManager.Api.Data;
using NginxManager.Api.Models;
using NginxManager.Api.Services;
using System.Text.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Security;
using Xunit;

namespace NginxManager.Api.Tests;

public sealed class NginxConfigRendererTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private AppDbContext _db = null!;
    private string _root = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _root = Path.Combine(Path.GetTempPath(), "nginx-manager-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "conf"));
        await File.WriteAllTextAsync(Path.Combine(_root, "conf", "mime.types"), "types { text/html html; }");
    }

    [Fact]
    public async Task Renders_Http_LoadBalancing_WebSocket_And_Tcp()
    {
        var httpGroup = new UpstreamGroup { Name = "web_pool", Kind = "http", Strategy = "least-conn", Nodes = [new() { Host = "127.0.0.1", Port = 5001, Weight = 2 }] };
        var tcpGroup = new UpstreamGroup { Name = "mq_pool", Kind = "tcp", Nodes = [new() { Host = "127.0.0.1", Port = 5672 }] };
        _db.UpstreamGroups.AddRange(httpGroup, tcpGroup); await _db.SaveChangesAsync();
        _db.HttpServices.Add(new HttpService { Name = "api", Port = 8080, Routes = [new() { Name = "api", Path = "/api/", UpstreamGroupId = httpGroup.Id, WebSocketEnabled = true }] });
        _db.TcpServices.Add(new TcpService { Name = "rabbitmq", Port = 9004, UpstreamGroupId = tcpGroup.Id });
        await _db.SaveChangesAsync();

        var result = await new NginxConfigRenderer(_db).RenderAsync(Settings());

        Assert.Contains("upstream web_pool", result);
        Assert.Contains("least_conn", result);
        Assert.Contains("proxy_set_header Upgrade $http_upgrade", result);
        Assert.Contains("stream {", result);
        Assert.Contains("listen 0.0.0.0:9004", result);
    }

    [Fact]
    public async Task Rejects_Unsafe_Proxy_Target()
    {
        _db.HttpServices.Add(new HttpService { Name = "unsafe", Port = 8081, Routes = [new() { Name = "bad", Path = "/", TargetUrl = "file:///etc/passwd" }] });
        await _db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new NginxConfigRenderer(_db).RenderAsync(Settings()));
        Assert.Contains("代理目标", error.Message);
    }

    [Fact]
    public async Task Https_Service_Requires_Certificate()
    {
        _db.HttpServices.Add(new HttpService { Name = "secure", Protocol = "https", Port = 443 }); await _db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new NginxConfigRenderer(_db).RenderAsync(Settings()));
        Assert.Contains("未绑定证书", error.Message);
    }

    [Fact]
    public async Task Renders_Routes_In_Explicit_Priority_Order()
    {
        _db.HttpServices.Add(new HttpService
        {
            Name = "ordered",
            Port = 8082,
            Routes =
            [
                new() { Name = "bottom", Path = "/bottom/", TargetUrl = "http://127.0.0.1:5002", Priority = 1 },
                new() { Name = "top", Path = "/top/", TargetUrl = "http://127.0.0.1:5001", Priority = 2 }
            ]
        });
        await _db.SaveChangesAsync();

        var result = await new NginxConfigRenderer(_db).RenderAsync(Settings());

        Assert.True(result.IndexOf("location /top/", StringComparison.Ordinal) < result.IndexOf("location /bottom/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Dashboard_Counts_Expiring_Certificates_With_Sqlite()
    {
        _db.Certificates.Add(new CertificateRecord
        {
            Name = "test-certificate",
            CertificatePath = Path.Combine(_root, "cert", "test.crt"),
            PrivateKeyPath = Path.Combine(_root, "cert", "test.key"),
            Thumbprint = Guid.NewGuid().ToString("N"),
            NotBefore = DateTimeOffset.UtcNow.AddDays(-1),
            NotAfter = DateTimeOffset.UtcNow.AddDays(7)
        });
        await _db.SaveChangesAsync();

        var result = Assert.IsType<OkObjectResult>(await new ResourcesController(_db, null!).Dashboard(default));
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        Assert.Equal(1, payload.RootElement.GetProperty("certificates").GetInt32());
        Assert.Equal(1, payload.RootElement.GetProperty("expiringCertificates").GetInt32());
    }

    [Fact]
    public async Task Start_Returns_Clear_Error_When_Managed_Config_Has_Not_Been_Published()
    {
        var executable = Path.Combine(_root, OperatingSystem.IsWindows() ? "nginx.exe" : "nginx");
        var missingConfig = Path.Combine(_root, "conf", "nginx-manager.conf");
        _db.Settings.Add(new SystemSetting
        {
            Id = 1,
            NginxRoot = _root,
            ExecutablePath = executable,
            MainConfigPath = missingConfig,
            PidPath = Path.Combine(_root, "logs", "nginx.pid")
        });
        await _db.SaveChangesAsync();

        var service = new NginxEnvironmentService(_db, NullLogger<NginxEnvironmentService>.Instance);
        var result = await service.ExecuteActionAsync("start");

        Assert.False(result.Success);
        Assert.Contains("配置文件不存在", result.Error);
        Assert.False(File.Exists(missingConfig));
    }

    [Fact]
    public async Task Start_Rejects_Config_Entry_From_Previous_Nginx_Root()
    {
        var executable = Path.Combine(_root, OperatingSystem.IsWindows() ? "nginx.exe" : "nginx");
        var mainConfig = Path.Combine(_root, "conf", "nginx-manager.conf");
        var previousConfig = Path.Combine(Path.GetTempPath(), "previous-nginx-root", "conf", "nginx-manager", "versions", "old", "nginx.conf");
        await File.WriteAllTextAsync(mainConfig, $"# Managed entry - do not edit\ninclude \"{NginxEnvironmentService.NormalizePath(previousConfig)}\";\n");
        _db.Settings.Add(new SystemSetting
        {
            Id = 1,
            NginxRoot = _root,
            ExecutablePath = executable,
            MainConfigPath = mainConfig,
            PidPath = Path.Combine(_root, "logs", "nginx.pid")
        });
        await _db.SaveChangesAsync();

        var service = new NginxEnvironmentService(_db, NullLogger<NginxEnvironmentService>.Instance);
        var result = await service.ExecuteActionAsync("start");

        Assert.False(result.Success);
        Assert.Contains("旧 Nginx 根目录", result.Error);
    }

    [Fact]
    public async Task Certificate_List_Sorts_DateTimeOffset_With_Sqlite()
    {
        _db.Certificates.AddRange(
            Certificate("later", DateTimeOffset.UtcNow.AddDays(30)),
            Certificate("sooner", DateTimeOffset.UtcNow.AddDays(2)));
        await _db.SaveChangesAsync();

        var controller = new CertificatesController(_db, null!, null!, null!);
        var response = Assert.IsType<OkObjectResult>(await controller.List(default));
        var items = Assert.IsAssignableFrom<IEnumerable<CertificateRecord>>(response.Value).ToList();

        Assert.Equal(["sooner", "later"], items.Select(x => x.Name));
    }

    [Fact]
    public void Management_Certificate_Loader_Rejects_Mismatched_Private_Key()
    {
        using var certificateKey = RSA.Create(2048);
        using var otherKey = RSA.Create(2048);
        var request = new CertificateRequest("CN=manager.local", certificateKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var certificatePath = Path.Combine(_root, "management.crt");
        var privateKeyPath = Path.Combine(_root, "management.key");
        File.WriteAllText(certificatePath, certificate.ExportCertificatePem());
        File.WriteAllText(privateKeyPath, otherKey.ExportPkcs8PrivateKeyPem());

        var error = Assert.Throws<InvalidOperationException>(() => ManagementCertificateLoader.LoadPemPair(certificatePath, privateKeyPath));

        Assert.Contains("不匹配", error.Message);
    }

    [Fact]
    public void Management_Certificate_Loader_Creates_Server_Tls_Context()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=manager.local", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") },
            true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var certificatePath = Path.Combine(_root, "management.crt");
        var privateKeyPath = Path.Combine(_root, "management.key");
        File.WriteAllText(certificatePath, certificate.ExportCertificatePem());
        File.WriteAllText(privateKeyPath, key.ExportPkcs8PrivateKeyPem());

        using var loaded = ManagementCertificateLoader.LoadPemPair(certificatePath, privateKeyPath);
        var context = SslStreamCertificateContext.Create(loaded, null);

        Assert.True(loaded.HasPrivateKey);
        Assert.NotNull(context);
    }

    private CertificateRecord Certificate(string name, DateTimeOffset notAfter) => new()
    {
        Name = name,
        CertificatePath = Path.Combine(_root, "cert", $"{name}.crt"),
        PrivateKeyPath = Path.Combine(_root, "cert", $"{name}.key"),
        Thumbprint = Guid.NewGuid().ToString("N"),
        NotBefore = DateTimeOffset.UtcNow.AddDays(-1),
        NotAfter = notAfter
    };

    private SystemSetting Settings() => new() { NginxRoot = _root, PidPath = Path.Combine(_root, "logs", "nginx.pid") };

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync(); await _connection.DisposeAsync();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
