namespace DotnetProjectsViewer.Models;

public sealed record ProjectInfo(
    string Name,
    string Path,
    string Type,
    string? IconPath,
    IReadOnlyList<string> TargetFrameworks,
    bool IsLatestDotnet,
    bool? PublishReadyToRun,
    string? RuntimeIdentifier,
    bool IsTargetFrameworkFromDirectoryBuildProps)
{
    public string TargetFrameworkDisplay
    {
        get
        {
            if (TargetFrameworks.Count == 0)
            {
                return "TFM not specified";
            }

            string frameworks = string.Join(", ", TargetFrameworks);
            return IsTargetFrameworkFromDirectoryBuildProps
                ? $"{frameworks} (from Directory.Build.props file)"
                : frameworks;
        }
    }

    public string BuildSettingsDisplay
    {
        get
        {
            string readyToRun = PublishReadyToRun switch
            {
                true => "ReadyToRun: On",
                false => "ReadyToRun: Off",
                _ => "ReadyToRun"
            };

            return string.IsNullOrWhiteSpace(RuntimeIdentifier)
                ? readyToRun
                : $"{readyToRun} · {RuntimeIdentifier}";
        }
    }
}
