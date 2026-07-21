using System.ComponentModel.DataAnnotations;

namespace NginxManager.Api.Models;

public sealed class AdminUser
{
    public int Id { get; set; }
    [MaxLength(80)] public string UserName { get; set; } = "admin";
    [MaxLength(500)] public string PasswordHash { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAt { get; set; }
}

public sealed class SystemSetting
{
    public int Id { get; set; } = 1;
    [MaxLength(2048)] public string NginxRoot { get; set; } = string.Empty;
    [MaxLength(2048)] public string ExecutablePath { get; set; } = string.Empty;
    [MaxLength(2048)] public string MainConfigPath { get; set; } = string.Empty;
    [MaxLength(2048)] public string AccessLogPath { get; set; } = string.Empty;
    [MaxLength(2048)] public string ErrorLogPath { get; set; } = string.Empty;
    [MaxLength(2048)] public string PidPath { get; set; } = string.Empty;
    public int CertificateWarningDays { get; set; } = 30;
    public int KeepConfigVersions { get; set; } = 20;
    public int? ManagementCertificateId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class HttpService
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(20)] public string Protocol { get; set; } = "http";
    [MaxLength(100)] public string ListenAddress { get; set; } = "0.0.0.0";
    public int Port { get; set; } = 80;
    [MaxLength(1000)] public string ServerNames { get; set; } = "_";
    public bool IsEnabled { get; set; } = true;
    public bool RedirectHttpToHttps { get; set; }
    public bool AllowUnderscoresInHeaders { get; set; }
    [MaxLength(32)] public string ClientMaxBodySize { get; set; } = "20m";
    public int? CertificateId { get; set; }
    public CertificateRecord? Certificate { get; set; }
    public List<RouteRule> Routes { get; set; } = [];
    public List<AccessRule> AccessRules { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RouteRule
{
    public int Id { get; set; }
    public int HttpServiceId { get; set; }
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(30)] public string Type { get; set; } = "proxy";
    [MaxLength(1000)] public string Path { get; set; } = "/";
    public int Priority { get; set; }
    [MaxLength(2048)] public string? TargetUrl { get; set; }
    public int? UpstreamGroupId { get; set; }
    [MaxLength(2048)] public string? StaticRoot { get; set; }
    [MaxLength(20)] public string StaticMappingMode { get; set; } = "root";
    [MaxLength(255)] public string IndexFiles { get; set; } = "index.html index.htm";
    [MaxLength(255)] public string? SpaFallback { get; set; }
    [MaxLength(2048)] public string? RedirectTarget { get; set; }
    public int RedirectStatus { get; set; } = 301;
    public int ReturnStatus { get; set; } = 403;
    public bool WebSocketEnabled { get; set; }
    public bool ClientUidFromAddress { get; set; }
    public bool VerifyUpstreamTls { get; set; } = true;
    [MaxLength(255)] public string? UpstreamSni { get; set; }
    public int ConnectTimeoutSeconds { get; set; } = 3;
    public int SendTimeoutSeconds { get; set; } = 300;
    public int ReadTimeoutSeconds { get; set; } = 300;
}

public sealed class UpstreamGroup
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(20)] public string Kind { get; set; } = "http";
    [MaxLength(30)] public string Strategy { get; set; } = "round-robin";
    public List<UpstreamNode> Nodes { get; set; } = [];
}

public sealed class UpstreamNode
{
    public int Id { get; set; }
    public int UpstreamGroupId { get; set; }
    [MaxLength(255)] public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; }
    public int Weight { get; set; } = 1;
    public int MaxFails { get; set; } = 1;
    public int FailTimeoutSeconds { get; set; } = 10;
    public bool IsBackup { get; set; }
    public bool IsDown { get; set; }
}

public sealed class AccessRule
{
    public int Id { get; set; }
    public int HttpServiceId { get; set; }
    public int? RouteRuleId { get; set; }
    [MaxLength(10)] public string Action { get; set; } = "allow";
    [MaxLength(100)] public string Network { get; set; } = "127.0.0.1";
    public int Priority { get; set; }
}

public sealed class TcpService
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = string.Empty;
    [MaxLength(100)] public string ListenAddress { get; set; } = "0.0.0.0";
    public int Port { get; set; }
    public int UpstreamGroupId { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int ConnectTimeoutSeconds { get; set; } = 10;
    public int SessionTimeoutSeconds { get; set; } = 600;
}

public sealed class CertificateRecord
{
    public int Id { get; set; }
    [MaxLength(150)] public string Name { get; set; } = string.Empty;
    [MaxLength(2048)] public string CertificatePath { get; set; } = string.Empty;
    [MaxLength(2048)] public string PrivateKeyPath { get; set; } = string.Empty;
    [MaxLength(500)] public string Subject { get; set; } = string.Empty;
    [MaxLength(500)] public string Issuer { get; set; } = string.Empty;
    [MaxLength(1000)] public string SubjectAlternativeNames { get; set; } = string.Empty;
    [MaxLength(128)] public string Thumbprint { get; set; } = string.Empty;
    [MaxLength(30)] public string Source { get; set; } = "uploaded";
    public DateTimeOffset NotBefore { get; set; }
    public DateTimeOffset NotAfter { get; set; }
    public bool IsManagementCertificate { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ConfigVersion
{
    public int Id { get; set; }
    [MaxLength(40)] public string Version { get; set; } = string.Empty;
    [MaxLength(30)] public string Mode { get; set; } = "generated";
    [MaxLength(30)] public string Status { get; set; } = "draft";
    public string ConfigContent { get; set; } = string.Empty;
    public string? ModelSnapshotJson { get; set; }
    public string? DependencyManifestJson { get; set; }
    public string? ValidationOutput { get; set; }
    public string? FailureReason { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? PublishedAt { get; set; }
}

public sealed class AuditLog
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    [MaxLength(80)] public string UserName { get; set; } = string.Empty;
    [MaxLength(100)] public string Action { get; set; } = string.Empty;
    [MaxLength(100)] public string ObjectType { get; set; } = string.Empty;
    [MaxLength(100)] public string ObjectId { get; set; } = string.Empty;
    [MaxLength(30)] public string Result { get; set; } = "success";
    [MaxLength(100)] public string SourceIp { get; set; } = string.Empty;
    [MaxLength(2000)] public string Detail { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

