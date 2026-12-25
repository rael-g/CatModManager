using System.Collections.Generic;

namespace CatModManager.PluginSdk;

[ImplementedBy(ImplementedBy.Cmm)]
public interface IFileService
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    void CreateDirectory(string path);
    void CopyFile(string source, string destination, bool overwrite);
    void CopyDirectory(string source, string destination);
    void DeleteFile(string path);
    void DeleteDirectory(string path, bool recursive);
    void MoveDirectory(string fromPath, string targetPath);
    
    string ReadAllText(string path);
    void WriteAllText(string path, string contents);
    string[] ReadAllLines(string path);
    void WriteAllLines(string path, string[] contents);
    string[] GetFiles(string path, string searchPattern, bool recursive = false);

    /// <summary>Immediate subdirectories of <paramref name="path"/>, or empty if it does not exist.</summary>
    string[] GetDirectories(string path);

    /// <summary>
    /// The final target of the symbolic link at <paramref name="path"/>, or null when it is not a
    /// link. Throws when nothing exists there.
    /// </summary>
    string? ResolveLinkTarget(string path);
}
