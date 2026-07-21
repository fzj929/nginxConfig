using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Data;
using NginxManager.Api.Models;

namespace NginxManager.Api.Services;

public sealed class CertificateService(AppDbContext db, NginxEnvironmentService environment)
{
    public async Task<CertificateRecord> GenerateDefaultAsync(string name, IEnumerable<string> sans, int validDays, CancellationToken ct = default)
    {
        if (validDays is < 1 or > 3650) throw new ArgumentOutOfRangeException(nameof(validDays));
        var settings = await environment.GetSettingsAsync(ct);
        if (string.IsNullOrWhiteSpace(settings.NginxRoot)) throw new InvalidOperationException("请先配置 Nginx 根目录。");
        var safeName = SafeFileName(name);
        var certDir = Path.Combine(settings.NginxRoot, "cert");
        Directory.CreateDirectory(certDir);
        var suffix = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        var certPath = Path.Combine(certDir, $"{safeName}-{suffix}.pem");
        var keyPath = Path.Combine(certDir, $"{safeName}-{suffix}.key");

        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        var sanBuilder = new SubjectAlternativeNameBuilder();
        var sanList = sans.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!sanList.Contains("localhost", StringComparer.OrdinalIgnoreCase)) sanList.Add("localhost");
        foreach (var san in sanList)
        {
            if (System.Net.IPAddress.TryParse(san, out var ip)) sanBuilder.AddIpAddress(ip);
            else sanBuilder.AddDnsName(san);
        }
        request.CertificateExtensions.Add(sanBuilder.Build());
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(validDays));
        await File.WriteAllTextAsync(certPath, cert.ExportCertificatePem(), new UTF8Encoding(false), ct);
        await File.WriteAllTextAsync(keyPath, rsa.ExportPkcs8PrivateKeyPem(), new UTF8Encoding(false), ct);
        RestrictPrivateKey(keyPath);
        return await SaveRecordAsync(name, certPath, keyPath, "generated", cert, string.Join(',', sanList), ct);
    }

    public async Task<CertificateRecord> ImportAsync(string name, Stream certificateStream, Stream privateKeyStream, CancellationToken ct = default)
    {
        var settings = await environment.GetSettingsAsync(ct);
        if (string.IsNullOrWhiteSpace(settings.NginxRoot)) throw new InvalidOperationException("请先配置 Nginx 根目录。");
        using var certReader = new StreamReader(certificateStream, Encoding.UTF8, leaveOpen: true);
        using var keyReader = new StreamReader(privateKeyStream, Encoding.UTF8, leaveOpen: true);
        var certPem = await certReader.ReadToEndAsync(ct);
        var keyPem = await keyReader.ReadToEndAsync(ct);
        if (certPem.Length > 1024 * 1024 || keyPem.Length > 1024 * 1024) throw new InvalidOperationException("证书或私钥文件过大。");
        X509Certificate2 certificate;
        try { certificate = X509Certificate2.CreateFromPem(certPem, keyPem); }
        catch (Exception ex) { throw new InvalidOperationException("证书无法解析或与私钥不匹配。", ex); }
        using (certificate)
        {
            if (!certificate.HasPrivateKey) throw new InvalidOperationException("证书与私钥不匹配。");
            if (certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow) throw new InvalidOperationException("证书已经过期。");
            var safeName = SafeFileName(name);
            var suffix = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
            var certDir = Path.Combine(settings.NginxRoot, "cert");
            Directory.CreateDirectory(certDir);
            var certPath = Path.Combine(certDir, $"{safeName}-{suffix}.pem");
            var keyPath = Path.Combine(certDir, $"{safeName}-{suffix}.key");
            await File.WriteAllTextAsync(certPath, certPem, new UTF8Encoding(false), ct);
            await File.WriteAllTextAsync(keyPath, keyPem, new UTF8Encoding(false), ct);
            RestrictPrivateKey(keyPath);
            return await SaveRecordAsync(name, certPath, keyPath, "uploaded", certificate, ReadSans(certificate), ct);
        }
    }

    private async Task<CertificateRecord> SaveRecordAsync(string name, string certPath, string keyPath, string source, X509Certificate2 cert, string sans, CancellationToken ct)
    {
        var thumbprint = cert.Thumbprint.ToLowerInvariant();
        if (await db.Certificates.AnyAsync(x => x.Thumbprint == thumbprint, ct)) throw new InvalidOperationException("该证书已经导入。");
        var record = new CertificateRecord
        {
            Name = name.Trim(), CertificatePath = certPath, PrivateKeyPath = keyPath,
            Subject = cert.Subject, Issuer = cert.Issuer, SubjectAlternativeNames = sans,
            Thumbprint = thumbprint, Source = source, NotBefore = cert.NotBefore.ToUniversalTime(), NotAfter = cert.NotAfter.ToUniversalTime()
        };
        db.Certificates.Add(record);
        await db.SaveChangesAsync(ct);
        return record;
    }

    private static string ReadSans(X509Certificate2 cert)
    {
        var extension = cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        if (extension is null) return string.Empty;
        return string.Join(',', extension.EnumerateDnsNames().Concat(extension.EnumerateIPAddresses().Select(x => x.ToString())));
    }

    private static string SafeFileName(string name)
    {
        var cleaned = string.Concat(name.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '-'));
        return string.IsNullOrWhiteSpace(cleaned) ? "certificate" : cleaned[..Math.Min(cleaned.Length, 80)];
    }

    private static void RestrictPrivateKey(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
    }
}

