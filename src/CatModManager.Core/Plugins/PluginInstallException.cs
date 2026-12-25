using System;

namespace CatModManager.Core.Plugins;

/// <summary>Why a package is not installed. Nothing was changed.</summary>
public sealed class PluginInstallException(string message, Exception? inner = null) : Exception(message, inner);
