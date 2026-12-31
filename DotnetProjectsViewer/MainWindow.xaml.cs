using System.Diagnostics;
using System.IO;
using System.Windows;
using DotnetProjectsViewer.Services;
using DotnetProjectsViewer.ViewModels;
using Microsoft.Win32;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;

namespace DotnetProjectsViewer;

public partial class MainWindow : FluentWindow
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

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.RescanAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Could not rescan folders",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void ConnectGitHub_Click(object sender, RoutedEventArgs e) => await ConnectGitHub_ClickAsync();

    private void GitHubMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.ContextMenu is { } contextMenu)
        {
            contextMenu.PlacementTarget = element;
            contextMenu.IsOpen = true;
        }
    }

    private async void SignInGitHub_Click(object sender, RoutedEventArgs e) => await ConnectGitHub_ClickAsync();

    private async Task ConnectGitHub_ClickAsync()
    {
        try
        {
            GitHubDeviceFlowSession session = await _viewModel.StartGitHubSignInAsync();
            Process.Start(new ProcessStartInfo { FileName = session.VerificationUri, UseShellExecute = true });
            try { Clipboard.SetText(session.UserCode); }
            catch (System.Runtime.InteropServices.ExternalException) { }
            MessageBox.Show(
                $"GitHub opened in your browser.\n\nEnter this one-time code:\n\n{session.UserCode}\\n\\nThe code has also been copied to the clipboard. After authorizing the app, return here.",
                "Sign in to GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
            bool connected = await _viewModel.CompleteGitHubSignInAsync(session);
            if (!connected)
            {
                MessageBox.Show("GitHub authorization was denied.", "Sign in to GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            await _viewModel.RescanAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Could not connect to GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void SignOutGitHub_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.SignOutFromGitHub();
        try { await _viewModel.RescanAsync(); }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Could not refresh GitHub status", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RevealInExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DotnetProjectsViewer.Models.SolutionInfo solution })
        {
            return;
        }

        if (!File.Exists(solution.Path))
        {
            MessageBox.Show("The solution file could not be found.", "File not found",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = "/select," + "\"" + solution.Path + "\"",
            UseShellExecute = true
        });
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