namespace DotnetProjectsViewer.Models;

public sealed record ProjectInfo(
    string Name,
    string Path,
    string Type,
    string? IconPath,
    IReadOnlyList<string> TargetFrameworks,
    bool IsLatestDotnet,
    bool? PublishReadyToRun,
    string? RuntimeIdentifier)
{
    public string TargetFrameworkDisplay => TargetFrameworks.Count == 0
        ? "TFM not specified"
        : string.Join(", ", TargetFrameworks);

    public string BuildSettingsDisplay
    {
        get
        {
            string readyToRun = PublishReadyToRun switch
            {
                true => "ReadyToRun: On",
                false => "ReadyToRun: Off",
                _ => "ReadyToRun: Not set"
            };

            return string.IsNullOrWhiteSpace(RuntimeIdentifier)
                ? readyToRun
                : $"{readyToRun} · {RuntimeIdentifier}";
        }
    }
}
