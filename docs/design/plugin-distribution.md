# Plugin distribution

A plugin is published on nuget.org, found and installed from the application, and lives in the data folder.
CMM ships none. Ours go through the same door as anybody's.

## 1. The package

- A plugin is a NuGet package of the package type `CmmPlugin`. The type is how it is found: neither a prefix
  nor a tag means anything, and the package id is free.
- One package is one plugin and holds all it needs, under `plugin/`: `<id>.dll`, `<id>.deps.json`, its own
  libraries and the native ones by platform. CMM never downloads the dependency of a dependency.
- The SDK is one package, `CatModManager.PluginSdk`, holding `CatModManager.PluginSdk.dll`,
  `CatModManager.Theme.dll` and `CatModManager.Capabilities.dll`. It is the only dependency a plugin package
  declares, with the range of versions it works with, so compatibility is known before downloading.
- The SDK package brings the build rules. `dotnet pack` on a plugin project gives a package in this format, or
  fails saying why.

## 2. Identity

The id of a plugin is the id of its package, the name of its DLL and of its folder. Ids are compared without
case. Name, version and author are read from the metadata of the DLL without running it. `ICmmPlugin` has
`Initialize` and `ShutdownAsync` only.

| Was | Is |
|---|---|
| `nexus-mods` | `CmmPlugin.NexusMods` |
| `nexus-collections` | `CmmPlugin.NexusCollections` |
| `fomod-installer` | `CmmPlugin.FomodInstaller` |
| `bethesda-tools` | `CmmPlugin.BethesdaTools` |
| `capcom-re-engine` | `CmmPlugin.REEngine` |
| `save-manager` | `CmmPlugin.SaveManager` |

Settings, data per profile and data folders (`plugins/nexusmods`, `save_backups`) are renamed once, and nothing
is lost if that is cut short. A recipe with an old id is read as the new one.

When a recipe has data of a plugin that is not installed, the import window offers **Find**, which opens the
search on that exact id. It never offers to install: a recipe comes from a stranger.

## 3. Version of the contract

- The SDK has one version, apart from that of the application.
- While it is 0.x, another second number breaks and another third number only adds. A plugin made for 0.2.1
  loads in 0.2.1 or later, and not in 0.3. From 1.0 on the first number breaks.
- Another major version of a shared library is a break.
- `eng/ci.sh` fails on a break without the number that says so, compared with the last published version. Before
  there is one, it compares with a recorded baseline. An interface CMM implements may gain members. One a plugin
  implements only gains members with a default implementation. Each interface is marked as one or the other, and
  one with no mark fails. Publishing the SDK fails unless the recorded baseline is the API being published, so that the
  next break is measured from it.
- Packing fails when a plugin uses a shared library in a version later than that of the SDK.
- The newest version that works in this CMM is installed, which may not be the newest.
- The loader checks again from the metadata, without running the plugin, for a plugin too old or too new.

Shared libraries, which are the SDK and what it depends on, always come from the application. Any other comes from
the folder of the plugin, also when the application has it. Two plugins may bring different versions of one.

## 4. On the disk

- Installed: `<data>/installed-plugins/<id>/<version>/`. Data of the plugin: `<data>/plugins/<id>/`.
- The contract gives a plugin its own data folder, `DataFolder`, and no longer that of CMM. What a plugin read from
  there, such as the game definitions, comes through the contract.
- **Install:** download aside, check the SHA-512 that nuget.org publishes, check the type, the dependencies, every
  path and the unpacked size (at most 512 MB and 10,000 files), then rename into place. A failure at any point changes nothing. A change takes
  effect when CMM next opens, and the list says so.
- **Install from file** takes a `.nupkg` through the same checks but that of the published hash.
- A version already installed is not replaced by one with the same number and other content: it is refused, saying to
  uninstall it first or give it another version. With the same content it is installed again, which clears a failure.
- **Update:** the new version is installed beside. Before it first runs, the settings, the data per profile and the
  data folder of the plugin are copied. When it loads, the old version and the copy are deleted. When it does not,
  that session goes without the plugin, the copy is put back, and the next one uses the old version. The old one
  never loads in the same session. A data folder over 200 MB is not copied, and the question of the update says so.
- **Uninstall:** it is gone when CMM next opens. Its data stays unless "Delete its data too" is ticked.
- **Turn off:** it stays installed and does not load.
- **With a game mounted nothing changes.** When CMM opens with a mount standing, it loads the plugins that were
  loaded when it was mounted, in the same versions. Changes wait for the first start with nothing mounted, and the
  list says "after unmounting and restarting".
- Only what CMM installed is loaded. Another folder there is listed as "Not installed by CMM", with an Install that asks
  the same question.
- `CMM_DEV_PLUGINS` names folders of plugins in development, listed as such. Our own build uses it.

## 5. When it fails

| Case | What happens |
|---|---|
| Made for another SDK | not loaded: "Made for SDK 0.2, this CMM has 0.3", and Update when there is a version that works |
| Failure while starting | not loaded, with the message. What it registers counts only once it has started |
| CMM died while loading it | skipped when CMM next opens, with "Try again" |
| None of that is enough | `--no-plugins` opens without any. With a game mounted it says first that unmounting goes without them |
| CMM was updated with a game mounted, and the plugin no longer loads | says before unmounting that it goes without the plugin; the files of the game come back the same |
| What stands was mounted by a CMM that did not record its plugins, and none is loaded | says before unmounting that it goes without them |
| Updating CMM left plugins behind | a window names them, with "Update all" |
| No network | "Could not reach nuget.org." The installed ones work |
| Known vulnerability in a version | said in the search and in the installed list |
| No longer on nuget.org | said in the installed list; the user decides |

Every plugin that is installed and not loaded is in the installed list with the reason.

## 6. Trust

A plugin is code with the powers of CMM, and no check makes it safe. What is offered is an informed decision.

- Installing asks first, for ours too: the name, who published it, where it comes from, and that a plugin can do
  anything the user can. Several chosen together are one question that names each.
- "By the CMM authors" is said only when the owner on nuget.org is `CmmPublisher.Owner`. The id counts for
  nothing. Installed from a file, nothing is said of the author but what the file claims, as a claim.
- Nothing is installed or updated without a click. When CMM starts it asks nuget.org which of the plugins installed
  from there have updates, sending their ids and nothing of the user.
- One installed from a file is never looked up nor offered an update: the same id on nuget.org may be a stranger's.
  Putting the one of nuget.org in its place is done from the search, and the question says the installed one came
  from a file. The question of an update also says when the owners are not those it was installed from.
- CMM never asks for administrator rights.

## 7. Ours

- Neither the Windows nor the Linux package brings a plugin.
- When no plugin has ever been installed, CMM opens a window with ours, a line about each, none ticked, one Install
  for those chosen, and Install from file. "Not now" closes it for good. One whose settings are already there
  comes first.
- Each has its own version. A tag publishes one, `plugin/<id>/v<version>`, and `sdk/v<version>` the SDK, from GitHub
  with a temporary credential of nuget.org and no stored key.
- `CmmPlugin.SaveManager` is not published nor offered.

## 8. Not done, on purpose

A plugin that depends on another, installing without a restart, sources other than nuget.org, a signature of our
own, translations.

## Accepted when

- A sample plugin outside the repository, built only from the packages made here, compiles, packs, installs and shows
  its tab in the real application.
- Ours are packed, installed from a fake nuget served locally and loaded, in every run of `eng/ci.sh`.
- A plugin with its own library, one with a native one, and two with different versions of the same.
- Every row of section 5, and CMM dying at each step of installing, updating and uninstalling.
- Hostile packages: a path that escapes, a false size, a wrong hash, another type, one dependency too many.
- `CmmPlugin.Fake` of another owner is not said to be ours.
- Settings, plugin orders and `nexus.db` survive the new ids, also when cut short.
- A recipe with a missing plugin leads to the search and never installs.
- CMM opened with a game mounted, after updating, turning off and uninstalling the plugin that was there.
- An update that fails after changing its own data: the old version is back with the data of before.
- A break of the SDK without the number fails; a new member in an interface CMM implements passes.
- Pictures of the search, the question, the installed list with failures, and the first window.
- No test talks to nuget.org.
- `eng/ci.sh` passes for each delivery.
