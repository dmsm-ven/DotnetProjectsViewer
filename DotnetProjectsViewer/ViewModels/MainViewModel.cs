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
                IReadOnlyList<string> solutionPaths = await solutionScanner.FindSolutionPathsAsync(
                    root.Path, cancellationToken);
                IsProgressIndeterminate = false;

                foreach (string solutionPath in solutionPaths)
                {
                    Solutions.Add(new SolutionInfo(
                        Path.GetFileNameWithoutExtension(solutionPath),
                        solutionPath,
                        root.Path,
                        []));
                }

                RootSummaries.Add(new RootSummary(root.Path, solutionPaths.Count));
                completedRoots++;
                ScanProgress = roots.Count == 0 ? 100 : completedRoots * 100d / roots.Count;
                StatusMessage = $"Found {Solutions.Count} solution(s). Loading project details...";
            }

            RebuildBadgeFilters();
            OnPropertyChanged(nameof(TotalSolutionCount));
            OnPropertyChanged(nameof(FilteredSolutionCount));
            StatusMessage = $"Found {Solutions.Count} solution(s). Loading details and GitHub statuses...";

            // The solution list is now visible. Details and GitHub checks continue independently.
            _ = LoadSolutionDetailsAsync(Solutions.ToArray(), cancellationToken);
            _ = CheckGitHubStatusesAsync(CancellationToken.None);

            StatusMessage = $"Scan completed. Found {Solutions.Count} solution(s) in {roots.Count} root folder(s).";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Scan cancelled.";
            RebuildBadgeFilters();
        }
        finally
        {
            IsScanning = false;
            IsProgressIndeterminate = false;
        }
    }

    private async Task LoadSolutionDetailsAsync(
        IReadOnlyList<SolutionInfo> solutions,
        CancellationToken cancellationToken)
    {
        using var semaphore = new SemaphoreSlim(4, 4);
        IProgress<(string Path, SolutionInfo Details)> progress = new Progress<(string Path, SolutionInfo Details)>(update =>
        {
            ReplaceSolution(update.Path, update.Details with
            {
                GitStatus = FindSolution(update.Path)?.GitStatus ?? GitStatusInfo.NotChecked,
                IsGitStatusLoading = FindSolution(update.Path)?.IsGitStatusLoading ?? true,
                IsDetailsLoading = false
            });
        });

        Task[] tasks = solutions.Select(async solution =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                SolutionInfo details = await solutionScanner.ScanSolutionAsync(
                    solution.Path, solution.RootPath, _latestMajorVersion, cancellationToken);
                DateTimeOffset? lastCommitDate = await gitHubStatusService.GetLastCommitDateAsync(
                    solution.Path, cancellationToken);
                details = details with { LastGitCommitDate = lastCommitDate };
                progress.Report((solution.Path, details));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                SolutionInfo failedDetails = solution with
                {
                    IsDetailsLoading = false,
                    DetailsError = exception.Message
                };
                progress.Report((solution.Path, failedDetails));
            }
            finally
            {
                semaphore.Release();
            }
        }).ToArray();

        try
        {
            await Task.WhenAll(tasks);
            RebuildBadgeFilters();
        }
        catch (OperationCanceledException)
        {
            // A newer scan or application shutdown may cancel background detail loading.
        }
    }

    private async Task CheckGitHubStatusesAsync(CancellationToken cancellationToken)
    {
        SolutionInfo[] solutions = Solutions.ToArray();
        if (solutions.Length == 0)
        {
            return;
        }

        using var semaphore = new SemaphoreSlim(4, 4);
        IProgress<(string Path, GitStatusInfo Status)> progress = new Progress<(string Path, GitStatusInfo Status)>(update =>
        {
            SolutionInfo? current = FindSolution(update.Path);
            if (current is null)
            {
                return;
            }

            ReplaceSolution(update.Path, current with
            {
                GitStatus = update.Status,
                IsGitStatusLoading = false
            });
        });

        Task[] checks = solutions.Select(async solution =>
        {
            GitStatusInfo status;
            try
            {
                await semaphore.WaitAsync(cancellationToken);
                try
                {
                    status = await gitHubStatusService.GetStatusAsync(solution.Path, cancellationToken);
                }
                finally
                {
                    semaphore.Release();
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                status = GitStatusInfo.CheckFailed(exception.Message);
            }

            progress.Report((solution.Path, status));
        }).ToArray();

        try
        {
            await Task.WhenAll(checks);
            RebuildBadgeFilters();
        }
        catch (OperationCanceledException)
        {
            // GitHub checks are independent from local solution discovery.
        }
    }

    private SolutionInfo? FindSolution(string path) =>
        Solutions.FirstOrDefault(solution =>
            string.Equals(solution.Path, path, StringComparison.OrdinalIgnoreCase));

    private void ReplaceSolution(string path, SolutionInfo updatedSolution)
    {
        int index = -1;
        for (int i = 0; i < Solutions.Count; i++)
        {
            if (string.Equals(Solutions[i].Path, path, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return;
        }

        Solutions[index] = updatedSolution;

        for (int i = 0; i < FilteredSolutions.Count; i++)
        {
            if (string.Equals(FilteredSolutions[i].Path, path, StringComparison.OrdinalIgnoreCase))
            {
                FilteredSolutions[i] = updatedSolution;
                break;
            }
        }

        OnPropertyChanged(nameof(TotalSolutionCount));
        OnPropertyChanged(nameof(FilteredSolutionCount));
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
                                     : tag is "Icon available" or "Icon missing"
                                         ? "Application icon"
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
