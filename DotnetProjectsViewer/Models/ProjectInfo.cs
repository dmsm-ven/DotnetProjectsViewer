namespace DotnetProjectsViewer.Models;

public sealed record ProjectInfo(
    string Name,
    string Path,
    string Type,
    string? IconPath,
    IReadOnlyList<string> TargetFrameworks,
    bool IsLatestDotnet);
