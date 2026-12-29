using CommonTool.Options;
using CommonTool.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace CommonTool.Tests;

internal sealed class CleanupServiceTests
{
    [Test]
    public async Task RemoveDesktopShortcutsAsync_DeletesOnlyUrlFilesAndReturnsCount()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-desktop-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var url1 = Path.Combine(tempDir, "site1.url");
            var url2 = Path.Combine(tempDir, "site2.url");
            var keepTxt = Path.Combine(tempDir, "notes.txt");
            File.WriteAllText(url1, "[InternetShortcut]");
            File.WriteAllText(url2, "[InternetShortcut]");
            File.WriteAllText(keepTxt, "keep me");

            var service = new CleanupService(MsOptions.Create(new CleanupOptions { DesktopPath = tempDir }));
            var result = await service.RemoveDesktopShortcutsAsync();

            Assert.True(result.Succeeded);
            Assert.Equal(2, result.RemovedCount);
            Assert.False(File.Exists(url1));
            Assert.False(File.Exists(url2));
            Assert.True(File.Exists(keepTxt));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task RemoveDesktopShortcutsAsync_ReturnsFailureWhenDirectoryDoesNotExist()
    {
        var missingDir = Path.Combine(Path.GetTempPath(), $"commontool-missing-{Guid.NewGuid():N}");
        var service = new CleanupService(MsOptions.Create(new CleanupOptions { DesktopPath = missingDir }));

        var result = await service.RemoveDesktopShortcutsAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(0, result.RemovedCount);
    }

    [Test]
    public async Task RemoveDeployFolderAsync_DeletesDirectoryRecursively()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-deploy-{Guid.NewGuid():N}");
        var nestedDir = Path.Combine(tempDir, "sub");
        Directory.CreateDirectory(nestedDir);
        File.WriteAllText(Path.Combine(nestedDir, "app.dll"), "data");

        try
        {
            var service = new CleanupService(MsOptions.Create(new CleanupOptions { DeployFolderPath = tempDir }));
            var result = await service.RemoveDeployFolderAsync();

            Assert.True(result.Succeeded);
            Assert.Equal(1, result.RemovedCount);
            Assert.False(Directory.Exists(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task RemoveDeployFolderAsync_ReturnsFailureWhenDirectoryDoesNotExist()
    {
        var missingDir = Path.Combine(Path.GetTempPath(), $"commontool-nodeploy-{Guid.NewGuid():N}");
        var service = new CleanupService(MsOptions.Create(new CleanupOptions { DeployFolderPath = missingDir }));

        var result = await service.RemoveDeployFolderAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(0, result.RemovedCount);
    }

    [Test]
    public async Task RemoveDeployFolderAsync_RejectsEmptyOrRootPath()
    {
        var emptyService = new CleanupService(MsOptions.Create(new CleanupOptions { DeployFolderPath = "  " }));
        var emptyResult = await emptyService.RemoveDeployFolderAsync();
        Assert.False(emptyResult.Succeeded);

        var rootPath = Path.GetPathRoot(Path.GetTempPath())!;
        var rootService = new CleanupService(MsOptions.Create(new CleanupOptions { DeployFolderPath = rootPath }));
        var rootResult = await rootService.RemoveDeployFolderAsync();
        Assert.False(rootResult.Succeeded);
    }
}
