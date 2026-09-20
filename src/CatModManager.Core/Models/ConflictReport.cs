using System.Collections.Generic;

namespace CatModManager.Core.Models;

public enum ConflictType
{
    /// <summary>This mod's file overrides a lower-priority mod.</summary>
    Wins,
    /// <summary>This mod's file is overridden by a higher-priority mod.</summary>
    Loses
}

public record ModConflictInfo(string FilePath, string OtherModName, ConflictType Type);

public class ConflictReport
{
    /// <summary>
    /// The mod this is about. Carried as the mod and not as its name because two mods may be called
    /// the same thing, and a caller looking up its own report by name would read the other one's.
    /// </summary>
    public required Mod Mod { get; init; }

    public string ModName => Mod.Name;

    public List<ModConflictInfo> Conflicts { get; init; } = new();
    public bool HasConflicts => Conflicts.Count > 0;
}
