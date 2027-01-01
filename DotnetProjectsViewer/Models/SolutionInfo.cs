namespace DotnetProjectsViewer.Models;

public sealed record SolutionInfo(
    string Name,
    string Path,
    string RootPath,
    IReadOnlyList<ProjectInfo> Projects)
{
    private IReadOnlyList<ProjectInfo> WpfProjects => Projects
        .Where(project => project.Type.Equals("WPF", StringComparison.OrdinalIgnoreCase))
        .ToArray();

    public GitStatusInfo GitStatus { get; init; } = GitStatusInfo.NotChecked;

    public bool IsGitStatusLoading { get; init; } = true;

    public DateTimeOffset? LastGitCommitDate { get; init; }

    public string LastGitCommitDateDisplay =>
        LastGitCommitDate?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? string.Empty;

    public bool HasApplicationIcon => Projects.Any(project =>
        !string.IsNullOrWhiteSpace(project.IconPath));

    public string ApplicationIconDisplay =>
        HasApplicationIcon ? "Icon available" : "Icon missing";

    public bool IsDetailsLoading { get; init; } = true;

    public string? DetailsError { get; init; }

    public bool HasProjects => Projects.Count > 0;

    public string? IconPath => Projects
        .Select(project => project.IconPath)
        .FirstOrDefault(iconPath => !string.IsNullOrWhiteSpace(iconPath));

    public bool IsLatestDotnet
    {
        get
        {
            ProjectInfo[] projectsWithTargetFramework = Projects
                .Where(project => project.TargetFrameworks.Count > 0)
                .ToArray();

            return projectsWithTargetFramework.Length > 0 &&
                projectsWithTargetFramework.All(project => project.IsLatestDotnet);
        }
    }

    public string DotnetVersionDisplay
    {
        get
        {
            string[] versions = Projects
                .SelectMany(project => project.TargetFrameworks)
                .Select(FormatTargetFramework)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return versions.Length == 0
                ? IsDetailsLoading ? "Loading project details..." : ".NET version not specified"
                : string.Join(" / ", versions);
        }
    }

    public string SolutionFormat =>
        System.IO.Path.GetExtension(Path).Equals(".slnx", StringComparison.OrdinalIgnoreCase)
            ? "SLNX"
            : "SLN";

    public bool HasWpfProject => WpfProjects.Count > 0;

    public bool BuildSettingsIsGreen => HasWpfProject &&
        WpfProjects.All(project =>
            project.PublishReadyToRun == true &&
            !string.IsNullOrWhiteSpace(project.RuntimeIdentifier) &&
            project.RuntimeIdentifier.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Any(identifier => identifier.Trim().Equals("win-x64", StringComparison.OrdinalIgnoreCase)));

    public bool HasUnsetReadyToRun => HasWpfProject &&
        WpfProjects.All(project => project.PublishReadyToRun is null);

    public string BuildSettingsDisplay
    {
        get
        {
            string[] settings = WpfProjects
                .Select(project => project.BuildSettingsDisplay)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return settings.Length == 0 ? string.Empty : string.Join(" / ", settings);
        }
    }

    public IReadOnlyList<string> FilterTags
    {
        get
        {
            List<string> tags = Projects
                .SelectMany(project => project.TargetFrameworks)
                .Select(FormatTargetFramework)
                .Where(version => version.StartsWith(".NET ", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (HasWpfProject)
            {
                string[] architectures = WpfProjects
                    .Where(project => !string.IsNullOrWhiteSpace(project.RuntimeIdentifier))
                    .SelectMany(project => project.RuntimeIdentifier!.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    .Select(identifier => identifier.Trim().ToLowerInvariant())
                    .Select(identifier => identifier switch
                    {
                        "win-x64" => "ReadyToRun x64",
                        "win-x86" => "ReadyToRun x86",
                        "win-arm64" => "ReadyToRun ARM64",
                        _ => $"ReadyToRun {identifier}"
                    })
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (architectures.Length == 0)
                {
                    tags.Add("ReadyToRun (no architecture)");
                }
                else
                {
                    tags.AddRange(architectures);
                }
            }

            tags.Add(SolutionFormat);
            if (HasProjects && !IsDetailsLoading)
            {
                tags.Add(HasApplicationIcon ? "Icon available" : "Icon missing");
            }
            tags.Add(GitStatus.Display);
            return tags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    private static string FormatTargetFramework(string framework)
    {
        if (framework.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase))
        {
            return $".NET Standard {framework["netstandard".Length..]}";
        }

        if (framework.StartsWith("netcoreapp", StringComparison.OrdinalIgnoreCase))
        {
            return $".NET Core {framework["netcoreapp".Length..]}";
        }

        if (framework.StartsWith("net", StringComparison.OrdinalIgnoreCase) &&
            framework.Length > 3 &&
            char.IsDigit(framework[3]))
        {
            string version = framework[3..];
            if (!version.Contains('.') && version.Length >= 2 && version[0] == '4')
            {
                version = version.Length == 2
                    ? $"4.{version[1]}"
                    : $"4.{version[1]}.{version[2..]}";

                return $".NET Framework {version}";
            }

            int separatorIndex = version.IndexOf('.');
            if (separatorIndex >= 0)
            {
                version = version[..separatorIndex];
            }

            return $".NET {version}";
        }

        return framework;
    }
}
