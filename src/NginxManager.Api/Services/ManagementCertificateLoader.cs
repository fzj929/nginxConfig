using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NginxManager.Api.Services;

public static class ManagementCertificateLoader
{
    public static X509Certificate2 LoadPemPair(string certificatePath, string privateKeyPath)
    {
        try
        {
            using var pemCertificate = X509Certificate2.CreateFromPemFile(certificatePath, privateKeyPath);
            if (!pemCertificate.HasPrivateKey)
            {
                throw new CryptographicException("The certificate has no associated private key.");
            }

            // Reload the PEM pair as PKCS#12 so Windows/SChannel receives a
            // private-key association that is usable by server-side TLS.
            var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var pkcs12 = pemCertificate.Export(X509ContentType.Pkcs12, password);
            return new X509Certificate2(
                pkcs12,
                password,
                X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException(
                $"管理 HTTPS 证书与私钥不匹配或格式无效。证书：{certificatePath}；私钥：{privateKeyPath}", ex);
        }
    }
}
