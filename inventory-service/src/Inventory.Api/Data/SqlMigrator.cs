using Npgsql;

namespace Inventory.Api.Data;

public static class SqlMigrator
{
    public static async Task RunAsync(string connectionString, string migrationFolder, ILogger logger)
    {
        if (!Directory.Exists(migrationFolder))
            throw new DirectoryNotFoundException($"Khong tim thay thu muc migration: {migrationFolder}");

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();

        const string createHistorySql = """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version VARCHAR(64) PRIMARY KEY,
                script VARCHAR(255) NOT NULL,
                applied_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );
            """;
        await using (var cmd = new NpgsqlCommand(createHistorySql, conn))
            await cmd.ExecuteNonQueryAsync();

        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = new NpgsqlCommand("SELECT version FROM schema_migrations;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                applied.Add(reader.GetString(0));
        }

        var files = Directory.GetFiles(migrationFolder, "V*__*.sql")
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var version = fileName.Split("__", 2)[0];
            if (applied.Contains(version))
                continue;

            var sql = await File.ReadAllTextAsync(file);
            await using var tx = await conn.BeginTransactionAsync();
            await using (var execCmd = new NpgsqlCommand(sql, conn, tx))
                await execCmd.ExecuteNonQueryAsync();

            await using (var logCmd = new NpgsqlCommand(
                "INSERT INTO schema_migrations(version, script) VALUES (@v, @s);", conn, tx))
            {
                logCmd.Parameters.AddWithValue("v", version);
                logCmd.Parameters.AddWithValue("s", fileName);
                await logCmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            logger.LogInformation("Applied SQL migration {Script}", fileName);
        }
    }
}

