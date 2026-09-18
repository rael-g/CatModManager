using CatModManager.Tests.Support;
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
            var store = new NullHardlinkStateStore();

            Assert.IsType<HardlinkDriver>(FileSystemFactory.CreateDriver(store));
            Assert.IsType<HardlinkDriver>(FileSystemFactory.CreateDriver(store, "/anywhere"));
        }
    }

    [Fact]
    public void CreateCrashRecoveryDriver_AlwaysCleansHardlinks()
    {
        var driver = FileSystemFactory.CreateCrashRecoveryDriver(new NullHardlinkStateStore());

        Assert.IsType<HardlinkDriver>(driver);
    }

    [Fact]
    public void DescribeFilesystem_NamesTheFilesystem_ForDiagnostics()
    {
        Assert.Equal("an unknown filesystem", FileSystemFactory.DescribeFilesystem(null));

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            Assert.NotEqual("an unknown filesystem", FileSystemFactory.DescribeFilesystem("/"));
    }

}
