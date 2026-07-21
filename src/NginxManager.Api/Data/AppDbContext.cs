using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Models;

namespace NginxManager.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<AdminUser> Users => Set<AdminUser>();
    public DbSet<SystemSetting> Settings => Set<SystemSetting>();
    public DbSet<HttpService> HttpServices => Set<HttpService>();
    public DbSet<RouteRule> Routes => Set<RouteRule>();
    public DbSet<UpstreamGroup> UpstreamGroups => Set<UpstreamGroup>();
    public DbSet<UpstreamNode> UpstreamNodes => Set<UpstreamNode>();
    public DbSet<AccessRule> AccessRules => Set<AccessRule>();
    public DbSet<TcpService> TcpServices => Set<TcpService>();
    public DbSet<CertificateRecord> Certificates => Set<CertificateRecord>();
    public DbSet<ConfigVersion> ConfigVersions => Set<ConfigVersion>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminUser>().HasIndex(x => x.UserName).IsUnique();
        modelBuilder.Entity<HttpService>().HasIndex(x => x.Name).IsUnique();
        modelBuilder.Entity<UpstreamGroup>().HasIndex(x => x.Name).IsUnique();
        modelBuilder.Entity<CertificateRecord>().HasIndex(x => x.Thumbprint).IsUnique();
        modelBuilder.Entity<ConfigVersion>().HasIndex(x => x.Version).IsUnique();

        modelBuilder.Entity<HttpService>()
            .HasMany(x => x.Routes)
            .WithOne()
            .HasForeignKey(x => x.HttpServiceId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<HttpService>()
            .HasMany(x => x.AccessRules)
            .WithOne()
            .HasForeignKey(x => x.HttpServiceId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<UpstreamGroup>()
            .HasMany(x => x.Nodes)
            .WithOne()
            .HasForeignKey(x => x.UpstreamGroupId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

