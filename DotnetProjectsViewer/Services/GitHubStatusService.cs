using System.Net.Http;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DotnetProjectsViewer.Models;

namespace DotnetProjectsViewer.Services;

public sealed class GitHubStatusService(
    IHttpClientFactory httpClientFactory,
    GitHubAuthenticationService authenticationService)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient();

    public Task<DateTimeOffset?> GetLastCommitDateAsync(
        string solutionPath,
        CancellationToken cancellationToken = default)
    {
        string? workingDirectory = Path.GetDirectoryName(solutionPath);
        if (string.IsNullOrWhiteSpace(workingDirectory))
        {
            return Task.FromResult<DateTimeOffset?>(null);
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            string? commitDate = RunGit(workingDirectory, "show", "-s", "--format=%cI", "HEAD");
            return DateTimeOffset.TryParse(
                commitDate,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out DateTimeOffset parsedDate)
                ? parsedDate
                : (DateTimeOffset?)null;
        }, cancellationToken);
    }

    public async Task<GitStatusInfo> GetStatusAsync(
        string solutionPath,
        CancellationToken cancellationToken = default)
    {
        LocalGitInfo? local = await Task.Run(
            () => ReadLocalGitInfo(solutionPath),
            cancellationToken);

        if (local is null)
        {
            return GitStatusInfo.NotInGit;
        }

        if (string.IsNullOrWhiteSpace(local.Branch))
        {
            return GitStatusInfo.DifferentCommits with { Display = "Detached HEAD" };
        }

        try
        {
            string? accessToken = await authenticationService.GetAccessTokenAsync(cancellationToken);

            string repositoryUrl =
                $"https://api.github.com/repos/{Uri.EscapeDataString(local.Owner)}/{Uri.EscapeDataString(local.Repository)}";

            using HttpResponseMessage repositoryResponse =
                await SendGitHubRequestAsync(repositoryUrl, accessToken, cancellationToken);

            if (repositoryResponse.StatusCode == HttpStatusCode.NotFound ||
                repositoryResponse.StatusCode == HttpStatusCode.Unauthorized ||
                (repositoryResponse.StatusCode == HttpStatusCode.Forbidden &&
                 !string.IsNullOrWhiteSpace(accessToken)))
            {
                return GitStatusInfo.AccessRequired;
            }

            if (!repositoryResponse.IsSuccessStatusCode)
            {
                return GitStatusInfo.CheckFailed(
                    $"Repository lookup returned HTTP {(int)repositoryResponse.StatusCode}.");
            }

            string branchUrl =
                $"{repositoryUrl}/branches/{Uri.EscapeDataString(local.Branch)}";

            using HttpResponseMessage branchResponse =
                await SendGitHubRequestAsync(branchUrl, accessToken, cancellationToken);

            if (branchResponse.StatusCode == HttpStatusCode.NotFound)
            {
                return GitStatusInfo.BranchNotFound;
            }

            if (!branchResponse.IsSuccessStatusCode)
            {
                return GitStatusInfo.CheckFailed(
                    $"Branch lookup returned HTTP {(int)branchResponse.StatusCode}.");
            }

            using JsonDocument branchDocument = JsonDocument.Parse(
                await branchResponse.Content.ReadAsStringAsync(cancellationToken));

            JsonElement commit = branchDocument.RootElement.GetProperty("commit");
            string remoteSha = commit.GetProperty("sha").GetString() ?? string.Empty;
            JsonElement commitData = commit.GetProperty("commit");
            string? remoteDateText =
                commitData.GetProperty("committer").GetProperty("date").GetString();

            if (!DateTimeOffset.TryParse(
                    local.CommitDate,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out DateTimeOffset localDate) ||
                !DateTimeOffset.TryParse(
                    remoteDateText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out DateTimeOffset remoteDate))
            {
                return GitStatusInfo.CheckFailed("Could not read the latest commit date.");
            }

            string branchDescription = $"{local.Owner}/{local.Repository} · {local.Branch}";

            if (string.Equals(local.CommitSha, remoteSha, StringComparison.OrdinalIgnoreCase))
            {
                return GitStatusInfo.UpToDate with { Details = branchDescription };
            }

            if (remoteDate > localDate)
            {
                return GitStatusInfo.UpdatesAvailable with
                {
                    Details = $"{branchDescription}\nGitHub: {remoteDate.ToLocalTime():g}; local: {localDate.ToLocalTime():g}"
                };
            }

            if (remoteDate < localDate)
            {
                return GitStatusInfo.UpToDate with
                {
                    Details = $"{branchDescription}\nThe local branch has a newer commit date than GitHub."
                };
            }

            return GitStatusInfo.DifferentCommits with { Details = branchDescription };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            return GitStatusInfo.CheckFailed(exception.Message);
        }
        catch (JsonException exception)
        {
            return GitStatusInfo.CheckFailed(exception.Message);
        }
        catch (Exception exception)
        {
            return GitStatusInfo.CheckFailed(exception.Message);
        }
    }

    private async Task<HttpResponseMessage> SendGitHubRequestAsync(
        string url,
        string? accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("DotnetProjectsViewer");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        return await _httpClient.SendAsync(request, cancellationToken);
    }

    private static LocalGitInfo? ReadLocalGitInfo(string solutionPath)
    {
        string? workingDirectory = Path.GetDirectoryName(solutionPath);
        if (string.IsNullOrWhiteSpace(workingDirectory))
        {
            return null;
        }

        string? repositoryRoot = RunGit(workingDirectory, "rev-parse", "--show-toplevel");
        if (string.IsNullOrWhiteSpace(repositoryRoot))
        {
            return null;
        }

        string? branch = RunGit(workingDirectory, "branch", "--show-current");
        string? commitSha = RunGit(workingDirectory, "rev-parse", "HEAD");
        string? commitDate = RunGit(workingDirectory, "show", "-s", "--format=%cI", "HEAD");

        if (string.IsNullOrWhiteSpace(commitSha) || string.IsNullOrWhiteSpace(commitDate))
        {
            return null;
        }

        string[] remotes = (RunGit(workingDirectory, "remote") ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .OrderBy(remote => remote.Equals("origin", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ToArray();

        foreach (string remote in remotes)
        {
            string? remoteUrl = RunGit(workingDirectory, "remote", "get-url", remote);
            if (TryParseGitHubRemote(remoteUrl, out string owner, out string repository))
            {
                return new LocalGitInfo(owner, repository, branch ?? string.Empty, commitSha, commitDate);
            }
        }

        return null;
    }

    private static string? RunGit(string workingDirectory, params string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };

            foreach (string argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using Process? process = Process.Start(startInfo);
            if (process is null || !process.WaitForExit(5_000))
            {
                try
                {
                    process?.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // The process has already exited.
                }

                return null;
            }

            string output = process.StandardOutput.ReadToEnd().Trim();
            return process.ExitCode == 0 ? output : null;
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool TryParseGitHubRemote(
        string? remoteUrl,
        out string owner,
        out string repository)
    {
        owner = string.Empty;
        repository = string.Empty;

        if (string.IsNullOrWhiteSpace(remoteUrl))
        {
            return false;
        }

        string value = remoteUrl.Trim();
        string path;

        if (value.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase))
        {
            path = value["git@github.com:".Length..];
        }
        else if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
                 uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            path = uri.AbsolutePath.Trim('/');
        }
        else
        {
            return false;
        }

        string[] parts = path.TrimEnd('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        owner = parts[0];
        repository = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? parts[1][..^4]
            : parts[1];

        return !string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repository);
    }

    private sealed record LocalGitInfo(
        string Owner,
        string Repository,
        string Branch,
        string CommitSha,
        string CommitDate);
}
