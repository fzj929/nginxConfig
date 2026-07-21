namespace NginxManager.Api.Contracts;

public sealed record InitializeRequest(string UserName, string Password, string NginxRoot);
public sealed record LoginRequest(string UserName, string Password);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record NginxRootRequest(string NginxRoot);
public sealed record NginxActionRequest(string Action);
public sealed record ImportConfigRequest(string Path, string? DisplayName);
public sealed record GenerateCertificateRequest(string Name, string[] SubjectAlternativeNames, int ValidDays = 365);
public sealed record TailLogRequest(string Kind = "error", int Lines = 200, string? Search = null);

