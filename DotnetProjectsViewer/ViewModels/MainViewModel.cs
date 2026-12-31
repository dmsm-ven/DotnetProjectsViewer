using CommunityToolkit.Mvvm.ComponentModel;

namespace DotnetProjectsViewer.ViewModels;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private string _applicationTitle = "DotnetProjectsViewer";

    [ObservableProperty]
    private string _statusMessage = "Ready";
}
