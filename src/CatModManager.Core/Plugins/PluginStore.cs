using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using CatModManager.Core.Services;

namespace CatModManager.Core.Plugins;

/// <summary>
/// The installed plugins: their folders, what is recorded about them and the copies of their data.
/// Every change asked here takes effect when CMM next opens.
/// </summary>
public sealed class PluginStore
{
    private const long MostDataBytesToCopy = 200L * 1024 * 1024;
    private const string CopyIsWhole = "whole";
    private const string DataNotCopied = "data-too-large";
    private const string CopiedData = "data";
    private const string CopiedSettings = "settings.json";

    private const string Installed = "installed";
    private const string FirstRunClosed = "first-run-closed";
    private const string SdkSeen = "sdk-seen";

    private readonly PluginPaths _paths;
    private readonly ILogService _log;

    public HostVersions Host { get; }

    internal PluginRecords Records { get; }

    /// <summary>Called between the steps that change the disk, so that a test can stop there.</summary>
    internal Action<string> Step { get; set; } = _ => { };

    internal long MostDataToCopy { get; set; } = MostDataBytesToCopy;

    public PluginStore(ICatPathService paths, AppDatabase database, ILogService log, HostVersions? host = null)
    {
        _paths = new PluginPaths(paths.BaseDataPath);
        _log = log;
        Records = new PluginRecords(database);
        Host = host ?? HostVersions.OfThisApp();
    }

    public IReadOnlyList<PluginRecord> All() => Records.All();

    /// <summary>Whether the window that offers ours is still owed: nothing was ever installed, nor was it closed.</summary>
    public bool OwesFirstRun => Records.Marked(Installed) == null && Records.Marked(FirstRunClosed) == null;

    /// <summary>The window that offers ours was closed for good.</summary>
    public void CloseFirstRun() => Records.Mark(FirstRunClosed, "");

    /// <summary>Whether the SDK is another than the one last reported on.</summary>
    public bool SdkChanged => Records.Marked(SdkSeen) != Host.Sdk.ToString();

    public void SdkReported() => Records.Mark(SdkSeen, Host.Sdk.ToString());

    public bool HasSettings(string id) => File.Exists(_paths.Settings(id));

    public string FolderOf(string id, string version) => _paths.Folder(id, version);

    /// <summary>The folders among the installed ones that CMM did not install.</summary>
    public IReadOnlyList<string> NotInstalledByCmm()
    {
        if (!Directory.Exists(_paths.Installed)) return [];

        var recorded = Records.All().Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.GetDirectories(_paths.Installed).Select(d => Path.GetFileName(d)!)
            .Where(name => !name.StartsWith('.') && !recorded.Contains(name))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Installs a package, or updates the plugin it is a version of.</summary>
    /// <param name="package">The path of a <c>.nupkg</c> file.</param>
    /// <param name="sha512">The base64 SHA-512 its source publishes, or null when there is none.</param>
    /// <param name="owners">Who the source says owns it, or null for a file.</param>
    /// <param name="asked">The id and version that were asked for, when the package came from a source.</param>
    /// <exception cref="PluginInstallException">The package is refused, and nothing changed.</exception>
    public PluginRecord Install(
        string package, string? sha512 = null, IReadOnlyList<string>? owners = null,
        (string Id, string Version)? asked = null)
    {
        return FromStaging(staging =>
        {
            var (id, version) = PluginPackage.Extract(package, sha512, staging, Host);
            if (asked is { } wanted && (!id.Equals(wanted.Id, StringComparison.OrdinalIgnoreCase) || version != wanted.Version))
                throw new PluginInstallException(
                    $"The package is {id} {version}, and not the {wanted.Id} {wanted.Version} asked for.");
            Step("unpacked");
            return Place(staging, id, version, owners);
        });
    }

    /// <summary>What a package file holds, without installing it.</summary>
    /// <returns>The plugin, and the SHA-512 to install that same file with.</returns>
    /// <exception cref="PluginInstallException">The package would be refused.</exception>
    public (PluginAssemblyMetadata Plugin, string Sha512) Inspect(string package)
    {
        var found = Aside(staging =>
        {
            using var file = File.OpenRead(package);
            var sha512 = Convert.ToBase64String(SHA512.HashData(file));
            var (id, _) = PluginPackage.Extract(package, sha512, staging, Host);
            return (PluginFolder.Check(staging, id, Host), sha512);
        });
        return found;
    }

    /// <summary>What one of the folders CMM did not install holds.</summary>
    /// <exception cref="PluginInstallException">The folder holds no plugin that can load.</exception>
    public PluginAssemblyMetadata InspectFolder(string name) =>
        PluginFolder.Check(PluginIn(name), name, Host);

    /// <summary>Installs a plugin from one of the folders CMM did not install.</summary>
    /// <exception cref="PluginInstallException">The folder holds no plugin that can load.</exception>
    public PluginRecord InstallFolder(string name)
    {
        var source = PluginIn(name);
        return FromStaging(staging =>
        {
            Folders.Copy(source, staging);
            var metadata = PluginFolder.Check(staging, name, Host);
            var version = PluginPackage.Normalized(metadata.Version)
                ?? throw new PluginInstallException($"'{metadata.Version}' is not a version.");
            return Place(staging, name, version, owners: null);
        });
    }

    private string PluginIn(string name)
    {
        var folder = _paths.Folder(name);
        return PluginFolder.MainAssembly(folder, name) != null
            ? folder
            : Directory.GetDirectories(folder).OrderDescending().FirstOrDefault(
                    d => PluginFolder.MainAssembly(d, name) != null)
                ?? throw new PluginInstallException($"It holds no {name}.dll.");
    }

    /// <summary>Gives the work an empty folder to make a plugin in, and discards what is left of it.</summary>
    private PluginRecord FromStaging(Func<string, PluginRecord> work) => Aside(work);

    private T Aside<T>(Func<string, T> work)
    {
        var staging = "";
        try
        {
            staging = NewStaging();
            return work(staging);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PluginInstallException("It could not be installed: " + ex.Message, ex);
        }
        finally
        {
            if (staging.Length > 0) Discard(staging);
        }
    }

    private string NewStaging()
    {
        var staging = Path.Combine(_paths.Staging, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        return staging;
    }

    private void Discard(string staging)
    {
        try { Folders.Delete(staging); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError($"[Plugins] Could not delete '{staging}'", ex);
        }
    }

    private PluginRecord Place(string staging, string id, string version, IReadOnlyList<string>? owners)
    {
        var existing = Records.Find(id);
        id = existing?.Id ?? id;
        var target = _paths.Folder(id, version);

        // Files of a version already there may be in use, so they are never replaced.
        var there = existing != null && PluginFolder.MainAssembly(target, id) != null;
        if (there && !Folders.Same(staging, target))
            throw new PluginInstallException(existing!.Removal == PluginRemoval.None
                ? $"{id} {version} is already installed with other content: uninstall it first or give it another version."
                : $"{id} {version} is being uninstalled: open CMM again first, or give it another version.");

        if (!there)
        {
            Records.MarkInstalling(id, version);
            Step("marked as installing");
            if (Directory.Exists(target)) Directory.Move(target, NewStaging() + "-replaced");
            Directory.CreateDirectory(_paths.Folder(id));
            Directory.Move(staging, target);
            Step("in place");
        }

        var record = (existing ?? new PluginRecord(id, version)) with
        {
            Version = version,
            Owners = owners,
            Removal = PluginRemoval.None,
            Died = null,
            FailedVersion = null,
            FailedReason = null,
        };
        Records.SaveInstalled(record);
        Records.Mark(Installed, "");
        _log.Log($"[Plugins] {id} {version} installed. It takes effect when CMM next opens.");
        return record;
    }

    public void Uninstall(string id, bool deleteData) =>
        Change(id, r => r with { Removal = deleteData ? PluginRemoval.DeleteData : PluginRemoval.KeepData });

    public void TurnOff(string id) => Change(id, r => r with { Off = true });

    public void TurnOn(string id) => Change(id, r => r with { Off = false });

    /// <summary>Loads again, on the next start, a plugin CMM died while loading.</summary>
    public void TryAgain(string id)
    {
        Records.SaveLoaded(id, Records.Find(id) is { } record ? record with { Died = null } : null);
    }

    private void Change(string id, Func<PluginRecord, PluginRecord> change)
    {
        if (Records.Find(id) is { } record) Records.Save(change(record));
    }

    /// <summary>Whether an update of the plugin would go without a copy of its data folder.</summary>
    public bool DataTooLargeToCopy(string id) => Folders.Size(_paths.Data(id)) > MostDataToCopy;

    /// <summary>The ids there is a copy of data for.</summary>
    internal IReadOnlyCollection<string> Copies()
    {
        var folders = Directory.Exists(_paths.Copies) ? Directory.GetDirectories(_paths.Copies) : [];
        return folders.Select(folder => Path.GetFileName(folder)!).Union(Records.CopiedIds(), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Deletes what an installation cut short left behind.</summary>
    internal void Sweep()
    {
        foreach (var (id, version) in Records.Installing())
        {
            var record = Records.Find(id);
            if (record?.Version != version && record?.Proven != version) Folders.Delete(_paths.Folder(id, version));
            Records.ForgetInstalling(id);
        }
        Folders.Delete(_paths.Staging);
    }

    /// <summary>Copies the data of the plugin as it is before an update first runs.</summary>
    internal void CopyData(string id)
    {
        var copy = _paths.Copy(id);
        Folders.Delete(copy);
        Directory.CreateDirectory(copy);
        Step("copy started");

        if (File.Exists(_paths.Settings(id))) File.Copy(_paths.Settings(id), Path.Combine(copy, CopiedSettings));
        if (DataTooLargeToCopy(id)) File.WriteAllText(Path.Combine(copy, DataNotCopied), "");
        else if (Directory.Exists(_paths.Data(id))) Folders.Copy(_paths.Data(id), Path.Combine(copy, CopiedData));
        Step("files copied");

        Records.CopyProfileData(id);
        File.WriteAllText(Path.Combine(copy, CopyIsWhole), "");
        Step("copy whole");
    }

    /// <summary>
    /// Puts back the data copied before an update, and goes back to the version that loaded unless
    /// another was installed since.
    /// </summary>
    internal void PutBack(PluginRecord record)
    {
        var copy = _paths.Copy(record.Id);
        if (File.Exists(Path.Combine(copy, CopyIsWhole)))
        {
            var settings = Path.Combine(copy, CopiedSettings);
            if (File.Exists(settings))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_paths.Settings(record.Id))!);
                File.Copy(settings, _paths.Settings(record.Id), overwrite: true);
            }
            else File.Delete(_paths.Settings(record.Id));
            Step("settings put back");

            if (!File.Exists(Path.Combine(copy, DataNotCopied))) PutDataFolderBack(record.Id, Path.Combine(copy, CopiedData));
            Records.PutProfileDataBack(record.Id);
            Step("profile data put back");
        }
        else _log.LogError($"[Plugins] There is no copy of the data of {record.Id} to put back.");

        var back = record.Version == record.FailedVersion && record.Proven != null ? record.Proven : record.Version;
        Records.Save(record with { PutBack = false, Version = back });
        Step("record put back");
        DropCopy(record.Id);
    }

    private void PutDataFolderBack(string id, string copied)
    {
        var data = _paths.Data(id);
        Folders.Empty(data);
        Step("data emptied");
        if (Directory.Exists(copied)) Folders.Copy(copied, data);
        else if (Directory.Exists(data) && new DirectoryInfo(data).LinkTarget == null) Directory.Delete(data);
    }

    internal void DropCopy(string id)
    {
        Folders.Delete(_paths.Copy(id));
        Records.DropProfileDataCopy(id);
    }

    /// <summary>Takes away an uninstalled plugin, the record last, so that it can be cut short.</summary>
    internal void Remove(PluginRecord record)
    {
        Folders.Delete(_paths.Folder(record.Id));
        Step("files removed");
        DropCopy(record.Id);
        if (record.Removal == PluginRemoval.DeleteData)
        {
            Folders.Delete(_paths.Data(record.Id));
            Step("data removed");
            File.Delete(_paths.Settings(record.Id));
            Records.DropProfileData(record.Id);
            Step("settings removed");
        }
        Records.Delete(record.Id);
    }

    /// <summary>Deletes the versions of a plugin other than those to keep.</summary>
    internal void Prune(string id, IReadOnlyCollection<string> keep)
    {
        var folder = _paths.Folder(id);
        if (!Directory.Exists(folder)) return;

        foreach (var version in Directory.GetDirectories(folder))
            if (!keep.Contains(Path.GetFileName(version))) Folders.Delete(version);
    }
}
