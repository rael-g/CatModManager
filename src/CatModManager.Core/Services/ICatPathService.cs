namespace CatModManager.Core.Services;

public interface ICatPathService
{
    string BaseDataPath { get; }
    string GameSupportsPath { get; }
    string DownloadsPath { get; }
}
