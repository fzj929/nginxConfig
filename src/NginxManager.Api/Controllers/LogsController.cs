using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NginxManager.Api.Services;

namespace NginxManager.Api.Controllers;

[Authorize, ApiController, Route("api/logs")]
public sealed class LogsController(NginxEnvironmentService environment, LogTailService logs) : ControllerBase
{
    [HttpGet("tail")]
    public async Task<IActionResult> Tail([FromQuery] string kind = "error", [FromQuery] int lines = 200, [FromQuery] string? search = null, CancellationToken ct = default)
    {
        var settings = await environment.GetSettingsAsync(ct);
        return Ok(new { kind, lines = await logs.TailAsync(settings, kind, lines, search, ct), readAt = DateTimeOffset.UtcNow });
    }
}

