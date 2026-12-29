using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CommonTool.Database;
using CommonTool.DependencyInjection;
using CommonTool.ViewModels;
using CommonTool.Views;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace CommonTool;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var configuration = ServiceCollectionExtensions.BuildConfiguration();
            var services = new ServiceCollection();
            services.AddCommonToolServices(configuration);
            _serviceProvider = services.BuildServiceProvider();

            try
            {
                var initializer = _serviceProvider.GetRequiredService<IDatabaseInitializer>();
                System.Threading.Tasks.Task.Run(() => initializer.InitializeAsync()).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Log.Fatal(ex, "Failed to initialize SQLite database schema.");
                _serviceProvider.Dispose();
                _serviceProvider = null;
                throw;
            }

            var mainWindowViewModel = _serviceProvider.GetRequiredService<MainWindowViewModel>();
            try
            {
                System.Threading.Tasks.Task.Run(() => mainWindowViewModel.InitializeAsync()).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to preload command history during startup.");
            }

            var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            mainWindow.DataContext = mainWindowViewModel;
            desktop.MainWindow = mainWindow;

            desktop.Exit += (_, _) => _serviceProvider?.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
