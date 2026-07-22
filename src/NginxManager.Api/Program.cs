using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Data;
using NginxManager.Api.Security;
using NginxManager.Api.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("data/management-https.json", optional: true, reloadOnChange: false);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
var serviceMode = builder.Configuration["ServiceMode"];
if (OperatingSystem.IsWindows() && serviceMode?.Equals("Windows", StringComparison.OrdinalIgnoreCase) == true)
    builder.Host.UseWindowsService(options => options.ServiceName = "NginxManager");
if (OperatingSystem.IsLinux() && serviceMode?.Equals("Systemd", StringComparison.OrdinalIgnoreCase) == true)
    builder.Host.UseSystemd();

ConfigureKestrel(builder);

var databaseProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (databaseProvider.Equals("MySql", StringComparison.OrdinalIgnoreCase))
    {
        var connection = builder.Configuration.GetConnectionString("MySql") ?? throw new InvalidOperationException("缺少 MySQL 连接字符串。");
        options.UseMySql(connection, new MySqlServerVersion(new Version(8, 0, 0)));
    }
    else
    {
        var connection = builder.Configuration.GetConnectionString("Sqlite") ?? "Data Source=data/nginx-manager.db";
        var sqlite = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connection);
        if (!Path.IsPathRooted(sqlite.DataSource)) sqlite.DataSource = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, sqlite.DataSource));
        Directory.CreateDirectory(Path.GetDirectoryName(sqlite.DataSource)!);
        options.UseSqlite(sqlite.ToString());
    }
});

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "nginx-manager-session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
var keyDirectory = new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "data", "keys"));
keyDirectory.Create();
builder.Services.AddDataProtection().PersistKeysToFileSystem(keyDirectory);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<NginxEnvironmentService>();
builder.Services.AddScoped<NginxConfigRenderer>();
builder.Services.AddScoped<ConfigPublicationService>();
builder.Services.AddScoped<CertificateService>();
builder.Services.AddScoped<LogTailService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddSingleton<BootstrapService>();

var app = builder.Build();

app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var status = exception switch
    {
        ArgumentException => StatusCodes.Status400BadRequest,
        DirectoryNotFoundException or FileNotFoundException => StatusCodes.Status400BadRequest,
        UnauthorizedAccessException => StatusCodes.Status403Forbidden,
        KeyNotFoundException => StatusCodes.Status404NotFound,
        _ => StatusCodes.Status500InternalServerError
    };
    context.Response.StatusCode = status;
    await context.Response.WriteAsJsonAsync(new { message = status == 500 ? "服务器处理请求时发生错误。" : exception?.Message, traceId = context.TraceIdentifier });
}));
app.UseRateLimiter();
app.UseMiddleware<NetworkAllowListMiddleware>();
app.UseAuthentication();
app.UseMiddleware<CsrfProtectionMiddleware>();
app.UseAuthorization();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapControllers();
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapFallbackToFile("index.html");

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    if (!await db.Settings.AnyAsync())
    {
        db.Settings.Add(new NginxManager.Api.Models.SystemSetting());
        await db.SaveChangesAsync();
    }
}

await app.RunAsync();

static void ConfigureKestrel(WebApplicationBuilder builder)
{
    var section = builder.Configuration.GetSection("Management");
    var addressText = section["BindAddress"] ?? "127.0.0.1";
    if (!IPAddress.TryParse(addressText, out var address)) throw new InvalidOperationException("Management:BindAddress 必须是有效 IP 地址。");
    var cert = Resolve(section["CertificatePath"]);
    var key = Resolve(section["CertificateKeyPath"]);
    var hasCertificateFiles = !string.IsNullOrWhiteSpace(cert) && !string.IsNullOrWhiteSpace(key) && File.Exists(cert) && File.Exists(key);
    var managementCertificate = hasCertificateFiles ? ManagementCertificateLoader.LoadPemPair(cert!, key!) : null;
    if (!IPAddress.IsLoopback(address) && managementCertificate is null)
        throw new InvalidOperationException("局域网监听必须配置有效的 Management:CertificatePath 和 CertificateKeyPath。");

    builder.WebHost.ConfigureKestrel(options =>
    {
        if (managementCertificate is not null)
        {
            options.Listen(address, section.GetValue("HttpsPort", 5443), listen => listen.UseHttps(managementCertificate));
        }
        else
        {
            options.Listen(address, section.GetValue("HttpPort", 5080));
        }
    });

    string? Resolve(string? value) => string.IsNullOrWhiteSpace(value) ? null : Path.IsPathRooted(value) ? value : Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, value));
}

public partial class Program;
