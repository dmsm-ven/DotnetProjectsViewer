using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DotnetProjectsViewer.Models;

namespace DotnetProjectsViewer.Services;

public sealed class SolutionScanner
{
    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", ".vs", "node_modules", "packages"
    };

    private static readonly Regex SlnProjectRegex = new(
        "^Project\\(\"[^\"]+\"\\)\\s*=\\s*\"(?<name>[^\"]+)\",\\s*\"(?<path>[^\"]+\\.csproj)\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static readonly Regex NetVersionRegex = new(
        "^net(?<major>\\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public async Task<IReadOnlyList<string>> FindSolutionPathsAsync(
        string rootPath,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(
            () => FindSolutions(rootPath, cancellationToken).ToArray(),
            cancellationToken);
    }

    public Task<SolutionInfo> ScanSolutionAsync(
        string solutionPath,
        string rootPath,
        int latestMajorVersion,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<string> projectPaths = ReadProjectPaths(solutionPath);
            var projects = new List<ProjectInfo>();

            foreach (string projectRelativePath in projectPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string projectPath = Path.GetFullPath(
                    Path.Combine(Path.GetDirectoryName(solutionPath)!, projectRelativePath));

                if (!File.Exists(projectPath) ||
                    !string.Equals(Path.GetExtension(projectPath), ".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                projects.Add(ReadProjectInfo(projectPath, latestMajorVersion));
            }

            return new SolutionInfo(
                Path.GetFileNameWithoutExtension(solutionPath),
                solutionPath,
                rootPath,
                projects);
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<SolutionInfo>> ScanRootAsync(
        string rootPath,
        int latestMajorVersion,
        IProgress<ScanProgress>? progress = null,
        int alreadyFound = 0,
        CancellationToken cancellationToken = default)
    {
        progress?.Report(new ScanProgress("Searching folders for .sln and .slnx files...", 0, 0, alreadyFound));
        IReadOnlyList<string> solutionPaths = await FindSolutionPathsAsync(rootPath, cancellationToken);
        var results = new List<SolutionInfo>();

        for (int index = 0; index < solutionPaths.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SolutionInfo solution = await ScanSolutionAsync(
                solutionPaths[index], rootPath, latestMajorVersion, cancellationToken);
            results.Add(solution);
            progress?.Report(new ScanProgress(
                $"Scanning {solution.Name}", index + 1, solutionPaths.Count, alreadyFound + results.Count));
        }

        return results;
    }

    private static IEnumerable<string> FindSolutions(string rootPath, CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(rootPath);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = pending.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(current);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (string file in files)
            {
                string extension = Path.GetExtension(file);
                if (extension.Equals(".sln", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            string[] directories;
            try
            {
                directories = Directory.GetDirectories(current);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (string directory in directories)
            {
                if (!ExcludedDirectories.Contains(Path.GetFileName(directory)))
                {
                    pending.Push(directory);
                }
            }
        }
    }

    private static IReadOnlyList<string> ReadProjectPaths(string solutionPath)
    {
        if (Path.GetExtension(solutionPath).Equals(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                XDocument document = XDocument.Load(solutionPath);
                return document.Descendants()
                    .Where(element => element.Name.LocalName.Equals("Project", StringComparison.OrdinalIgnoreCase))
                    .Select(element => (string?)element.Attribute("Path"))
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Cast<string>()
                    .ToArray();
            }
            catch (Exception exception) when (exception is IOException or System.Xml.XmlException)
            {
                return [];
            }
        }

        try
        {
            string content = File.ReadAllText(solutionPath);
            return SlnProjectRegex.Matches(content)
                .Select(match => match.Groups["path"].Value)
                .ToArray();
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static string? FindProjectIcon(string projectPath, string applicationIcon)
    {
        string projectDirectory = Path.GetDirectoryName(projectPath)!;

        if (!string.IsNullOrWhiteSpace(applicationIcon) &&
            !applicationIcon.Contains("$(", StringComparison.Ordinal))
        {
            string? configuredIconPath = ResolveIconPath(projectDirectory, applicationIcon);
            if (configuredIconPath is not null)
            {
                return configuredIconPath;
            }
        }

        foreach (string xamlPath in Directory.EnumerateFiles(projectDirectory, "*.xaml", SearchOption.AllDirectories)
                     .Where(path => !path.Split(Path.DirectorySeparatorChar)
                         .Any(part => ExcludedDirectories.Contains(part))))
        {
            try
            {
                XDocument xamlDocument = XDocument.Load(xamlPath);
                XAttribute? iconAttribute = xamlDocument.Root?.DescendantsAndSelf()
                    .Attributes()
                    .FirstOrDefault(attribute =>
                        attribute.Name.LocalName.Equals("Icon", StringComparison.OrdinalIgnoreCase));

                if (iconAttribute is null || string.IsNullOrWhiteSpace(iconAttribute.Value))
                {
                    continue;
                }

                string? resolvedPath = ResolveIconPath(projectDirectory, iconAttribute.Value);
                if (resolvedPath is not null)
                {
                    return resolvedPath;
                }
            }
            catch (Exception exception) when (
                exception is IOException or System.Xml.XmlException or UnauthorizedAccessException)
            {
                // Ignore unrelated or unreadable XAML files.
            }
        }

        return null;
    }

    private static string? ResolveIconPath(string projectDirectory, string iconValue)
    {
        string relativePath = iconValue.Trim();

        if (relativePath.StartsWith("pack://application:,,,/", StringComparison.OrdinalIgnoreCase))
        {
            relativePath = relativePath["pack://application:,,,/".Length..];
        }

        int componentIndex = relativePath.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
        if (componentIndex >= 0)
        {
            relativePath = relativePath[(componentIndex + ";component/".Length)..];
        }

        relativePath = Uri.UnescapeDataString(relativePath)
            .Replace('/', Path.DirectorySeparatorChar);

        if (Uri.TryCreate(iconValue, UriKind.Absolute, out Uri? uri) &&
            !uri.Scheme.Equals("pack", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (Path.IsPathRooted(relativePath))
        {
            return File.Exists(relativePath) ? Path.GetFullPath(relativePath) : null;
        }

        string candidate = Path.GetFullPath(Path.Combine(projectDirectory, relativePath));
        return File.Exists(candidate) ? candidate : null;
    }

    private static ProjectInfo ReadProjectInfo(string projectPath, int latestMajorVersion)
    {
        string projectName = Path.GetFileNameWithoutExtension(projectPath);
        string projectType = "Class Library";
        string? iconPath = null;
        IReadOnlyList<string> targetFrameworks = [];
        bool isTargetFrameworkFromDirectoryBuildProps = false;
        bool? publishReadyToRun = null;
        string? runtimeIdentifier = null;

        try
        {
            XDocument document = XDocument.Load(projectPath);
            XElement? projectElement = document.Root;
            string sdk = (string?)projectElement?.Attribute("Sdk") ?? string.Empty;

            string GetProjectProperty(string name) =>
                document.Descendants()
                    .FirstOrDefault(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?.Value.Trim() ?? string.Empty;

            string useWpf = GetProjectProperty("UseWPF");
            string useWindowsForms = GetProjectProperty("UseWindowsForms");
            string outputType = GetProjectProperty("OutputType");

            if (sdk.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase))
            {
                projectType = "Web";
            }
            else if (useWpf.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                projectType = "WPF";
            }
            else if (useWindowsForms.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                projectType = "Windows Forms";
            }
            else if (outputType.Equals("WinExe", StringComparison.OrdinalIgnoreCase))
            {
                projectType = "Desktop";
            }
            else if (outputType.Equals("Exe", StringComparison.OrdinalIgnoreCase))
            {
                projectType = "Console";
            }

            string frameworksValue = GetProjectProperty("TargetFrameworks");
            if (string.IsNullOrWhiteSpace(frameworksValue))
            {
                frameworksValue = GetProjectProperty("TargetFramework");
            }

            if (string.IsNullOrWhiteSpace(frameworksValue))
            {
                string? directoryBuildPropsPath = FindDirectoryBuildProps(projectPath);
                if (directoryBuildPropsPath is not null)
                {
                    frameworksValue = GetDirectoryBuildPropsTargetFramework(directoryBuildPropsPath);
                    isTargetFrameworkFromDirectoryBuildProps = !string.IsNullOrWhiteSpace(frameworksValue);
                }
            }

            targetFrameworks = frameworksValue
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            string readyToRunValue = GetProjectProperty("PublishReadyToRun");
            if (bool.TryParse(readyToRunValue, out bool parsedReadyToRun))
            {
                publishReadyToRun = parsedReadyToRun;
            }

            runtimeIdentifier = GetProjectProperty("RuntimeIdentifier");
            if (string.IsNullOrWhiteSpace(runtimeIdentifier))
            {
                string runtimeIdentifiers = GetProjectProperty("RuntimeIdentifiers");
                runtimeIdentifier = string.IsNullOrWhiteSpace(runtimeIdentifiers)
                    ? null
                    : string.Join(", ", runtimeIdentifiers.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }

            iconPath = FindProjectIcon(projectPath, GetProjectProperty("ApplicationIcon"));
        }
        catch (Exception exception) when (exception is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            projectType = "Unknown";
        }

        bool isLatestDotnet = targetFrameworks.Count > 0 &&
            targetFrameworks.All(framework =>
                NetVersionRegex.Match(framework) is { Success: true } match &&
                int.TryParse(match.Groups["major"].Value, out int major) &&
                major == latestMajorVersion);

        return new ProjectInfo(
            projectName,
            projectPath,
            projectType,
            iconPath,
            targetFrameworks,
            isLatestDotnet,
            publishReadyToRun,
            runtimeIdentifier,
            isTargetFrameworkFromDirectoryBuildProps);
    }

    private static string? FindDirectoryBuildProps(string projectPath)
    {
        DirectoryInfo? directory = new(Path.GetDirectoryName(projectPath)!);

        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Directory.Build.props");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return null;
    }

    private static string GetDirectoryBuildPropsTargetFramework(string propsPath)
    {
        try
        {
            XDocument document = XDocument.Load(propsPath);

            string GetProperty(string name) =>
                document.Descendants()
                    .FirstOrDefault(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    ?.Value.Trim() ?? string.Empty;

            string frameworks = GetProperty("TargetFrameworks");
            return string.IsNullOrWhiteSpace(frameworks)
                ? GetProperty("TargetFramework")
                : frameworks;
        }
        catch (Exception exception) when (
            exception is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
