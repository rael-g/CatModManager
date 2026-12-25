using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using AssemblyHashAlgorithm = System.Reflection.AssemblyHashAlgorithm;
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

    [Fact]
    public void DeclaredSizesThatOverflowTheirSumAreRefused()
    {
        var file = InData("huge.nupkg");
        WriteDeclaring(file, long.MaxValue, ("plugin/a", "plugin/b"));

        Refused(file, "too much");
    }

    [Fact]
    public void AnEntryCompressedInAWayThatCannotBeReadIsRefused()
    {
        var package = Packed(new TestPackage("Some.Plugin") { Extra = [("plugin/odd.txt", new string('a', 1000))] });
        Patch(package, "plugin/odd.txt", inDirectory: 10, inHeader: 8, header => BinaryPrimitives.WriteUInt16LittleEndian(header, 99));

        Refused(package, "could not be read");
    }

    [Fact]
    public void AVersionTooLongForAFolderIsRefused() =>
        Refused(Packed(new TestPackage("Some.Plugin", "1.0.0-" + new string('a', 300))), "not a version");

    [Fact]
    public void TypesThatInheritFromEachOtherAreRefused() =>
        Refused(Packed(new TestPackage("Some.Plugin") { Binary = InheritingInACircle("Some.Plugin") }), "has 0");

    private static byte[] InheritingInACircle(string name)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString(name + ".dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        metadata.AddAssembly(metadata.GetOrAddString(name), new Version(1, 0, 0), default, default, 0, AssemblyHashAlgorithm.None);
        void Add(string type, TypeAttributes attributes, EntityHandle from) => metadata.AddTypeDefinition(attributes, default,
            metadata.GetOrAddString(type), from, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        Add("<Module>", default, default);
        Add("First", TypeAttributes.Public, MetadataTokens.TypeDefinitionHandle(3));
        Add("Second", TypeAttributes.Public, MetadataTokens.TypeDefinitionHandle(2));

        var image = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), new BlobBuilder())
            .Serialize(image);
        return image.ToArray();
    }

    /// <summary>A zip of two empty entries, each declaring the size given in a zip64 field.</summary>
    private static void WriteDeclaring(string path, long size, (string, string) names)
    {
        using var file = new BinaryWriter(File.Create(path));
        var entries = new[] { names.Item1, names.Item2 }.Select(n => System.Text.Encoding.UTF8.GetBytes(n)).ToList();
        var offsets = new List<uint>();
        foreach (var name in entries)
        {
            offsets.Add((uint)file.BaseStream.Position);
            file.Write("PK\x03\x04"u8);
            file.Write((ushort)45);
            file.Write(new byte[20]);
            file.Write((ushort)name.Length);
            file.Write((ushort)0);
            file.Write(name);
        }

        var directory = (uint)file.BaseStream.Position;
        for (var i = 0; i < entries.Count; i++)
        {
            file.Write("PK\x01\x02"u8);
            file.Write((ushort)45);
            file.Write((ushort)45);
            file.Write(new byte[16]);
            file.Write(uint.MaxValue);
            file.Write((ushort)entries[i].Length);
            file.Write((ushort)12);
            file.Write(new byte[10]);
            file.Write(offsets[i]);
            file.Write(entries[i]);
            file.Write((ushort)1);
            file.Write((ushort)8);
            file.Write(size);
        }

        var length = (uint)file.BaseStream.Position - directory;
        file.Write("PK\x05\x06"u8);
        file.Write(0);
        file.Write((ushort)entries.Count);
        file.Write((ushort)entries.Count);
        file.Write(length);
        file.Write(directory);
        file.Write((ushort)0);
    }

    private static void DeclareSize(string zip, string entry, uint size) => Patch(
        zip, entry, inDirectory: 24, inHeader: 22, field => BinaryPrimitives.WriteUInt32LittleEndian(field, size));

    private delegate void Change(Span<byte> field);

    private static void Patch(string zip, string entry, int inDirectory, int inHeader, Change change)
    {
        var bytes = File.ReadAllBytes(zip);
        var name = System.Text.Encoding.UTF8.GetBytes(entry);
        for (var i = 0; i <= bytes.Length - name.Length; i++)
        {
            if (!bytes.AsSpan(i, name.Length).SequenceEqual(name)) continue;

            if (i >= 46 && bytes.AsSpan(i - 46, 4).SequenceEqual("PK\x01\x02"u8))
                change(bytes.AsSpan(i - 46 + inDirectory));
            if (i >= 30 && bytes.AsSpan(i - 30, 4).SequenceEqual("PK\x03\x04"u8))
                change(bytes.AsSpan(i - 30 + inHeader));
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
    public void AVersionInstalledIsNotReplacedByOtherContent()
    {
        _store.Install(Packed(new TestPackage("Some.Plugin") { Extra = [("plugin/x.txt", "one")] }));

        var error = Assert.Throws<PluginInstallException>(() =>
            _store.Install(Packed(new TestPackage("Some.Plugin") { Extra = [("plugin/x.txt", "two")] })));

        Assert.Contains("uninstall it first or give it another version", error.Message);
        Assert.Equal("one", File.ReadAllText(InData("installed-plugins", "Some.Plugin", "1.0.0", "x.txt")));
    }

    [Fact]
    public void TheSameContentIsInstalledAgainAndClearsAFailure()
    {
        var package = Packed(new TestPackage("Some.Plugin"));
        var installed = _store.Install(package);
        _store.Records.Save(installed with { Died = "1.0.0", FailedVersion = "1.0.0", FailedReason = "broken" });

        var again = _store.Install(package);

        Assert.Equal(((string?)null, (string?)null, (string?)null), (again.Died, again.FailedVersion, again.FailedReason));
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
