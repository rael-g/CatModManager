using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace CatModManager.PluginSdk.Build;

/// <summary>
/// Checks that a project is a plugin that can be published, and tells which of the files it is built
/// with are its own: all but those of the SDK and of what the SDK depends on.
/// </summary>
public sealed class CmmPluginFiles : Microsoft.Build.Utilities.Task
{
    [Required] public string Assembly { get; set; } = "";
    [Required] public string SharedLibrariesFile { get; set; } = "";
    public string PackageId { get; set; } = "";
    public string AssemblyName { get; set; } = "";
    public string Version { get; set; } = "";
    public string Authors { get; set; } = "";
    public string Description { get; set; } = "";
    public ITaskItem[] Files { get; set; } = [];
    public ITaskItem[] References { get; set; } = [];
    [Output] public ITaskItem[] Own { get; set; } = [];

    public override bool Execute()
    {
        var shared = SharedLibraries.Read(SharedLibrariesFile);

        if (!string.Equals(PackageId, AssemblyName, StringComparison.OrdinalIgnoreCase))
            Error("CMM001", $"The package id '{PackageId}' is not the assembly name '{AssemblyName}'. "
                + "They are the id of the plugin: set both to the same name.");
        if (Version.Split('-')[0] is "" or "0.0.0")
            Error("CMM002", "The plugin has no version. Set <Version>.");
        if (string.IsNullOrWhiteSpace(Authors) || Authors == AssemblyName)
            Error("CMM003", "The plugin has no author. Set <Authors>.");
        if (string.IsNullOrWhiteSpace(Description) || Description == "Package Description")
            Error("CMM004", "The plugin has no description. Set <Description>.");

        CheckSharedVersions(shared);
        CheckOnePlugin();

        Own = Files.Where(f => !shared.Versions.ContainsKey(f.GetMetadata("NuGetPackageId"))
                               && !PluginTypes.SdkAssemblies.Contains(f.GetMetadata("Filename"))
                               && f.GetMetadata("Extension") is not (".pdb" or ".xml"))
            .ToArray();
        return !Log.HasLoggedErrors;
    }

    private void CheckSharedVersions(SharedLibraries shared)
    {
        var used = Files.Concat(References)
            .Select(i => (Id: i.GetMetadata("NuGetPackageId"), Version: i.GetMetadata("NuGetPackageVersion")))
            .Distinct();
        foreach (var (id, version) in used)
        {
            if (shared.Versions.TryGetValue(id, out var most) && Numbers(version) > Numbers(most))
                Error("CMM005", $"The plugin uses {id} {version}, later than the {most} of the SDK. "
                    + $"CMM provides this library: use {most} or earlier.");
        }
    }

    private static System.Version Numbers(string version) => System.Version.Parse(version.Split('-', '+')[0]);

    private void CheckOnePlugin()
    {
        var libraries = Files.Where(f => f.GetMetadata("Extension") == ".dll")
            .GroupBy(f => f.GetMetadata("Filename"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().GetMetadata("FullPath"), StringComparer.OrdinalIgnoreCase);

        using var types = new PluginTypes(libraries);
        var plugins = types.In(Assembly);
        if (plugins.Count == 0)
            Error("CMM006", "No public class implements ICmmPlugin. A plugin has exactly one.");
        else if (plugins.Count > 1)
            Error("CMM007", $"More than one class implements ICmmPlugin: {string.Join(", ", plugins)}. "
                + "A plugin has exactly one.");
    }

    private void Error(string code, string message) => Log.LogError(null, code, null, null, 0, 0, 0, 0, message);
}
