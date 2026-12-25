using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using CatModManager.Core.Plugins.Feed;

namespace CatModManager.Ui.Plugins;

/// <summary>Where this application looks for plugins.</summary>
public static class NuGetOfThisApp
{
    /// <summary>
    /// Names another service index, for a server made to try the application with. Only the environment
    /// can name it, never a file or a recipe, and with it plain http to this computer is followed.
    /// </summary>
    public const string Variable = "CMM_PLUGIN_FEED";

    private const string ServiceIndex = "https://api.nuget.org/v3/index.json";

    public static PluginFeed Feed(string? variable)
    {
        var other = Uri.TryCreate(variable, UriKind.Absolute, out var named) ? named : null;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
        };
        return new PluginFeed(
            new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan },
            other ?? new Uri(ServiceIndex),
            new ProductInfoHeaderValue("CatModManager", AppVersion.Current.ToString(3)),
            loopbackHttp: other != null);
    }
}
