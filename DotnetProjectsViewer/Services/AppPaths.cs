using System.IO;

namespace DotnetProjectsViewer.Services;

public sealed class AppPaths
{
    public string RoamingDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DotnetProjectsViewer");

    public string LocalDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DotnetProjectsViewer");

    public string DatabasePath => Path.Combine(LocalDirectory, "dotnet-projects.db");

    public string CacheDirectory => Path.Combine(LocalDirectory, "Cache");

    public string LogsDirectory => Path.Combine(LocalDirectory, "Logs");

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(RoamingDirectory);
        Directory.CreateDirectory(LocalDirectory);
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
