using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Contracts;
using NginxManager.Api.Data;
using NginxManager.Api.Models;
using NginxManager.Api.Security;
using NginxManager.Api.Services;

namespace NginxManager.Api.Controllers;

[ApiController, Route("api/auth")]
public sealed class AuthController(AppDbContext db, NginxEnvironmentService nginx, CertificateService certificates, BootstrapService bootstrap) : ControllerBase
{
    private readonly PasswordHasher<AdminUser> _hasher = new();

    [AllowAnonymous, HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var initialized = await db.Users.AnyAsync(ct);
        if (User.Identity?.IsAuthenticated == true) CsrfProtectionMiddleware.IssueToken(Response, Request.IsHttps);
        return Ok(new { initialized, authenticated = User.Identity?.IsAuthenticated == true, userName = User.Identity?.Name });
    }

    [AllowAnonymous, HttpGet("bootstrap-token")]
    public async Task<IActionResult> BootstrapToken(CancellationToken ct)
    {
        if (!HttpContext.Connection.RemoteIpAddress?.IsLoopback() ?? true) return NotFound();
        if (await db.Users.AnyAsync(ct)) return NotFound();
        return Ok(new { token = await bootstrap.GetOrCreateAsync(ct) });
    }

    [AllowAnonymous, EnableRateLimiting("login"), HttpPost("initialize")]
    public async Task<IActionResult> Initialize(InitializeRequest request, CancellationToken ct)
    {
        if (!HttpContext.Connection.RemoteIpAddress?.IsLoopback() ?? true) return Forbid();
        if (await db.Users.AnyAsync(ct)) return Conflict(new { message = "系统已经初始化。" });
        var expected = await bootstrap.GetOrCreateAsync(ct);
        if (!string.Equals(Request.Headers["X-Bootstrap-Token"], expected, StringComparison.Ordinal)) return Forbid();
        ValidatePassword(request.Password);
        await nginx.ConfigureRootAsync(request.NginxRoot, ct);
        await certificates.GenerateDefaultAsync("nginx-manager-default", ["localhost", Environment.MachineName], 365, ct);
        var user = new AdminUser { UserName = request.UserName.Trim() };
        user.PasswordHash = _hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        bootstrap.Complete();
        await SignInAsync(user);
        return Ok(new { user.UserName });
    }

    [AllowAnonymous, EnableRateLimiting("login"), HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.UserName == request.UserName && x.IsEnabled, ct);
        if (user is null || _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
            return Unauthorized(new { message = "用户名或密码错误。" });
        user.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await SignInAsync(user);
        return Ok(new { user.UserName });
    }

    [Authorize, HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        Response.Cookies.Delete(CsrfProtectionMiddleware.CookieName);
        return NoContent();
    }

    [Authorize, HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.FindAsync([id], ct) ?? throw new KeyNotFoundException();
        if (_hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
            return BadRequest(new { message = "当前密码不正确。" });
        ValidatePassword(request.NewPassword);
        user.PasswordHash = _hasher.HashPassword(user, request.NewPassword);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task SignInAsync(AdminUser user)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.UserName),
            new Claim(ClaimTypes.Role, "Administrator")
        ], CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, new AuthenticationProperties
        {
            IsPersistent = true, AllowRefresh = true, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
        });
        CsrfProtectionMiddleware.IssueToken(Response, Request.IsHttps);
    }

    private static void ValidatePassword(string password)
    {
        if (password.Length < 10 || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            throw new ArgumentException("密码至少 10 位，且必须同时包含字母和数字。");
    }
}

internal static class IpAddressExtensions
{
    public static bool IsLoopback(this System.Net.IPAddress address) => System.Net.IPAddress.IsLoopback(address) || address.IsIPv4MappedToIPv6 && System.Net.IPAddress.IsLoopback(address.MapToIPv4());
}
