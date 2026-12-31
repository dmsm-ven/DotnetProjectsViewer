namespace DotnetProjectsViewer.Models;

public sealed record ProjectInfo(
    string Name,
    string Path,
    string Type,
    string? IconPath,
    IReadOnlyList<string> TargetFrameworks,
    bool IsLatestDotnet)
{
    public string TargetFrameworkDisplay => TargetFrameworks.Count == 0
        ? "TFM not specified"
        : string.Join(", ", TargetFrameworks);
}
