using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DotnetProjectsViewer.Models;
using DotnetProjectsViewer.Services;

namespace DotnetProjectsViewer.ViewModels;

public partial class MainViewModel(
    ScanRootService scanRootService,
    SolutionScanner solutionScanner,
    DotnetVersionService dotnetVersionService,
    GitHubStatusService gitHubStatusService,
    GitHubAuthenticationService gitHubAuthenticationService) : ObservableObject
{
    [ObservableProperty]
    private string _applicationTitle = "DotnetProjectsViewer";

    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    private double _scanProgress;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private string _latestDotnetVersion = "Checking latest .NET version...";

    [ObservableProperty]
    private string _latestDotnetCheckedAt = string.Empty;

    [ObservableProperty]
    private bool _isGitHubConnected = gitHubAuthenticationService.HasStoredCredentials;


    private int _latestMajorVersion;

    public ObservableCollection<RootSummary> RootSummaries { get; } = [];
    public ObservableCollection<SolutionInfo> Solutions { get; } = [];
    public ObservableCollection<SolutionInfo> FilteredSolutions { get; } = [];
    public ObservableCollection<BadgeFilterGroup> BadgeFilterGroups { get; } = [];

    public int TotalSolutionCount => Solutions.Count;

    public int FilteredSolutionCount => FilteredSolutions.Count;

    public Task<GitHubDeviceFlowSession> StartGitHubSignInAsync(CancellationToken cancellationToken = default) =>
        gitHubAuthenticationService.StartDeviceFlowAsync(cancellationToken);

    public void SignOutFromGitHub()
    {
        gitHubAuthenticationService.SignOut();
        IsGitHubConnected = false;
    }

    public async Task<bool> CompleteGitHubSignInAsync(
        GitHubDeviceFlowSession session,
        CancellationToken cancellationToken = default)
    {
        StatusMessage = "Waiting for GitHub authorization...";
        bool connected = await gitHubAuthenticationService.CompleteDeviceFlowAsync(session, cancellationToken);
        IsGitHubConnected = connected || gitHubAuthenticationService.HasStoredCredentials;
        return connected;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        IsScanning = true;
        IsProgressIndeterminate = true;
        ScanProgress = 0;
        StatusMessage = "Checking the latest .NET version...";

        try
        {
            DotnetVersionInfo version = await dotnetVersionService.GetLatestAsync(cancellationToken);
            _latestMajorVersion = version.MajorVersion;
            LatestDotnetVersion = $".NET {version.MajorVersion}";
            LatestDotnetCheckedAt = $"Checked: {version.RetrievedAtUtc.ToLocalTime():g}";

            IReadOnlyList<ScanRoot> roots = await scanRootService.GetAllAsync(cancellationToken);
            IsScanning = false;
            await ScanRootsAsync(roots, cancellationToken);
        }
        finally
        {
            IsScanning = false;
            IsProgressIndeterminate = false;
        }
    }

    public async Task AddRootAsync(string path, CancellationToken cancellationToken = default)
    {
        bool added = await scanRootService.AddAsync(path, cancellationToken);

        if (!added)
        {
            StatusMessage = "This folder has already been added.";
            return;
        }

        IReadOnlyList<ScanRoot> roots = await scanRootService.GetAllAsync(cancellationToken);
        await ScanRootsAsync(roots, cancellationToken);
    }

    public async Task RescanAsync(CancellationToken cancellationToken = default)
    {
        if (IsScanning)
        {
            return;
        }

        IsProgressIndeterminate = true;
        StatusMessage = "Checking the latest .NET version...";

        try
        {
            DotnetVersionInfo version = await dotnetVersionService.GetLatestAsync(cancellationToken);
            _latestMajorVersion = version.MajorVersion;
            LatestDotnetVersion = $".NET {version.MajorVersion}";
            LatestDotnetCheckedAt = $"Checked: {version.RetrievedAtUtc.ToLocalTime():g}";

            IReadOnlyList<ScanRoot> roots = await scanRootService.GetAllAsync(cancellationToken);
            await ScanRootsAsync(roots, cancellationToken);
        }
        finally
        {
            IsProgressIndeterminate = false;
        }
    }

    private async Task ScanRootsAsync(
        IReadOnlyList<ScanRoot> roots,
        CancellationToken cancellationToken)
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        ScanProgress = 0;
        Solutions.Clear();
        FilteredSolutions.Clear();
        BadgeFilterGroups.Clear();
        RootSummaries.Clear();
        StatusMessage = "Searching for solution files...";

        try
        {
            int completedRoots = 0;

            foreach (ScanRoot root in roots)
            {
                cancellationToken.ThrowIfCancellationRequested();

                IsProgressIndeterminate = true;
                var progress = new Progress<ScanProgress>(update =>
                {
                    IsProgressIndeterminate = update.Total == 0;
                    StatusMessage = update.Message;
                    int rootWeight = roots.Count == 0 ? 0 : completedRoots * 100 / roots.Count;
                    int currentWeight = roots.Count == 0 || update.Total == 0
                        ? 0
                        : update.Completed * 100 / update.Total / roots.Count;
                    ScanProgress = Math.Min(80, (rootWeight + currentWeight) * 0.8);
                });

                IReadOnlyList<SolutionInfo> found = await solutionScanner.ScanRootAsync(
                    root.Path,
                    _latestMajorVersion,
                    progress,
                    Solutions.Count,
                    cancellationToken);

                IsProgressIndeterminate = false;

                foreach (SolutionInfo solution in found)
                {
                    Solutions.Add(solution);
                }

                RootSummaries.Add(new RootSummary(root.Path, found.Count));
                completedRoots++;
                ScanProgress = roots.Count == 0 ? 80 : completedRoots * 80d / roots.Count;
            }

            await CheckGitHubStatusesAsync(cancellationToken);
            ScanProgress = 100;
            RebuildBadgeFilters();
            StatusMessage = $"Scan completed. Found {Solutions.Count} solution(s) in {roots.Count} root folder(s).";
            OnPropertyChanged(nameof(TotalSolutionCount));
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Scan cancelled.";
            RebuildBadgeFilters();
        }
        finally
        {
            IsScanning = false;
        }
    }

    private async Task CheckGitHubStatusesAsync(CancellationToken cancellationToken)
    {
        if (Solutions.Count == 0)
        {
            return;
        }

        IsProgressIndeterminate = false;
        ScanProgress = 80;
        StatusMessage = "Checking GitHub branch status...";

        using var semaphore = new SemaphoreSlim(4, 4);
        int completed = 0;
        var progress = new Progress<(int Index, GitStatusInfo Status)>(update =>
        {
            SolutionInfo solution = Solutions[update.Index];
            SolutionInfo updatedSolution = solution with
            {
                GitStatus = update.Status,
                IsGitStatusLoading = false
            };
            Solutions[update.Index] = updatedSolution;

            int filteredIndex = -1;
            for (int index = 0; index < FilteredSolutions.Count; index++)
            {
                if (string.Equals(
                        FilteredSolutions[index].Path,
                        updatedSolution.Path,
                        StringComparison.OrdinalIgnoreCase))
                {
                    filteredIndex = index;
                    break;
                }
            }

            if (filteredIndex >= 0)
            {
                FilteredSolutions[filteredIndex] = updatedSolution;
            }

            completed++;
            ScanProgress = 80 + completed * 20d / Solutions.Count;
            StatusMessage = $"Checking GitHub branch status... {completed}/{Solutions.Count}";
        });

        try
        {
            Task[] checks = Solutions
                .Select((solution, index) => CheckSolutionGitStatusAsync(
                    solution,
                    index,
                    semaphore,
                    progress,
                    cancellationToken))
                .ToArray();

            await Task.WhenAll(checks);
        }
        finally
        {
            IsProgressIndeterminate = false;
        }
    }

    private async Task CheckSolutionGitStatusAsync(
        SolutionInfo solution,
        int index,
        SemaphoreSlim semaphore,
        IProgress<(int Index, GitStatusInfo Status)> progress,
        CancellationToken cancellationToken)
    {
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            GitStatusInfo status = await gitHubStatusService.GetStatusAsync(
                solution.Path,
                cancellationToken);
            progress.Report((index, status));
        }
        finally
        {
            semaphore.Release();
        }
    }

    private void RebuildBadgeFilters()
    {
        BadgeFilterGroups.Clear();

        BadgeFilterOption allOption = new("All / ClearFilter", "All", true);
        allOption.PropertyChanged += OnBadgeFilterChanged;
        BadgeFilterGroups.Add(new BadgeFilterGroup("All", [allOption]));

        foreach (IGrouping<string, string> category in Solutions
                     .SelectMany(solution => solution.FilterTags)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .Select(tag => new
                     {
                         Tag = tag,
                         Category = tag is "Not checked" or "Up to date" or "Updates available" or "Not in git" or
                             "Access required" or "Branch not found" or "Branch differs" or "Detached HEAD" or "Check failed"
                             ? "Git"
                             : tag.StartsWith(".NET ", StringComparison.OrdinalIgnoreCase)
                                 ? ".NET"
                                 : tag.StartsWith("ReadyToRun ", StringComparison.OrdinalIgnoreCase)
                                     ? "ReadyToRun"
                                     : "Solution format"
                     })
                     .GroupBy(item => item.Category, item => item.Tag)
                     .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            BadgeFilterOption[] options = category
                .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .Select(tag =>
                {
                    BadgeFilterOption option = new(tag, category.Key);
                    option.PropertyChanged += OnBadgeFilterChanged;
                    return option;
                })
                .ToArray();

            BadgeFilterGroups.Add(new BadgeFilterGroup(category.Key, options));
        }

        ApplyBadgeFilters();
    }

    private void OnBadgeFilterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(BadgeFilterOption.IsSelected) ||
            sender is not BadgeFilterOption changedOption)
        {
            return;
        }

        BadgeFilterOption allOption = BadgeFilterGroups
            .SelectMany(group => group.Options)
            .First(option => option.Category == "All");

        if (changedOption.Category == "All" && changedOption.IsSelected)
        {
            foreach (BadgeFilterOption option in BadgeFilterGroups
                         .SelectMany(group => group.Options)
                         .Where(option => option.Category != "All"))
            {
                option.IsSelected = false;
            }
        }
        else if (changedOption.Category != "All" && changedOption.IsSelected)
        {
            allOption.IsSelected = false;
        }
        else if (changedOption.Category != "All" &&
                 !BadgeFilterGroups.SelectMany(group => group.Options)
                     .Any(option => option.Category != "All" && option.IsSelected))
        {
            allOption.IsSelected = true;
        }

        ApplyBadgeFilters();
    }

    private void ApplyBadgeFilters()
    {
        string[] selectedTags = BadgeFilterGroups
            .SelectMany(group => group.Options)
            .Where(option => option.Category != "All" && option.IsSelected)
            .Select(option => option.Name)
            .ToArray();

        FilteredSolutions.Clear();

        IEnumerable<SolutionInfo> matchingSolutions = selectedTags.Length == 0
            ? Solutions
            : Solutions.Where(solution => selectedTags.Any(tag =>
                solution.FilterTags.Contains(tag, StringComparer.OrdinalIgnoreCase)));

        foreach (SolutionInfo solution in matchingSolutions)
        {
            FilteredSolutions.Add(solution);
        }

        OnPropertyChanged(nameof(FilteredSolutionCount));
    }
}
