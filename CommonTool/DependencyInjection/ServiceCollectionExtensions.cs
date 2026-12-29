using System;
using System.IO;
using CommonTool.Database;
using CommonTool.Options;
using CommonTool.Services;
using CommonTool.ViewModels;
using CommonTool.ViewModels.Screens;
using CommonTool.Views;
using CommonTool.Views.Screens;
using CommonTool.Workspace;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CommonTool.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IConfiguration BuildConfiguration(string? basePath = null)
    {
        var effectiveBasePath = string.IsNullOrWhiteSpace(basePath)
            ? AppContext.BaseDirectory
            : basePath;

        var builder = new ConfigurationBuilder();
        if (Directory.Exists(effectiveBasePath))
        {
            builder
                .SetBasePath(effectiveBasePath)
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false);
        }

        return builder.Build();
    }

    public static IServiceCollection AddCommonToolServices(
        this IServiceCollection services,
        IConfiguration configuration,
        string? databasePath = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(configuration);
        services.Configure<CleanupOptions>(configuration.GetSection(CleanupOptions.SectionName));
        services.Configure<IbmMqOptions>(configuration.GetSection(IbmMqOptions.SectionName));

        services.AddDbContextFactory<DataContext>(options =>
            options.UseSqlite(DatabaseFactory.CreateConnectionString(databasePath)));
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();

        services.AddSingleton<ICleanupService, CleanupService>();
        services.AddSingleton<IMqUploadService, MqUploadService>();
        services.AddSingleton<IFilePickerService, AvaloniaFilePickerService>();

        services.AddSingleton<IScreenRegistry>(_ => new ScreenRegistry(
        [
            new ScreenDescriptor(
                ScreenKeys.CleanDesktop,
                "Clean Desktop",
                "Remove .url shortcuts from the configured desktop folder.",
                typeof(CleanDesktopScreenViewModel),
                static () => new CleanDesktopScreenView()),
            new ScreenDescriptor(
                ScreenKeys.RemoveDeploy,
                "Remove Deploy",
                "Confirm and recursively delete the configured deploy folder.",
                typeof(RemoveDeployScreenViewModel),
                static () => new RemoveDeployScreenView()),
            new ScreenDescriptor(
                ScreenKeys.UploadMessage,
                "Upload Message",
                "Stream lines from a message file to an IBM MQ queue.",
                typeof(UploadMessageScreenViewModel),
                static () => new UploadMessageScreenView()),
            new ScreenDescriptor(
                ScreenKeys.CommandCatalog,
                "Command Catalog",
                "Manage database-defined commands mapped to registered screens.",
                typeof(CommandCatalogScreenViewModel),
                static () => new CommandCatalogScreenView())
        ]));

        services.AddSingleton<ICommandResolver, CommandResolver>();
        services.AddSingleton<ICommandCatalogService, CommandCatalogService>();
        services.AddSingleton<IWorkspaceTabManager, WorkspaceTabManager>();

        services.AddScoped<CleanDesktopScreenViewModel>();
        services.AddScoped<RemoveDeployScreenViewModel>();
        services.AddScoped<UploadMessageScreenViewModel>();
        services.AddScoped<CommandCatalogScreenViewModel>();

        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<MainWindow>();

        return services;
    }
}
