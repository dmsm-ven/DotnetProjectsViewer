using System.Threading;
using System.Windows;
using DotnetProjectsViewer.Data;
using DotnetProjectsViewer.Services;
using DotnetProjectsViewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DotnetProjectsViewer;

public partial class App : Application
{
    private const string MutexName = "Local\\DotnetProjectsViewer.SingleInstance";

    private IHost? _host;
    private Mutex? _instanceMutex;
    private bool _ownsMutex;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(
            initiallyOwned: true,
            name: MutexName,
            createdNew: out _ownsMutex);

        if (!_ownsMutex)
        {
            MessageBox.Show(
                "DotnetProjectsViewer is already running.",
                "DotnetProjectsViewer",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            Shutdown();
            return;
        }

        try
        {
            _host = Host.CreateDefaultBuilder()
                .ConfigureServices((_, services) =>
                {
                    services.AddSingleton<AppPaths>();
                    services.AddSingleton<DatabaseInitializer>();
                    services.AddSingleton<ScanRootService>();
                    services.AddSingleton<SolutionScanner>();
                    services.AddHttpClient();
                    services.AddSingleton<GitHubAuthenticationService>();
                    services.AddSingleton<GitHubStatusService>();
                    services.AddHttpClient<DotnetVersionService>();
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            await _host.StartAsync();

            AppPaths paths = _host.Services.GetRequiredService<AppPaths>();
            paths.EnsureDirectories();

            await _host.Services
                .GetRequiredService<DatabaseInitializer>()
                .InitializeAsync();

            MainWindow mainWindow = _host.Services.GetRequiredService<MainWindow>();
            mainWindow.Show();

            MainViewModel mainViewModel = _host.Services.GetRequiredService<MainViewModel>();
            await mainViewModel.InitializeAsync();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"The application could not be started.\\n\\n{exception.Message}",
                "Startup error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            _host.StopAsync().GetAwaiter().GetResult();
            _host.Dispose();
        }

        if (_instanceMutex is not null)
        {
            if (_ownsMutex)
            {
                _instanceMutex.ReleaseMutex();
            }

            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}
