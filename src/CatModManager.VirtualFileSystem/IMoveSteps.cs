namespace CatModManager.VirtualFileSystem;

/// <summary>What <see cref="FileMover"/> does to the disk that can fail part of the way.</summary>
public interface IMoveSteps
{
    /// <summary>
    /// Renames a file or folder, replacing a file already there. False, with nothing changed, when
    /// the two places are on different filesystems.
    /// </summary>
    /// <exception cref="System.IO.IOException">When it cannot be renamed for any other reason.</exception>
    bool TryRename(string source, string destination);

    /// <summary>Copies one file, its modification time with it, to a path where nothing is.</summary>
    void Copy(string source, string destination);

    /// <summary>Deletes a file, or a folder with what it holds.</summary>
    void Delete(string path);
}
