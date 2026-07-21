using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Contracts;
using NginxManager.Api.Data;
using NginxManager.Api.Services;

namespace NginxManager.Api.Controllers;

[Authorize, ApiController, Route("api/system")]
public sealed class SystemController(AppDbContext db, NginxEnvironmentService nginx, AuditService audit) : ControllerBase
{
    [HttpGet("settings")]
    public async Task<IActionResult> Settings(CancellationToken ct) => Ok(await nginx.GetSettingsAsync(ct));

    [HttpPut("nginx-root")]
    public async Task<IActionResult> ConfigureRoot(NginxRootRequest request, CancellationToken ct)
    {
        var result = await nginx.ConfigureRootAsync(request.NginxRoot, ct);
        await audit.WriteAsync("update", "nginx-root", "1", "success", result.NginxRoot, ct);
        return Ok(result);
    }

    [HttpGet("nginx-status")]
    public async Task<IActionResult> Status(CancellationToken ct) => Ok(await nginx.GetStatusAsync(ct));

    [HttpPost("nginx-action")]
    public async Task<IActionResult> Action(NginxActionRequest request, CancellationToken ct)
    {
        var result = await nginx.ExecuteActionAsync(request.Action, ct);
        await audit.WriteAsync(request.Action, "nginx", "managed", result.Success ? "success" : "failed", $"{result.Output}\n{result.Error}", ct);
        return result.Success ? Ok(result) : BadRequest(new
        {
            message = string.IsNullOrWhiteSpace(result.Error) ? "Nginx 操作失败。" : result.Error,
            result.ExitCode,
            result.Output,
            result.Error
        });
    }

    [HttpGet("audits")]
    public async Task<IActionResult> Audits([FromQuery] int take = 100, CancellationToken ct = default)
        => Ok(await db.AuditLogs.AsNoTracking().OrderByDescending(x => x.Id).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct));
}
