using Dapper;
using DotnetProjectsViewer.Services;
using Microsoft.Data.Sqlite;

namespace DotnetProjectsViewer.Data;

public sealed class DatabaseInitializer(AppPaths appPaths)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = appPaths.DatabasePath,
                ForeignKeys = true
            }.ToString());

        await connection.OpenAsync(cancellationToken);

        const string sql = """
            CREATE TABLE IF NOT EXISTS scan_roots
            (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                path TEXT NOT NULL UNIQUE,
                added_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS solutions
            (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                scan_root_id INTEGER NOT NULL,
                path TEXT NOT NULL UNIQUE,
                name TEXT NOT NULL,
                last_scanned_at TEXT,
                FOREIGN KEY (scan_root_id) REFERENCES scan_roots(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS projects
            (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                solution_id INTEGER NOT NULL,
                path TEXT NOT NULL UNIQUE,
                name TEXT NOT NULL,
                target_frameworks TEXT NOT NULL DEFAULT '',
                is_outdated INTEGER NOT NULL DEFAULT 0,
                scan_error TEXT,
                FOREIGN KEY (solution_id) REFERENCES solutions(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS app_cache
            (
                cache_key TEXT PRIMARY KEY,
                cache_value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            """;

        await connection.ExecuteAsync(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }
}
