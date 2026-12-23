using System;
using System.Collections.Generic;
using Avalonia.Controls;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views.Sidebar;

/// <summary>One of the sidebar's own blocks, contributed through the interface a plugin uses.</summary>
internal sealed record BuiltinSidebarSection(string SectionId, string Title, int Order, Func<Control> Build)
    : ISidebarSection
{
    public object CreateView() => Build();

    public static IReadOnlyList<ISidebarSection> Create(IModManagerState state)
    {
        var session = new Lazy<SessionViewModel>(() => new SessionViewModel(state));

        return
        [
            new BuiltinSidebarSection("cmm.game",    "GAME",        10, () => new GameSection    { DataContext = session.Value }),
            new BuiltinSidebarSection("cmm.profile", "PROFILE",     20, () => new ProfileSection { DataContext = session.Value }),
            new BuiltinSidebarSection("cmm.actions", "ACTIONS",     30, () => new ActionsSection { DataContext = session.Value }),
            new BuiltinSidebarSection("cmm.folders", "OPEN FOLDER", 40, () => new FoldersSection()),
        ];
    }
}

/// <summary>A button in the sidebar's footer.</summary>
internal sealed record BuiltinSidebarAction(string Label, string Icon, Func<System.Threading.Tasks.Task> Run) : ISidebarAction
{
    public System.Threading.Tasks.Task ExecuteAsync() => Run();
}
