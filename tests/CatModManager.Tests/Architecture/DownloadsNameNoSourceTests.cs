using System;
using System.IO;
using System.Linq;
using Xunit;

namespace CatModManager.Tests.Architecture;

/// <summary>A source is a plugin: nothing on the way of a download may know one by name.</summary>
public class DownloadsNameNoSourceTests
{
    [Fact]
    public void NoDownloadFileNamesASourceOrItsScheme()
    {
        var src = Path.Combine(Root(), "src");
        var files = Directory.GetFiles(Path.Combine(src, "CatModManager.Core", "Services", "Downloads"), "*.cs")
            .Concat(Directory.GetFiles(Path.Combine(src, "CatModManager.PluginSdk"), "*Download*.cs"))
            .Concat(Directory.GetFiles(Path.Combine(src, "CatModManager.Ui", "Plugins"), "*Download*.cs"))
            .Append(Path.Combine(src, "CatModManager.PluginSdk", "InstallRequest.cs"))
            .Concat(new[]
            {
                "CatModManager.PluginSdk/IModManagerState.cs",
                "CatModManager.Ui/App.axaml.cs",
                "CatModManager.Ui/Program.cs",
                "CatModManager.Ui/Plugins/AppSessionState.cs",
                "CatModManager.Ui/Plugins/ModManagerStateAdapter.cs",
                "CatModManager.Ui/ViewModels/ModInstallationCoordinator.cs",
            }.Select(f => Path.Combine(src, f)))
            .ToList();

        var offenders = files.Where(f =>
        {
            var text = File.ReadAllText(f).Replace("NexusDomain", "");
            return text.Contains("nexus", StringComparison.OrdinalIgnoreCase) ||
                   text.Contains("nxm", StringComparison.OrdinalIgnoreCase);
        }).Select(Path.GetFileName).ToList();

        Assert.NotEmpty(files);
        Assert.Empty(offenders);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CatModManager.slnx")))
            dir = dir.Parent;

        return dir?.FullName ?? throw new InvalidOperationException("Could not find the repository");
    }
}
