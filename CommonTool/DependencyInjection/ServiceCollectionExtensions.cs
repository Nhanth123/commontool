using System;
using System.IO;
using CommonTool.Database;
using CommonTool.Options;
using CommonTool.Services;
using CommonTool.ViewModels;
using CommonTool.Views;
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
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<MainWindow>();

        return services;
    }
}
