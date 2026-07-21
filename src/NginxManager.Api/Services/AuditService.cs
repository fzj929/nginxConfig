using System.Security.Claims;
using NginxManager.Api.Data;
using NginxManager.Api.Models;

namespace NginxManager.Api.Services;

public sealed class AuditService(AppDbContext db, IHttpContextAccessor accessor)
{
    public async Task WriteAsync(string action, string objectType, string objectId, string result, string detail = "", CancellationToken ct = default)
    {
        var context = accessor.HttpContext;
        var idText = context?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        db.AuditLogs.Add(new AuditLog
        {
            UserId = int.TryParse(idText, out var id) ? id : null,
            UserName = context?.User.Identity?.Name ?? "system",
            Action = action,
            ObjectType = objectType,
            ObjectId = objectId,
            Result = result,
            SourceIp = context?.Connection.RemoteIpAddress?.ToString() ?? "local",
            Detail = detail.Length > 2000 ? detail[..2000] : detail
        });
        await db.SaveChangesAsync(ct);
    }
}

