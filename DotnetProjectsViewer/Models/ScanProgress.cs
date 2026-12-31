namespace DotnetProjectsViewer.Models;

public sealed record ScanProgress(
    string Message,
    int Completed,
    int Total,
    int FoundSolutions);