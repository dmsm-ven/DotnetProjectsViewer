using System.IO;
using System.Windows;
using DotnetProjectsViewer.ViewModels;
using Microsoft.Win32;

namespace DotnetProjectsViewer;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select a folder containing .NET solutions",
            Multiselect = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        foreach (string folder in dialog.FolderNames)
        {
            await AddFolderSafelyAsync(folder);
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] paths)
        {
            return;
        }

        foreach (string path in paths.Where(Directory.Exists))
        {
            await AddFolderSafelyAsync(path);
        }
    }

    private async Task AddFolderSafelyAsync(string path)
    {
        try
        {
            await _viewModel.AddRootAsync(path);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Could not add folder",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}