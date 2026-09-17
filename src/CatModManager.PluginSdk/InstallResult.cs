namespace CatModManager.PluginSdk;

public class InstallResult
{
    public bool IsSuccess { get; init; }
    public string? ErrorMessage { get; init; }

    /// <summary>What the install copies, in copy order. Empty means nothing was chosen.</summary>
    public FileMapping FileMapping { get; init; } = new();

    public static InstallResult Success(FileMapping fileMapping) =>
        new() { IsSuccess = true, FileMapping = fileMapping };

    public static InstallResult Failure(string error) =>
        new() { IsSuccess = false, ErrorMessage = error };
}
