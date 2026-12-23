using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using CatModManager.Theme;

namespace CatModManager.Ui.Plugins;

/// <summary>
/// The three group submenus: making a group the main one, joining it, and leaving it.
/// </summary>
/// <param name="askName">Asks for the name of a new group. Null means the user declined.</param>
internal sealed class BuiltinGroupActions(IModManagerState state, Func<Task<string?>> askName)
{
    private const string NewGroupSection = "new";

    public IReadOnlyList<IModActionEntry> All =>
    [
        new GroupMenu("Main group", mods =>
        [
            .. InUse().Select(g => new GroupAction(g, mod => mod.Group = g)),
            new NewGroupAction(state, askName, (mod, group) => mod.Group = group),
        ]),
        new GroupMenu("Add to group", mods =>
        [
            .. InUse().Where(g => mods.Any(m => !IsIn(m, g))).Select(g => new GroupAction(g, mod => mod.JoinGroup(g))),
            new NewGroupAction(state, askName, (mod, group) => mod.JoinGroup(group)),
        ]),
        new GroupMenu("Remove from group", mods =>
        [
            .. InUse().Where(g => mods.Any(m => IsIn(m, g))).Select(g => new GroupAction(g, mod => mod.LeaveGroup(g))),
        ]),
    ];

    public static Task<string?> AskNameAsync() =>
        CmmWindow.Main is { } owner ? CmmAsk.ForTextAsync(owner, "New group") : Task.FromResult<string?>(null);

    private IEnumerable<string> InUse() =>
        state.AllMods.SelectMany(m => m.Groups)
             .Distinct(StringComparer.OrdinalIgnoreCase)
             .OrderBy(g => g, StringComparer.OrdinalIgnoreCase);

    private static bool IsIn(IModInfo mod, string group) =>
        mod.Groups.Contains(group, StringComparer.OrdinalIgnoreCase);

    private sealed class GroupMenu(
        string label, Func<IReadOnlyList<IModInfo>, IReadOnlyList<IModActionEntry>> items) : IModActionMenu
    {
        public string Label   => label;
        public string Section => ModActionSection.Groups;

        public IReadOnlyList<IModActionEntry> Items(IReadOnlyList<IModInfo> mods) =>
            mods.Count == 0 ? [] : items(mods);
    }

    private sealed class GroupAction(string group, Action<IModInfo> change) : IModAction
    {
        public string Label   => group;
        public string Section => ModActionSection.Groups;

        public Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
        {
            foreach (var mod in mods) change(mod);
            return Task.FromResult<string?>(null);
        }
    }

    private sealed class NewGroupAction(
        IModManagerState state, Func<Task<string?>> askName, Action<IModInfo, string> change) : IModAction
    {
        public string Label   => "New group...";
        public string Section => NewGroupSection;

        public async Task<string?> ExecuteAsync(IReadOnlyList<IModInfo> mods)
        {
            if (await askName() is not { } group) return null;

            state.ChangeTogether(() => { foreach (var mod in mods) change(mod, group); });
            return null;
        }
    }
}
