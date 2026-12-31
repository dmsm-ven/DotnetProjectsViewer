using System.Windows;
using DotnetProjectsViewer.ViewModels;

namespace DotnetProjectsViewer;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
