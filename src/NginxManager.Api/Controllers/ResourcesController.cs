using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Data;
using NginxManager.Api.Models;
using NginxManager.Api.Services;

namespace NginxManager.Api.Controllers;

[Authorize, ApiController, Route("api")]
public sealed class ResourcesController(AppDbContext db, AuditService audit) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var certificateExpirations = await db.Certificates.AsNoTracking()
            .Select(x => x.NotAfter)
            .ToListAsync(ct);
        var configVersions = await db.ConfigVersions.AsNoTracking()
            .Select(x => new { x.Id, x.Version, x.Status, x.CreatedAt })
            .ToListAsync(ct);
        return Ok(new
        {
            httpServices = await db.HttpServices.CountAsync(ct),
            enabledHttpServices = await db.HttpServices.CountAsync(x => x.IsEnabled, ct),
            tcpServices = await db.TcpServices.CountAsync(ct),
            upstreamGroups = await db.UpstreamGroups.CountAsync(ct),
            certificates = certificateExpirations.Count,
            // SQLite cannot translate ordering comparisons for DateTimeOffset. Certificate
            // collections are small, so evaluate this comparison after loading the one column.
            expiringCertificates = certificateExpirations.Count(x => x <= now.AddDays(30)),
            // SQLite also cannot order by DateTimeOffset, so sort the projected rows locally.
            latestVersion = configVersions.OrderByDescending(x => x.CreatedAt).FirstOrDefault()
        });
    }

    [HttpGet("http-services")]
    public async Task<IActionResult> GetHttpServices(CancellationToken ct)
    {
        var services = await db.HttpServices.AsNoTracking().Include(x => x.Routes).Include(x => x.AccessRules).Include(x => x.Certificate).OrderBy(x => x.Name).ToListAsync(ct);
        foreach (var service in services)
            service.Routes = service.Routes.OrderByDescending(x => x.Priority).ThenBy(x => x.Id).ToList();
        return Ok(services);
    }

    [HttpPost("http-services")]
    public async Task<IActionResult> CreateHttpService(HttpService model, CancellationToken ct)
    {
        model.Id = 0; model.Certificate = null; model.UpdatedAt = DateTimeOffset.UtcNow;
        NormalizeRoutePriorities(model.Routes);
        foreach (var route in model.Routes) route.Id = 0;
        foreach (var rule in model.AccessRules) rule.Id = 0;
        ValidateHttpService(model);
        db.HttpServices.Add(model);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("create", "http-service", model.Id.ToString(), "success", model.Name, ct);
        return Created($"/api/http-services/{model.Id}", model);
    }

    [HttpPut("http-services/{id:int}")]
    public async Task<IActionResult> UpdateHttpService(int id, HttpService input, CancellationToken ct)
    {
        var model = await db.HttpServices.Include(x => x.Routes).Include(x => x.AccessRules).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (model is null) return NotFound();
        ValidateHttpService(input);
        NormalizeRoutePriorities(input.Routes);
        db.Routes.RemoveRange(model.Routes); db.AccessRules.RemoveRange(model.AccessRules);
        model.Name = input.Name; model.Protocol = input.Protocol; model.ListenAddress = input.ListenAddress; model.Port = input.Port;
        model.ServerNames = input.ServerNames; model.IsEnabled = input.IsEnabled; model.RedirectHttpToHttps = input.RedirectHttpToHttps;
        model.AllowUnderscoresInHeaders = input.AllowUnderscoresInHeaders; model.ClientMaxBodySize = input.ClientMaxBodySize;
        model.CertificateId = input.CertificateId; model.UpdatedAt = DateTimeOffset.UtcNow;
        model.Routes = input.Routes.Select(x => { x.Id = 0; x.HttpServiceId = id; return x; }).ToList();
        model.AccessRules = input.AccessRules.Select(x => { x.Id = 0; x.HttpServiceId = id; return x; }).ToList();
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("update", "http-service", id.ToString(), "success", model.Name, ct);
        return Ok(model);
    }

    [HttpDelete("http-services/{id:int}")]
    public async Task<IActionResult> DeleteHttpService(int id, CancellationToken ct)
    {
        var model = await db.HttpServices.FindAsync([id], ct);
        if (model is null) return NotFound();
        db.HttpServices.Remove(model); await db.SaveChangesAsync(ct);
        await audit.WriteAsync("delete", "http-service", id.ToString(), "success", model.Name, ct);
        return NoContent();
    }

    [HttpGet("upstream-groups")]
    public async Task<IActionResult> GetUpstreams(CancellationToken ct)
        => Ok(await db.UpstreamGroups.AsNoTracking().Include(x => x.Nodes).OrderBy(x => x.Name).ToListAsync(ct));

    [HttpPost("upstream-groups")]
    public async Task<IActionResult> CreateUpstream(UpstreamGroup model, CancellationToken ct)
    {
        model.Id = 0; foreach (var node in model.Nodes) node.Id = 0; ValidateUpstream(model);
        db.UpstreamGroups.Add(model); await db.SaveChangesAsync(ct);
        await audit.WriteAsync("create", "upstream", model.Id.ToString(), "success", model.Name, ct);
        return Created($"/api/upstream-groups/{model.Id}", model);
    }

    [HttpPut("upstream-groups/{id:int}")]
    public async Task<IActionResult> UpdateUpstream(int id, UpstreamGroup input, CancellationToken ct)
    {
        var model = await db.UpstreamGroups.Include(x => x.Nodes).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (model is null) return NotFound();
        ValidateUpstream(input); db.UpstreamNodes.RemoveRange(model.Nodes);
        model.Name = input.Name; model.Kind = input.Kind; model.Strategy = input.Strategy;
        model.Nodes = input.Nodes.Select(x => { x.Id = 0; x.UpstreamGroupId = id; return x; }).ToList();
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("update", "upstream", id.ToString(), "success", model.Name, ct);
        return Ok(model);
    }

    [HttpDelete("upstream-groups/{id:int}")]
    public async Task<IActionResult> DeleteUpstream(int id, CancellationToken ct)
    {
        if (await db.Routes.AnyAsync(x => x.UpstreamGroupId == id, ct) || await db.TcpServices.AnyAsync(x => x.UpstreamGroupId == id, ct))
            return Conflict(new { message = "该后端组仍被服务引用。" });
        var model = await db.UpstreamGroups.FindAsync([id], ct); if (model is null) return NotFound();
        db.UpstreamGroups.Remove(model); await db.SaveChangesAsync(ct);
        await audit.WriteAsync("delete", "upstream", id.ToString(), "success", model.Name, ct);
        return NoContent();
    }

    [HttpGet("tcp-services")]
    public async Task<IActionResult> GetTcpServices(CancellationToken ct) => Ok(await db.TcpServices.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct));

    [HttpPost("tcp-services")]
    public async Task<IActionResult> CreateTcpService(TcpService model, CancellationToken ct)
    {
        model.Id = 0; ValidateTcp(model); db.TcpServices.Add(model); await db.SaveChangesAsync(ct);
        await audit.WriteAsync("create", "tcp-service", model.Id.ToString(), "success", model.Name, ct);
        return Created($"/api/tcp-services/{model.Id}", model);
    }

    [HttpPut("tcp-services/{id:int}")]
    public async Task<IActionResult> UpdateTcpService(int id, TcpService input, CancellationToken ct)
    {
        var model = await db.TcpServices.FindAsync([id], ct); if (model is null) return NotFound();
        ValidateTcp(input); model.Name = input.Name; model.ListenAddress = input.ListenAddress; model.Port = input.Port;
        model.UpstreamGroupId = input.UpstreamGroupId; model.IsEnabled = input.IsEnabled; model.ConnectTimeoutSeconds = input.ConnectTimeoutSeconds; model.SessionTimeoutSeconds = input.SessionTimeoutSeconds;
        await db.SaveChangesAsync(ct); await audit.WriteAsync("update", "tcp-service", id.ToString(), "success", model.Name, ct); return Ok(model);
    }

    [HttpDelete("tcp-services/{id:int}")]
    public async Task<IActionResult> DeleteTcpService(int id, CancellationToken ct)
    {
        var model = await db.TcpServices.FindAsync([id], ct); if (model is null) return NotFound();
        db.TcpServices.Remove(model); await db.SaveChangesAsync(ct); await audit.WriteAsync("delete", "tcp-service", id.ToString(), "success", model.Name, ct); return NoContent();
    }

    private static void ValidateHttpService(HttpService model)
    {
        if (string.IsNullOrWhiteSpace(model.Name)) throw new ArgumentException("服务名称不能为空。");
        if (model.Protocol is not ("http" or "https")) throw new ArgumentException("协议只允许 http 或 https。");
        if (model.Port is < 1 or > 65535) throw new ArgumentException("端口必须在 1-65535 之间。");
        if (model.Protocol == "https" && model.CertificateId is null) throw new ArgumentException("HTTPS 服务必须绑定证书。");
    }
    private static void NormalizeRoutePriorities(IReadOnlyList<RouteRule> routes)
    {
        for (var index = 0; index < routes.Count; index++)
            routes[index].Priority = routes.Count - index;
    }
    private static void ValidateUpstream(UpstreamGroup model)
    {
        if (string.IsNullOrWhiteSpace(model.Name)) throw new ArgumentException("后端组名称不能为空。");
        if (model.Kind is not ("http" or "tcp")) throw new ArgumentException("后端组类型无效。");
        if (model.Nodes.Count == 0) throw new ArgumentException("后端组至少需要一个节点。");
        if (model.Nodes.Any(x => x.Port is < 1 or > 65535)) throw new ArgumentException("节点端口无效。");
    }
    private static void ValidateTcp(TcpService model)
    {
        if (string.IsNullOrWhiteSpace(model.Name) || model.Port is < 1 or > 65535) throw new ArgumentException("TCP 服务名称或端口无效。");
    }
}
