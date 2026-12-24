using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CmmPlugin.FomodInstaller.Models;
using CmmPlugin.FomodInstaller.Wizard;
using Xunit;

namespace CatModManager.Tests.Plugins.FomodInstaller;

[Integration]
public sealed class FomodRepeatedSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-fomod-twice-" + Path.GetRandomFileName());

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private static FomodInstallFile Put(string source, string destination) =>
        new() { Source = source, Destination = destination };

    [Fact]
    public async Task EveryPlaceTheConfigPutsAFileGetsItAndTheLastWriteWins()
    {
        var package = Path.Combine(_root, "package");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "a"), "a");
        File.WriteAllText(Path.Combine(package, "b"), "b");
        var config = new FomodModuleConfig
        {
            RequiredInstallFiles = { Put("a", "required"), Put("a", "shared") },
            InstallSteps =
            {
                new FomodInstallStep
                {
                    Name = "Step",
                    Groups =
                    {
                        new FomodGroup
                        {
                            Name = "Group",
                            Type = GroupType.SelectAll,
                            Plugins = { new FomodPlugin { Name = "Option", Files = { Put("a", "option"), Put("b", "shared") } } },
                        },
                    },
                },
            },
            ConditionalInstalls = { new FomodConditionalInstall { Files = { Put("a", "conditional"), Put("a", "shared") } } },
        };
        var management = new ModManagementService(new PhysicalFileService(), new MockLogService(), new LibArchiveExtractor());

        var mod = await management.InstallModFromMappingAsync(package, "Mod", Path.Combine(_root, "mods"),
            new FomodWizardViewModel(config).BuildFileMapping());

        Assert.Equal(
            ["conditional = a", "option = a", "required = a", "shared = a"],
            Directory.EnumerateFiles(mod)
                .Select(f => $"{Path.GetFileName(f)} = {File.ReadAllText(f)}")
                .Order(StringComparer.Ordinal));
    }
}
