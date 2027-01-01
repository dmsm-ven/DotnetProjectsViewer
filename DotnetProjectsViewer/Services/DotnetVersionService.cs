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
        DotnetVersionInfo? cached = await GetCachedAsync(cancellationToken);

        if (cached is not null &&
            cached.RetrievedAtUtc.ToLocalTime().Date == DateTime.Now.Date)
        {
            return cached;
        }

        try
        {
            DotnetVersionInfo latest = await FetchLatestAsync(cancellationToken);
            await SaveCacheAsync(latest, cancellationToken);
            return latest;
        }
        catch (HttpRequestException)
        {
            return cached ?? throw new InvalidOperationException(
                "The latest .NET version could not be retrieved and no cached version is available.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return cached ?? throw new InvalidOperationException(
                "The latest .NET version could not be retrieved and no cached version is available.");
        }
        catch (JsonException)
        {
            return cached ?? throw new InvalidOperationException(
                "The latest .NET version could not be retrieved and no cached version is available.");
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

        JsonElement channels = FindChannelArray(document.RootElement);

        JsonElement? latestChannel = channels.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.Object)
            .Where(item => item.TryGetProperty("channel-version", out JsonElement channel) &&
                           channel.ValueKind == JsonValueKind.String &&
                           Version.TryParse(channel.GetString(), out _))
            .OrderByDescending(item =>
                Version.Parse(item.GetProperty("channel-version").GetString()!))
            .Cast<JsonElement?>()
            .FirstOrDefault();

        if (latestChannel is null)
        {
            throw new JsonException("The .NET release index does not contain a valid channel version.");
        }

        string channelVersion = latestChannel.Value.GetProperty("channel-version").GetString()
            ?? throw new JsonException("The .NET channel version is missing.");

        string latestRelease = latestChannel.Value.TryGetProperty("latest-release", out JsonElement release) &&
                               release.ValueKind == JsonValueKind.String
            ? release.GetString() ?? channelVersion
            : channelVersion;

        return new DotnetVersionInfo(
            channelVersion,
            latestRelease,
            DateTime.UtcNow);
    }

    private static JsonElement FindChannelArray(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root;
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Array &&
                    property.Value.EnumerateArray().Any(item =>
                        item.ValueKind == JsonValueKind.Object &&
                        item.TryGetProperty("channel-version", out _)))
                {
                    return property.Value;
                }
            }
        }

        throw new JsonException("Unexpected .NET release index JSON structure.");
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

    private async Task<DotnetVersionInfo?> GetCachedAsync(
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

        return null;
    }

    private SqliteConnection CreateConnection() =>
        new(new SqliteConnectionStringBuilder
        {
            DataSource = appPaths.DatabasePath,
            ForeignKeys = true
        }.ToString());
}
