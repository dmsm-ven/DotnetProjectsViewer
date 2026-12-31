using System.IO;
using Dapper;
using DotnetProjectsViewer.Models;
using Microsoft.Data.Sqlite;

namespace DotnetProjectsViewer.Services;

public sealed class ScanRootService(AppPaths appPaths)
{
    private SqliteConnection CreateConnection() => new(
        new SqliteConnectionStringBuilder
        {
            DataSource = appPaths.DatabasePath,
            ForeignKeys = true
        }.ToString());

    public async Task<IReadOnlyList<ScanRoot>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT id AS Id, path AS Path, added_at AS AddedAt
            FROM scan_roots
            ORDER BY added_at;
            """;

        return (await connection.QueryAsync<ScanRoot>(
            new CommandDefinition(sql, cancellationToken: cancellationToken))).AsList();
    }

    public async Task<bool> AddAsync(string path, CancellationToken cancellationToken = default)
    {
        string normalizedPath = Path.GetFullPath(path.Trim())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!Directory.Exists(normalizedPath))
        {
            throw new DirectoryNotFoundException($"Folder does not exist: {normalizedPath}");
        }

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT OR IGNORE INTO scan_roots (path, added_at)
            VALUES (@Path, @AddedAt);
            """;

        int affected = await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { Path = normalizedPath, AddedAt = DateTime.UtcNow.ToString("O") },
            cancellationToken: cancellationToken));

        return affected > 0;
    }
}