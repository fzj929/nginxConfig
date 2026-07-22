using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NginxManager.Api.Services;

public static class ManagementCertificateLoader
{
    public static X509Certificate2 LoadPemPair(string certificatePath, string privateKeyPath)
    {
        try
        {
            var certificate = X509Certificate2.CreateFromPemFile(certificatePath, privateKeyPath);
            if (!certificate.HasPrivateKey)
            {
                certificate.Dispose();
                throw new CryptographicException("The certificate has no associated private key.");
            }
            return certificate;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException(
                $"管理 HTTPS 证书与私钥不匹配或格式无效。证书：{certificatePath}；私钥：{privateKeyPath}", ex);
        }
    }
}
