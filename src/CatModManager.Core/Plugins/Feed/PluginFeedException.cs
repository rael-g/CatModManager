using System;

namespace CatModManager.Core.Plugins.Feed;

/// <summary>nuget.org could not be asked, or what it answered cannot be used. The message says which.</summary>
public sealed class PluginFeedException(string message, Exception? inner = null) : Exception(message, inner)
{
    public const string Unreachable = "Could not reach nuget.org.";
}
