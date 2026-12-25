# Writing a plugin for Cat Mod Manager

A plugin is a .NET 10 class library that references one package, `CatModManager.PluginSdk`, and holds
one public class implementing `ICmmPlugin`. It is published on nuget.org as a package of the type
`CmmPlugin`, which is how CMM finds it.

**A plugin runs with the powers of CMM.** It can do anything its user can, and nothing confines it.

## From an empty folder

The files below are a whole plugin, the one in `tests/SamplePlugin`: it adds a tab to the inspector
that names the selected mod. Put them in a folder of their own.

`SamplePlugin.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <Version>1.0.0</Version>
    <Authors>A plugin author</Authors>
    <Description>Adds a tab to the inspector that says which mod is selected.</Description>
    <AssemblyTitle>Sample Plugin</AssemblyTitle>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="CatModManager.PluginSdk" Version="0.*" />
  </ItemGroup>

</Project>
```

`SamplePlugin.cs`, the class CMM starts and the tab it registers:

```csharp
using CatModManager.PluginSdk;

namespace SamplePlugin;

public sealed class Plugin : ICmmPlugin
{
    public void Initialize(IPluginContext context) => context.Ui.RegisterInspectorTab(new SampleTab());
}

public sealed class SampleTab : IInspectorTab
{
    private readonly SampleViewModel _viewModel = new();

    public string TabId => "sample";

    public string TabLabel => "SAMPLE";

    public bool IsVisible(IModInfo? selectedMod) => true;

    public object CreateView(IModInfo? mod)
    {
        _viewModel.Selected = mod?.Name ?? "No mod selected";
        return new SampleView { DataContext = _viewModel };
    }
}
```

`SampleViewModel.cs`:

```csharp
using CommunityToolkit.Mvvm.ComponentModel;

namespace SamplePlugin;

public sealed partial class SampleViewModel : ObservableObject
{
    [ObservableProperty] private string _selected = "";
}
```

`SampleView.axaml`:

```xml
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:local="clr-namespace:SamplePlugin"
             x:Class="SamplePlugin.SampleView"
             x:DataType="local:SampleViewModel">
  <TextBlock Margin="12" Text="{Binding Selected}" />
</UserControl>
```

`SampleView.axaml.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace SamplePlugin;

public sealed partial class SampleView : UserControl
{
    public SampleView() => AvaloniaXamlLoader.Load(this);
}
```

Build it, then try it:

```bash
dotnet build
CMM_DEV_PLUGINS=$PWD/bin/Debug/net10.0 CatModManager
```

## Trying it while you write it

`CMM_DEV_PLUGINS` names the folders plugins are built into, separated as in `PATH`. CMM loads what is
there as plugins in development, listed as such, and never looks for updates of them. Build again and
open CMM again to see a change: nothing is reloaded while it runs.

`CatModManager --no-plugins` opens CMM without any plugin.

## The package

```bash
dotnet pack -c Release
```

This makes a `.nupkg` in the format CMM installs, or stops saying why. **Install from file…** in the
Plugins window takes it, so it can be tried as your users will get it.

The package holds, under `plugin/`, your DLL, its `.deps.json`, your own libraries and the native
ones of every platform. Its only declared dependency is the SDK, with the range of versions your
plugin works with.

| Error | What is wrong |
|---|---|
| CMM001 | The package id is not the assembly name. They are both the id of the plugin |
| CMM002 | There is no version. Set `<Version>` |
| CMM003 | There is no author. Set `<Authors>` |
| CMM004 | There is no description. Set `<Description>` |
| CMM005 | A library CMM provides is used in a version later than that of the SDK. Use that one or an earlier one |
| CMM006 | No public class implements `ICmmPlugin` |
| CMM007 | More than one class implements `ICmmPlugin` |

## Identity

| What | Where it comes from |
|---|---|
| Id | The assembly name. It is also the package id and the name of the DLL and of the folder |
| Name | `<AssemblyTitle>`, or the id. CMM shows the id beneath a name that differs, since a title is only a claim |
| Version | `<Version>` |
| Author | `<Authors>`, shown as what the package claims |
| Description | `<Description>`, one line saying what the plugin does |

Ids are compared without case. Choose the id once: the settings and data of your users are kept under
it. Who publishes a plugin is what nuget.org says of its owners, and CMM shows that.

A version is never replaced: CMM refuses a package with the number of an installed one and other
content.

## Versions of the SDK

While the SDK is 0.x, a new second number may break plugins and a new third number only adds. A plugin
built with 0.2.1 loads in a CMM with 0.2.1 or later, and not in one with 0.3. From 1.0 on, a new first
number breaks. A new major version of a library CMM shares also breaks.

`Version="0.*"` builds against the newest SDK. Name an exact version to keep your plugin loading in
older copies of CMM. After a break, publish a new version of your plugin built against the new SDK:
CMM offers each user the newest version that works in their copy.

## Libraries

The SDK and everything it depends on, Avalonia and CommunityToolkit.Mvvm among them, always come from
CMM, and are not put in your package.

Any other library you reference goes into the package, managed or native, and is loaded from the
folder of your plugin, even when CMM has one too. Two plugins may bring different versions of the
same library. A dependency is never downloaded on the user's machine.

## What the context gives you

`Initialize` receives an `IPluginContext`. Keep it for as long as you need it.

| Member | For |
|---|---|
| `Ui` | Registering what you add: tabs, inspector sections, menu and mod actions, installers, hooks, download sources, recipe readers |
| `State` | The mods, the profile and the game on screen |
| `Events` | Publishing and subscribing to events |
| `Log` | Writing to the log of CMM |
| `Settings` | Your preferences on this machine, stored as JSON |
| `ProfileData` | What you keep about each profile. It is copied with the profile and travels in recipes |
| `DataFolder` | Your own folder for everything else |
| `GameDefinitionFolders` | The folders game definitions are read from |
| `ArchiveExtractor` | Unpacking archives |
| `Downloads`, `Origins`, `RecipeExport` | Asking for downloads, saying where a mod came from, adding to exported recipes |

`DataFolder` is the only place to write files of your own. Do not write next to your DLL: that folder
is replaced on update. Do not put anything of this machine, such as an absolute path, in
`ProfileData`: a recipe made from the profile is read on other machines.

Before a new version of your plugin first runs, CMM copies its settings, its data per profile and its
data folder. If that version does not load, they are put back and the old version returns. A data
folder over 200 MB is not copied.

## Publishing on nuget.org

Sign in on nuget.org, create an account, and create an API key with the Push scope. Then push the
package:

```bash
dotnet nuget push bin/Release/SamplePlugin.1.0.0.nupkg --api-key <your key> --source https://api.nuget.org/v3/index.json
```

nuget.org validates and indexes a package before it shows in searches, and says this usually takes
less than 15 minutes. The package can also be uploaded on the site. From GitHub Actions, nuget.org
offers
[Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing), which
needs no stored key.

Your plugin is then found in **Tools ▸ Browse Plugins**. Use a package id of your own: `SamplePlugin`
above is only an example.
