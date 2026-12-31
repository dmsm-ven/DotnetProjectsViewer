using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using DotnetProjectsViewer.Models;
using DotnetProjectsViewer.Services;

namespace DotnetProjectsViewer.ViewModels;

public partial class MainViewModel(
    ScanRootService scanRootService,
    SolutionScanner solutionScanner,
    DotnetVersionService dotnetVersionService) : ObservableObject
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

    private int _latestMajorVersion;

    public ObservableCollection<RootSummary> RootSummaries { get; } = [];
    public ObservableCollection<SolutionInfo> Solutions { get; } = [];

    public int TotalSolutionCount => Solutions.Count;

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

        IsScanning = true;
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
            IsScanning = false;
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
                    ScanProgress = Math.Min(100, rootWeight + currentWeight);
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
                ScanProgress = roots.Count == 0 ? 100 : completedRoots * 100d / roots.Count;
            }

            StatusMessage = $"Scan completed. Found {Solutions.Count} solution(s) in {roots.Count} root folder(s).";
            OnPropertyChanged(nameof(TotalSolutionCount));
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Scan cancelled.";
        }
        finally
        {
            IsScanning = false;
        }
    }
}
