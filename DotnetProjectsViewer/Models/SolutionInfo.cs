namespace DotnetProjectsViewer.Models;

public sealed record SolutionInfo(
    string Name,
    string Path,
    string RootPath,
    IReadOnlyList<ProjectInfo> Projects)
{
    public string? IconPath => Projects
        .Select(project => project.IconPath)
        .FirstOrDefault(iconPath => !string.IsNullOrWhiteSpace(iconPath));

    public bool IsLatestDotnet => Projects.Count > 0 &&
        Projects.All(project => project.IsLatestDotnet);

    public string SolutionFormat =>
        System.IO.Path.GetExtension(Path).Equals(".slnx", StringComparison.OrdinalIgnoreCase)
            ? "SLNX"
            : "SLN";

    public bool BuildSettingsIsGreen => Projects.Count > 0 &&
        Projects.All(project =>
            project.PublishReadyToRun == true &&
            !string.IsNullOrWhiteSpace(project.RuntimeIdentifier) &&
            project.RuntimeIdentifier.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Any(identifier => identifier.Trim().Equals("win-x64", StringComparison.OrdinalIgnoreCase)));

    public bool HasUnsetReadyToRun => Projects.Any(project => project.PublishReadyToRun is null);

    public string BuildSettingsDisplay
    {
        get
        {
            string[] settings = Projects
                .Select(project => project.BuildSettingsDisplay)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return settings.Length == 0 ? "Build settings not set" : string.Join(" / ", settings);
        }
    }
}
