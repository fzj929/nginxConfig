using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Contracts;
using NginxManager.Api.Data;
using NginxManager.Api.Services;

namespace NginxManager.Api.Controllers;

[Authorize, ApiController, Route("api/certificates")]
public sealed class CertificatesController(AppDbContext db, CertificateService certificates, AuditService audit, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var items = await db.Certificates.AsNoTracking().ToListAsync(ct);
        return Ok(items.OrderBy(x => x.NotAfter));
    }

    [HttpPost("generate")]
    public async Task<IActionResult> Generate(GenerateCertificateRequest request, CancellationToken ct)
    {
        var cert = await certificates.GenerateDefaultAsync(request.Name, request.SubjectAlternativeNames, request.ValidDays, ct);
        await audit.WriteAsync("generate", "certificate", cert.Id.ToString(), "success", cert.Name, ct);
        return Ok(cert);
    }

    [HttpPost("upload"), RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<IActionResult> Upload([FromForm] string name, [FromForm] IFormFile certificate, [FromForm] IFormFile privateKey, CancellationToken ct)
    {
        if (certificate.Length == 0 || privateKey.Length == 0) return BadRequest(new { message = "必须同时上传证书和私钥。" });
        await using var certStream = certificate.OpenReadStream(); await using var keyStream = privateKey.OpenReadStream();
        var record = await certificates.ImportAsync(name, certStream, keyStream, ct);
        await audit.WriteAsync("upload", "certificate", record.Id.ToString(), "success", record.Name, ct);
        return Ok(record);
    }

    [HttpPost("{id:int}/management")]
    public async Task<IActionResult> SetManagement(int id, CancellationToken ct)
    {
        var cert = await db.Certificates.FindAsync([id], ct); if (cert is null) return NotFound();
        foreach (var item in await db.Certificates.Where(x => x.IsManagementCertificate).ToListAsync(ct)) item.IsManagementCertificate = false;
        cert.IsManagementCertificate = true;
        var settings = await db.Settings.SingleAsync(x => x.Id == 1, ct); settings.ManagementCertificateId = id;
        await db.SaveChangesAsync(ct);
        var configPath = Path.Combine(environment.ContentRootPath, "data", "management-https.json");
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        var generated = System.Text.Json.JsonSerializer.Serialize(new { Management = new { CertificatePath = cert.CertificatePath, CertificateKeyPath = cert.PrivateKeyPath } }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        await System.IO.File.WriteAllTextAsync(configPath, generated, ct);
        await audit.WriteAsync("bind-management", "certificate", id.ToString(), "success", cert.Name, ct);
        return Ok(new { message = "管理平台证书已更新；重启管理服务后生效。", certificate = cert });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        if (await db.HttpServices.AnyAsync(x => x.CertificateId == id, ct) || await db.Settings.AnyAsync(x => x.ManagementCertificateId == id, ct))
            return Conflict(new { message = "证书仍被服务或管理平台引用。" });
        var cert = await db.Certificates.FindAsync([id], ct); if (cert is null) return NotFound();
        db.Certificates.Remove(cert); await db.SaveChangesAsync(ct);
        TryDelete(cert.CertificatePath); TryDelete(cert.PrivateKeyPath);
        await audit.WriteAsync("delete", "certificate", id.ToString(), "success", cert.Name, ct); return NoContent();
    }
    private static void TryDelete(string path) { try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { } }
}
