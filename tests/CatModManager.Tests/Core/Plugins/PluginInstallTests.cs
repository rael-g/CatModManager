using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using CatModManager.Core.Plugins;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Microsoft.Data.Sqlite;

namespace CatModManager.Tests.Core.Plugins;

[Integration]
public sealed class PluginInstallTests : IDisposable
{
    private readonly TempPathService _paths = new();
    private readonly PluginStore _store;

    public PluginInstallTests() => _store = new PluginStore(_paths, new AppDatabase(_paths), new MockLogService());

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _paths.Dispose();
    }

    private string Packed(TestPackage package) => package.Write(Path.Combine(_paths.BaseDataPath, "made"));

    private string InData(params string[] parts) => Path.Combine([_paths.BaseDataPath, .. parts]);

    private void Refused(string package, string why, string? sha512 = null)
    {
        var error = Assert.Throws<PluginInstallException>(() => _store.Install(package, sha512));

        Assert.Contains(why, error.Message);
        Assert.Empty(_store.All());
        Assert.Empty(Directory.Exists(InData("installed-plugins"))
            ? Directory.EnumerateFiles(InData("installed-plugins"), "*", SearchOption.AllDirectories)
            : []);
    }

    [Fact]
    public void APackageIsUnpackedUnderItsIdAndVersionAndRecorded()
    {
        var package = Packed(new TestPackage("Some.Plugin") { Extra = [("plugin/runtimes/x/native.so", "n"), ("readme.md", "r")] });
        var hash = Convert.ToBase64String(SHA512.HashData(File.ReadAllBytes(package)));

        _store.Install(package, hash, ["someone"]);

        Assert.True(File.Exists(InData("installed-plugins", "Some.Plugin", "1.0.0", "Some.Plugin.dll")));
        Assert.True(File.Exists(InData("installed-plugins", "Some.Plugin", "1.0.0", "runtimes", "x", "native.so")));
        Assert.False(File.Exists(InData("installed-plugins", "Some.Plugin", "1.0.0", "readme.md")));
        var record = Assert.Single(_store.All());
        Assert.Equal(("Some.Plugin", "1.0.0", (string?)null), (record.Id, record.Version, record.Proven));
        Assert.Equal(["someone"], record.Owners!);
        Assert.Empty(Directory.GetDirectories(InData("installed-plugins", ".staging")));
    }

    [Fact]
    public void APackageWithAnotherHashThanPublishedIsRefused() =>
        Refused(Packed(new TestPackage("Some.Plugin")), "SHA-512", Convert.ToBase64String(new byte[64]));

    [Fact]
    public void APackageOfAnotherTypeIsRefused() =>
        Refused(Packed(new TestPackage("Some.Plugin") { PackageType = "Dependency" }), "package type");

    [Theory]
    [InlineData("CatModManager.PluginSdk", "Newtonsoft.Json")]
    [InlineData("Newtonsoft.Json", null)]
    [InlineData(null, null)]
    public void OnlyTheSdkMayBeDependedOn(string? first, string? second) =>
        Refused(Packed(new TestPackage("Some.Plugin")
        {
            Dependencies = new[] { first, second }.OfType<string>().ToArray(),
        }), "nothing else");

    [Theory]
    [InlineData("plugin/../../../escaped.txt")]
    [InlineData("../escaped.txt")]
    [InlineData("/etc/escaped.txt")]
    [InlineData("plugin/..\\..\\escaped.txt")]
    [InlineData("plugin/%2e%2e/escaped.txt")]
    [InlineData("plugin/c:/escaped.txt")]
    public void APathThatIsNotPlainlyInsideIsRefused(string path)
    {
        Refused(Packed(new TestPackage("Some.Plugin") { Extra = [(path, "x")] }), "not allowed");

        Assert.False(File.Exists(InData("escaped.txt")));
    }

    [Fact]
    public void APackageThatDeclaresAFalseSizeIsRefused()
    {
        var package = Packed(new TestPackage("Some.Plugin") { Extra = [("plugin/big.txt", new string('a', 100_000))] });
        DeclareSize(package, "plugin/big.txt", 10);

        Refused(package, "false size or checksum");
    }

    private static void DeclareSize(string zip, string entry, uint size)
    {
        var bytes = File.ReadAllBytes(zip);
        var name = System.Text.Encoding.UTF8.GetBytes(entry);
        for (var i = 0; i <= bytes.Length - name.Length; i++)
        {
            if (!bytes.AsSpan(i, name.Length).SequenceEqual(name)) continue;

            if (i >= 46 && bytes.AsSpan(i - 46, 4).SequenceEqual("PK\x01\x02"u8))
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i - 46 + 24), size);
            if (i >= 30 && bytes.AsSpan(i - 30, 4).SequenceEqual("PK\x03\x04"u8))
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i - 30 + 22), size);
        }
        File.WriteAllBytes(zip, bytes);
    }

    [Fact]
    public void APackageThatUnpacksToTooMuchIsRefused()
    {
        var package = Packed(new TestPackage("Some.Plugin") { Extra = [("plugin/big.txt", new string('a', 100_000))] });

        var error = Assert.Throws<PluginInstallException>(() => PluginPackage.Extract(
            package, null, InData("unpacked"), _store.Host, mostBytes: 50_000));

        Assert.Contains("too much", error.Message);
    }

    [Fact]
    public void TheIdOfThePackageIsTheNameOfTheDll() =>
        Refused(Packed(new TestPackage("Some.Plugin") { NuspecId = "Other.Plugin" }), "holds no Other.Plugin.dll");

    [Fact]
    public void TheVersionIsTheSameInThePackageAndInTheDll() =>
        Refused(Packed(new TestPackage("Some.Plugin") { NuspecVersion = "2.0.0" }), "2.0.0");

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void APluginHasOneClassThatIsOne(int plugins) =>
        Refused(Packed(new TestPackage("Some.Plugin") { Plugins = plugins }), $"has {plugins}");

    [Theory]
    [InlineData("0.9.0", "Made for SDK 0.9, this CMM has 0.1")]
    [InlineData("0.1.7", "Made for SDK 0.1.7, this CMM has 0.1.0")]
    public void APluginMadeForAnotherSdkIsRefused(string sdk, string why) =>
        Refused(Packed(new TestPackage("Some.Plugin") { Sdk = Version.Parse(sdk + ".0") }), why);

    [Fact]
    public void APluginMadeForAnotherMajorOfASharedLibraryIsRefused() =>
        Refused(Packed(new TestPackage("Some.Plugin") { Uses = ("CommunityToolkit.Mvvm", new Version(7, 1, 0, 0)) }),
            "Made for CommunityToolkit.Mvvm 7.1");

    [Fact]
    public void ARefusedUpdateLeavesWhatWasInstalled()
    {
        _store.Install(Packed(new TestPackage("Some.Plugin")));

        Assert.Throws<PluginInstallException>(
            () => _store.Install(Packed(new TestPackage("Some.Plugin", "2.0.0") { Plugins = 0 })));

        Assert.Equal("1.0.0", Assert.Single(_store.All()).Version);
        Assert.Equal(["1.0.0"], Directory.GetDirectories(InData("installed-plugins", "Some.Plugin")).Select(Path.GetFileName));
    }

    [Fact]
    public void SomethingThatIsNoZipIsRefused()
    {
        var file = InData("broken.nupkg");
        File.WriteAllText(file, "not a zip");

        Refused(file, "could not be read");
    }

    [Fact]
    public void AFolderCmmDidNotInstallIsListedAndCanBeInstalled()
    {
        var folder = InData("installed-plugins", "Some.Plugin");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "Some.Plugin.dll"), new TestPackage("Some.Plugin").Dll());
        Assert.Equal(["Some.Plugin"], _store.NotInstalledByCmm());

        _store.InstallFolder("Some.Plugin");

        Assert.Empty(_store.NotInstalledByCmm());
        Assert.Null(Assert.Single(_store.All()).Owners);
        Assert.True(File.Exists(Path.Combine(folder, "1.0.0", "Some.Plugin.dll")));
    }
}
