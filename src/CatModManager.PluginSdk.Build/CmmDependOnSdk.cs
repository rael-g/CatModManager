using System.IO.Compression;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace CatModManager.PluginSdk.Build;

/// <summary>Makes the SDK, with the range of versions the plugin works with, the only dependency.</summary>
public sealed class CmmDependOnSdk : Microsoft.Build.Utilities.Task
{
    [Required] public ITaskItem[] Packages { get; set; } = [];
    [Required] public string SharedLibrariesFile { get; set; } = "";
    [Required] public string TargetFramework { get; set; } = "";

    public override bool Execute()
    {
        var sdk = SharedLibraries.Read(SharedLibrariesFile);
        foreach (var package in Packages.Select(p => p.GetMetadata("FullPath")))
        {
            if (package.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
                Rewrite(package, sdk.SdkId, $"[{sdk.SdkVersion}, {NextBreaking(sdk.SdkVersion)})");
        }
        return !Log.HasLoggedErrors;
    }

    private void Rewrite(string package, string sdkId, string range)
    {
        using var zip = ZipFile.Open(package, ZipArchiveMode.Update);
        var entry = zip.Entries.Single(e => e.FullName == e.Name && e.Name.EndsWith(".nuspec"));
        XDocument nuspec;
        using (var content = entry.Open()) nuspec = XDocument.Load(content);

        var ns = nuspec.Root!.Name.Namespace;
        var metadata = nuspec.Root.Element(ns + "metadata")!;
        metadata.Elements(ns + "dependencies").Remove();
        metadata.Add(new XElement(ns + "dependencies",
            new XElement(ns + "group", new XAttribute("targetFramework", TargetFramework),
                new XElement(ns + "dependency", new XAttribute("id", sdkId), new XAttribute("version", range)))));

        var name = entry.FullName;
        entry.Delete();
        using var written = zip.CreateEntry(name).Open();
        nuspec.Save(written);
    }

    /// <summary>The first version that may break a plugin made for <paramref name="version"/>.</summary>
    private static string NextBreaking(string version)
    {
        var numbers = System.Version.Parse(version.Split('-', '+')[0]);
        return numbers.Major == 0 ? $"0.{numbers.Minor + 1}.0" : $"{numbers.Major + 1}.0.0";
    }
}
