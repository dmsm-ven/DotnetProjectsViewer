using System.IO;
using System.Net.Http;
using System.Text.Json;
using Dapper;
using DotnetProjectsViewer.Models;
using Microsoft.Data.Sqlite;

namespace DotnetProjectsViewer.Services;

public sealed class DotnetVersionService(
    HttpClient httpClient,
    AppPaths appPaths)
{
    private const string ReleaseIndexUrl =
        "https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json";

    private const string CacheKey = "latest-dotnet-version";

    public async Task<DotnetVersionInfo> GetLatestAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            DotnetVersionInfo latest = await FetchLatestAsync(cancellationToken);
            await SaveCacheAsync(latest, cancellationToken);
            return latest;
        }
        catch (HttpRequestException)
        {
            return await GetCachedOrThrowAsync(cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return await GetCachedOrThrowAsync(cancellationToken);
        }
        catch (JsonException)
        {
            return await GetCachedOrThrowAsync(cancellationToken);
        }
    }

    private async Task<DotnetVersionInfo> FetchLatestAsync(
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await httpClient.GetAsync(
            ReleaseIndexUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);

        JsonElement latestChannel = document.RootElement
            .EnumerateArray()
            .Where(item => item.TryGetProperty("channel-version", out _))
            .Where(item => Version.TryParse(
                item.GetProperty("channel-version").GetString(),
                out _))
            .OrderByDescending(item =>
                Version.Parse(item.GetProperty("channel-version").GetString()!))
            .First();

        string channelVersion = latestChannel.GetProperty("channel-version").GetString()
            ?? throw new JsonException("The .NET channel version is missing.");

        string latestRelease = latestChannel.TryGetProperty("latest-release", out JsonElement release)
            ? release.GetString() ?? channelVersion
            : channelVersion;

        return new DotnetVersionInfo(
            channelVersion,
            latestRelease,
            DateTime.UtcNow);
    }

    private async Task SaveCacheAsync(
        DotnetVersionInfo versionInfo,
        CancellationToken cancellationToken)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO app_cache (cache_key, cache_value, updated_at)
            VALUES (@CacheKey, @CacheValue, @UpdatedAt)
            ON CONFLICT(cache_key) DO UPDATE SET
                cache_value = excluded.cache_value,
                updated_at = excluded.updated_at;
            """;

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                CacheKey,
                CacheValue = JsonSerializer.Serialize(versionInfo),
                UpdatedAt = versionInfo.RetrievedAtUtc.ToString("O")
            },
            cancellationToken: cancellationToken));
    }

    private async Task<DotnetVersionInfo> GetCachedOrThrowAsync(
        CancellationToken cancellationToken)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT cache_value
            FROM app_cache
            WHERE cache_key = @CacheKey;
            """;

        string? cachedValue = await connection.QuerySingleOrDefaultAsync<string>(
            new CommandDefinition(sql, new { CacheKey }, cancellationToken: cancellationToken));

        if (cachedValue is not null)
        {
            DotnetVersionInfo? cached = JsonSerializer.Deserialize<DotnetVersionInfo>(cachedValue);

            if (cached is not null)
            {
                return cached;
            }
        }

        throw new InvalidOperationException(
            "The latest .NET version could not be retrieved and no cached version is available.");
    }

    private SqliteConnection CreateConnection() =>
        new(new SqliteConnectionStringBuilder
        {
            DataSource = appPaths.DatabasePath,
            ForeignKeys = true
        }.ToString());
}
