using System.IO;
using System.IO.Compression;

namespace CatModManager.Tests.Support;

public static class TestArchive
{
    /// <summary>Writes a zip holding one file at <paramref name="path"/>, replacing what is there, and returns the path.</summary>
    public static string At(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("readme.txt").Open());
        writer.Write("x");
        return path;
    }
}
