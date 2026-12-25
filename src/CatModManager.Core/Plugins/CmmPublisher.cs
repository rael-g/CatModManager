using System;
using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Plugins;

public static class CmmPublisher
{
    /// <summary>The nuget.org account our plugins are published by.</summary>
    public const string Owner = "raelg";

    /// <summary>Whether nuget.org says we own it. Nothing else, its id included, says so.</summary>
    public static bool Owns(IReadOnlyList<string>? owners) =>
        owners?.Contains(Owner, StringComparer.OrdinalIgnoreCase) == true;
}
