using System;
using System.IO;

namespace CatModManager.Core.Services.Downloads;

/// <summary>Who the downloads of a data folder belong to. One holder at a time.</summary>
public interface IDownloadLock
{
    /// <summary>True when this one holds it, now or already.</summary>
    bool TryTake();

    void Release();
}

/// <summary>
/// A file in the data folder, so that it holds between processes that do not share anything else,
/// such as one on the host and one in a container.
/// </summary>
public sealed class FolderDownloadLock(string dataFolder) : IDownloadLock
{
    private readonly string _path = Path.Combine(dataFolder, "downloads.lock");
    private FileStream? _held;

    public bool TryTake()
    {
        try
        {
            _held ??= new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public void Release()
    {
        _held?.Dispose();
        _held = null;
    }
}
