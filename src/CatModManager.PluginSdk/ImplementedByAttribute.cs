using System;

namespace CatModManager.PluginSdk;

/// <summary>Which side implements an interface of the SDK.</summary>
public enum ImplementedBy
{
    /// <summary>Only CMM implements it, so it may gain members in a version that only adds.</summary>
    Cmm,

    /// <summary>
    /// Plugins implement it, whether or not CMM does too. It only gains members that have a default
    /// implementation, until a version that breaks.
    /// </summary>
    Plugins,
}

/// <summary>Carried by every public interface of the SDK.</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class ImplementedByAttribute(ImplementedBy side) : Attribute
{
    public ImplementedBy Side { get; } = side;
}
