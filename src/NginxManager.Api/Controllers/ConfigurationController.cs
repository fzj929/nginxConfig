using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Contracts;
using NginxManager.Api.Data;
using NginxManager.Api.Services;

namespace NginxManager.Api.Controllers;

[Authorize, ApiController, Route("api/configuration")]
public sealed class ConfigurationController(AppDbContext db, ConfigPublicationService publication) : ControllerBase
{
    [HttpGet("preview")]
    public async Task<IActionResult> Preview(CancellationToken ct) => Ok(await publication.PreviewAsync(ct));

    [HttpPost("publish")]
    public async Task<IActionResult> Publish(CancellationToken ct)
    {
        var id = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : (int?)null;
        var result = await publication.PublishAsync(id, ct); return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost("import")]
    public async Task<IActionResult> Import(ImportConfigRequest request, CancellationToken ct)
    {
        var id = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : (int?)null;
        var result = await publication.ImportAsync(request.Path, request.DisplayName, id, ct); return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("versions")]
    public async Task<IActionResult> Versions(CancellationToken ct) => Ok(await db.ConfigVersions.AsNoTracking().OrderByDescending(x => x.Id).Select(x => new
    {
        x.Id, x.Version, x.Mode, x.Status, x.ValidationOutput, x.FailureReason, x.CreatedAt, x.PublishedAt
    }).Take(100).ToListAsync(ct));

    [HttpGet("versions/{id:int}")]
    public async Task<IActionResult> Version(int id, CancellationToken ct)
    {
        var item = await db.ConfigVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct); return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("versions/{id:int}/rollback")]
    public async Task<IActionResult> Rollback(int id, CancellationToken ct)
    {
        var result = await publication.RollbackAsync(id, ct); return result.Success ? Ok(result) : BadRequest(result);
    }
}
