using CommunityToolkit.Mvvm.ComponentModel;

namespace DotnetProjectsViewer.Models;

public sealed partial class BadgeFilterOption(string name, string category, bool isSelected = false) : ObservableObject
{
    public string Name { get; } = name;

    public string Category { get; } = category;

    [ObservableProperty]
    private bool _isSelected = isSelected;
}

public sealed record BadgeFilterGroup(string Name, IReadOnlyList<BadgeFilterOption> Options);
