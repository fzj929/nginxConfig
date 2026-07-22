using System.Data;
using Microsoft.EntityFrameworkCore;
using NginxManager.Api.Data;

namespace NginxManager.Api.Services;

public static class DatabaseSchemaUpgradeService
{
    public static async Task UpgradeAsync(AppDbContext db, CancellationToken ct = default)
    {
        var provider = db.Database.ProviderName ?? string.Empty;
        var priorityAdded = provider.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
            ? await EnsureSqliteRoutePriorityAsync(db, ct)
            : provider.Contains("MySql", StringComparison.OrdinalIgnoreCase)
                ? await EnsureMySqlRoutePriorityAsync(db, ct)
                : false;

        if (!priorityAdded) return;

        var routes = await db.Routes.OrderBy(x => x.HttpServiceId).ThenBy(x => x.Id).ToListAsync(ct);
        foreach (var group in routes.GroupBy(x => x.HttpServiceId))
        {
            var ordered = group.OrderBy(x => x.Id).ToList();
            for (var index = 0; index < ordered.Count; index++)
                ordered[index].Priority = ordered.Count - index;
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task<bool> EnsureSqliteRoutePriorityAsync(AppDbContext db, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "PRAGMA table_info(\"Routes\")";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (string.Equals(reader.GetString(1), "Priority", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            await reader.DisposeAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Routes\" ADD COLUMN \"Priority\" INTEGER NOT NULL DEFAULT 0", ct);
            return true;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> EnsureMySqlRoutePriorityAsync(AppDbContext db, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Routes' AND COLUMN_NAME = 'Priority'";
            var count = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
            if (count > 0) return false;
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Routes` ADD COLUMN `Priority` int NOT NULL DEFAULT 0", ct);
            return true;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
