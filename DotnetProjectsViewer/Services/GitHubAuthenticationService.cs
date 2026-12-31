using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotnetProjectsViewer.Services;

public sealed class GitHubAuthenticationService(
    IHttpClientFactory httpClientFactory,
    AppPaths appPaths)
{
    private const string ClientId = "Iv23li1i597PoyRCo2e5";
    private const string DeviceCodeEndpoint = "https://github.com/login/device/code";
    private const string TokenEndpoint = "https://github.com/login/oauth/access_token";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DotnetProjectsViewer.GitHubToken.v1");

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient();
    private readonly SemaphoreSlim _tokenRefreshLock = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpiresAt;

    private string RefreshTokenPath => Path.Combine(appPaths.LocalDirectory, "github-refresh-token.dat");

    public bool HasStoredCredentials => File.Exists(RefreshTokenPath);

    public void SignOut() => DeleteStoredCredentials();

    public async Task<GitHubDeviceFlowSession> StartDeviceFlowAsync(
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, DeviceCodeEndpoint)
        {
            Content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("client_id", ClientId),
                new KeyValuePair<string, string>("scope", "offline_access")
            ])
        };

        request.Headers.Accept.ParseAdd("application/json");

        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
        string responseContent = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"GitHub device authorization could not be started ({(int)response.StatusCode}).");
        }

        GitHubDeviceFlowSession? session =
            JsonSerializer.Deserialize<GitHubDeviceFlowSession>(responseContent);

        if (session is null ||
            string.IsNullOrWhiteSpace(session.DeviceCode) ||
            string.IsNullOrWhiteSpace(session.UserCode) ||
            string.IsNullOrWhiteSpace(session.VerificationUri))
        {
            throw new InvalidOperationException(
                "GitHub returned an invalid device authorization response. Check that Device Flow is enabled for the GitHub App.");
        }

        return session;
    }

    public async Task<bool> CompleteDeviceFlowAsync(
        GitHubDeviceFlowSession session,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset expiresAt = DateTimeOffset.UtcNow.AddSeconds(session.ExpiresIn);
        int interval = Math.Max(session.Interval, 5);

        while (DateTimeOffset.UtcNow < expiresAt)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), cancellationToken);

            using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>("client_id", ClientId),
                    new KeyValuePair<string, string>("device_code", session.DeviceCode),
                    new KeyValuePair<string, string>(
                        "grant_type",
                        "urn:ietf:params:oauth:grant-type:device_code")
                ])
            };

            request.Headers.Accept.ParseAdd("application/json");

            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
            string responseContent = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"GitHub authorization polling failed ({(int)response.StatusCode}).");
            }

            using JsonDocument document = JsonDocument.Parse(responseContent);
            JsonElement root = document.RootElement;

            if (root.TryGetProperty("access_token", out JsonElement accessTokenElement))
            {
                string accessToken = accessTokenElement.GetString()
                    ?? throw new InvalidOperationException("GitHub returned an empty access token.");

                int expiresIn = ReadInt(root, "expires_in", 28_800);
                string? refreshToken = ReadString(root, "refresh_token");

                _accessToken = accessToken;
                _accessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn);

                if (!string.IsNullOrWhiteSpace(refreshToken))
                {
                    await SaveRefreshTokenAsync(refreshToken, cancellationToken);
                }

                return true;
            }

            string error = ReadString(root, "error") ?? "unknown_error";

            switch (error)
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    interval += 5;
                    continue;
                case "access_denied":
                    return false;
                case "expired_token":
                    throw new InvalidOperationException(
                        "The GitHub device code has expired. Start the connection process again.");
                default:
                    throw new InvalidOperationException($"GitHub authorization failed: {error}.");
            }
        }

        throw new InvalidOperationException(
            "The GitHub device code expired before authorization was completed.");
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_accessToken) &&
            _accessTokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
        {
            return _accessToken;
        }

        await _tokenRefreshLock.WaitAsync(cancellationToken);
        try
        {
            // Another solution may already have refreshed the token while this call was waiting.
            if (!string.IsNullOrWhiteSpace(_accessToken) &&
                _accessTokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
            {
                return _accessToken;
            }

            if (!File.Exists(RefreshTokenPath))
            {
                return null;
            }

            string refreshToken;

            try
            {
                byte[] encrypted = await File.ReadAllBytesAsync(RefreshTokenPath, cancellationToken);
                byte[] decrypted = ProtectedData.Unprotect(
                    encrypted,
                    Entropy,
                    DataProtectionScope.CurrentUser);
                refreshToken = Encoding.UTF8.GetString(decrypted);
            }
            catch (Exception exception) when (
                exception is CryptographicException or IOException or UnauthorizedAccessException)
            {
                DeleteStoredCredentials();
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
            {
                Content = new FormUrlEncodedContent(
                [
                    new KeyValuePair<string, string>("client_id", ClientId),
                    new KeyValuePair<string, string>("grant_type", "refresh_token"),
                    new KeyValuePair<string, string>("refresh_token", refreshToken)
                ])
            };

            request.Headers.Accept.ParseAdd("application/json");

            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
            string responseContent = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Unauthorized)
                {
                    DeleteStoredCredentials();
                }

                return null;
            }

            using JsonDocument document = JsonDocument.Parse(responseContent);
            JsonElement root = document.RootElement;

            if (!root.TryGetProperty("access_token", out JsonElement accessTokenElement))
            {
                string error = ReadString(root, "error") ?? "unknown_error";

                if (error is "bad_refresh_token" or "invalid_grant")
                {
                    DeleteStoredCredentials();
                    return null;
                }

                throw new InvalidOperationException($"GitHub token refresh failed: {error}.");
            }

            _accessToken = accessTokenElement.GetString();
            _accessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(ReadInt(root, "expires_in", 28_800));

            string? rotatedRefreshToken = ReadString(root, "refresh_token");
            if (!string.IsNullOrWhiteSpace(rotatedRefreshToken))
            {
                await SaveRefreshTokenAsync(rotatedRefreshToken, cancellationToken);
            }

            return _accessToken;
        }
        finally
        {
            _tokenRefreshLock.Release();
        }
    }

    private async Task SaveRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        byte[] encrypted = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(refreshToken),
            Entropy,
            DataProtectionScope.CurrentUser);

        string temporaryPath = RefreshTokenPath + ".tmp";
        await File.WriteAllBytesAsync(temporaryPath, encrypted, cancellationToken);
        File.Move(temporaryPath, RefreshTokenPath, overwrite: true);
    }

    private void DeleteStoredCredentials()
    {
        _accessToken = null;
        _accessTokenExpiresAt = DateTimeOffset.MinValue;

        if (File.Exists(RefreshTokenPath))
        {
            File.Delete(RefreshTokenPath);
        }
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int ReadInt(JsonElement element, string propertyName, int fallback) =>
        element.TryGetProperty(propertyName, out JsonElement value) &&
        value.TryGetInt32(out int result)
            ? result
            : fallback;
}

public sealed record GitHubDeviceFlowSession(
    [property: JsonPropertyName("device_code")] string DeviceCode,
    [property: JsonPropertyName("user_code")] string UserCode,
    [property: JsonPropertyName("verification_uri")] string VerificationUri,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("interval")] int Interval);
