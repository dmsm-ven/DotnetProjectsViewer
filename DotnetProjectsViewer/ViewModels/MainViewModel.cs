using CommunityToolkit.Mvvm.ComponentModel;
using DotnetProjectsViewer.Models;
using DotnetProjectsViewer.Services;
using System.Collections.ObjectModel;
using System.IO;

namespace DotnetProjectsViewer.ViewModels;

public partial class MainViewModel(ScanRootService scanRootService) : ObservableObject
{
    [ObservableProperty]
    private string _applicationTitle = "DotnetProjectsViewer";

    [ObservableProperty]
    private string _statusMessage = "Ready";

    public ObservableCollection<ScanRoot> ScanRoots { get; } = [];

    public async Task LoadRootsAsync(CancellationToken cancellationToken = default)
    {
        ScanRoots.Clear();

        foreach (ScanRoot root in await scanRootService.GetAllAsync(cancellationToken))
        {
            ScanRoots.Add(root);
        }

        StatusMessage = ScanRoots.Count == 0
            ? "Add a folder to start monitoring your .NET solutions."
            : $"Loaded {ScanRoots.Count} folder(s).";
    }

    public async Task AddRootAsync(string path, CancellationToken cancellationToken = default)
    {
        bool added = await scanRootService.AddAsync(path, cancellationToken);

        if (added)
        {
            await LoadRootsAsync(cancellationToken);
            StatusMessage = $"Added folder: {Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))}";
        }
        else
        {
            StatusMessage = "This folder has already been added.";
        }
    }
}