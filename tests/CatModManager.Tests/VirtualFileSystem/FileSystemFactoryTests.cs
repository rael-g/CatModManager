using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xunit;
using CatModManager.VirtualFileSystem;
using CatModManager.Core.Services;

namespace CatModManager.Tests.VirtualFileSystem;

public class FileSystemFactoryTests
{
    [Fact]
    public void CreateDriver_ReturnsHardlinks_OnEverySupportedPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            // Every platform gets the same driver, so the target path does not influence the choice.
            var store = new NullHardlinkStateStore();

            Assert.IsType<HardlinkDriver>(FileSystemFactory.CreateDriver(store));
            Assert.IsType<HardlinkDriver>(FileSystemFactory.CreateDriver(store, "/anywhere"));
        }
    }

    [Fact]
    public void CreateCrashRecoveryDriver_AlwaysCleansHardlinks()
    {
        // Crash recovery reverts deployed hard links from their persisted state, so it must not be
        // chosen by platform: a driver whose Unmount() returns immediately when nothing was mounted
        // leaves mod files and backups in the game folder forever.
        var driver = FileSystemFactory.CreateCrashRecoveryDriver(new NullHardlinkStateStore());

        Assert.IsType<HardlinkDriver>(driver);
    }

    [Fact]
    public void DescribeFilesystem_NamesTheFilesystem_ForDiagnostics()
    {
        // Survives the FUSE driver because a cross-device hard link failure is otherwise reported
        // as a bare "Invalid cross-device link", with no hint of which filesystems were involved.
        Assert.Equal("an unknown filesystem", FileSystemFactory.DescribeFilesystem(null));

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            Assert.NotEqual("an unknown filesystem", FileSystemFactory.DescribeFilesystem("/"));
    }

    private sealed class NullHardlinkStateStore : IHardlinkStateStore
    {
        public void Save(string mountPoint, IReadOnlyList<HardlinkStateEntry> entries) { }
        public IReadOnlyList<HardlinkStateEntry> Load(string? mountPoint) => Array.Empty<HardlinkStateEntry>();
        public void Clear(string? mountPoint) { }
        public void BeginMount(string mountPoint, DateTime startedAtUtc) { }
        public DateTime? MountStart(string mountPoint) => null;
    }
}
