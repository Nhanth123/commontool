using CommonTool.Database;
using CommonTool.DependencyInjection;
using CommonTool.Options;
using CommonTool.Services;
using CommonTool.ViewModels;
using CommonTool.Workspace;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CommonTool.Tests;

internal sealed class ConfigurationAndDiTests
{
    [Test]
    public void BuildConfiguration_LoadsCleanupOptionsFromAppSettingsJson()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "appsettings.json"),
                """
                {
                  "Cleanup": {
                    "DesktopPath": "C:\\CustomDesktop",
                    "DeployFolderPath": "C:\\CustomDeploy"
                  }
                }
                """);

            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, Path.Combine(tempDir, "test.db"));

            using var provider = services.BuildServiceProvider();
            var options = provider.GetRequiredService<IOptions<CleanupOptions>>().Value;

            Assert.Equal(@"C:\CustomDesktop", options.DesktopPath);
            Assert.Equal(@"C:\CustomDeploy", options.DeployFolderPath);
            Assert.Equal(@"C:\CustomDesktop", options.GetEffectiveDesktopPath());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void CleanupOptions_FallsBackToSystemDesktopWhenDesktopPathEmpty()
    {
        var options = new CleanupOptions { DesktopPath = "   " };
        var expected = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

        Assert.Equal(expected, options.GetEffectiveDesktopPath());
    }

    [Test]
    public void AddCommonToolServices_ResolvesConfigurationAndDbContextFactory()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-di-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, Path.Combine(tempDir, "test.db"));

            using var provider = services.BuildServiceProvider();
            Assert.NotNull(provider.GetRequiredService<IConfiguration>());
            Assert.NotNull(provider.GetRequiredService<IOptions<CleanupOptions>>());
            Assert.NotNull(provider.GetRequiredService<IDbContextFactory<DataContext>>());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void AddCommonToolServices_ResolvesFullWorkspaceGraphAndAllFourRegisteredScreens()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-full-di-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, Path.Combine(tempDir, "test.db"));

            using var provider = services.BuildServiceProvider();
            Assert.NotNull(provider.GetRequiredService<IDatabaseInitializer>());
            var registry = provider.GetRequiredService<IScreenRegistry>();
            Assert.Equal(4, registry.GetAll().Count);
            Assert.True(registry.TryGet(ScreenKeys.CleanDesktop, out _));
            Assert.True(registry.TryGet(ScreenKeys.RemoveDeploy, out _));
            Assert.True(registry.TryGet(ScreenKeys.UploadMessage, out _));
            Assert.True(registry.TryGet(ScreenKeys.CommandCatalog, out _));

            Assert.NotNull(provider.GetRequiredService<ICommandResolver>());
            Assert.NotNull(provider.GetRequiredService<ICommandCatalogService>());
            Assert.NotNull(provider.GetRequiredService<IWorkspaceTabManager>());
            Assert.NotNull(provider.GetRequiredService<IMqUploadService>());
            Assert.NotNull(provider.GetRequiredService<IFilePickerService>());
            Assert.NotNull(provider.GetRequiredService<MainWindowViewModel>());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
