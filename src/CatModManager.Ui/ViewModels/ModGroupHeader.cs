namespace CatModManager.Ui.ViewModels;

/// <summary>
/// The heading above the mods whose main group it names. Built from the list, never stored: a mod
/// carries its groups, and what divides the list is read off them rather than placed among them.
/// </summary>
public class ModGroupHeader
{
    public ModGroupHeader(string name, int count)
    {
        Name  = name;
        Count = count;
    }

    public string Name  { get; }
    public int    Count { get; }
}
