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
}
