# Downloads belong to the application

The application owns downloads: the list, the transfer, the retries, the file and the install. A
plugin only teaches it to download from one place, which is a source. Nexus is the first.

## The contract

In the SDK. The names are the specification; members may gain what a test shows is missing, reported
as a question first.

- `IPluginRegistrar.RegisterDownloadSource(IDownloadSource)`.
- `IPluginContext.Downloads` is `IDownloads`: the items of every game, an event for each change,
  `Enqueue(requests, gameId?)`, `Cancel`, `Retry`, `Remove`, `Install`, `ReceiveLink(uri)`, an event
  when a file is complete, `Adopt` for what a plugin already had on disk, `Pause`, `Resume` and
  `CancelBatch` for the queue, `Sources`, the registered sources,
  and `IsPaused` and `RunsElsewhere` with an event when either changes.
- `DownloadRequest`: the id of the source, a `Reference` that names the file inside it, and
  optionally a name, a version, a group, the FOMOD choices, and a one-time `Grant`. A grant is never
  written to disk or to the log.
- `IDownloadSource`: `Id`, `DisplayName`, the link schemes it reads, and
  - `Read(link)`: the request the link stands for, or null when it is not one of its own;
  - `IsFor(reference, game)`: whether the file is for that game, or null when it cannot tell;
  - `ResolveAsync(request, cancellation)`: one of the answers below;
  - `InstalledFolder(reference)`: the mod this file updates, or null for a new one;
  - `CreateStatusView()`: what it shows about the account, or null.
- The answers: `Ready` (URL, file name, name, version, group), `NeedsUser` (the page to open),
  `Expands` (other requests, in order, of any source), `Refused` (a message for the user).

`RequestInstallMod` takes one request with the path, the FOMOD choices and the folder to update, all
travelling together. `SetInstallFolderHint`, `SetActiveDownloadCheck`, `SetModNameSuggester` and
`NxmLinkEvent` leave the SDK.

## Behaviour

**The list belongs to the game.** Every profile of a game sees the same list. An item is unique by
game, source and reference: asking again for one that is queued or running does nothing, and for one
that ended starts it again in the same place.

**Which game.** Of a link or a request that names no game: the open game if the file is for it, else
the first game it is for. When it is for none, it goes to the open game only if the source cannot
tell; otherwise nothing is downloaded and the user is told the game is not in CMM. With no game at
all, the same message. A link that arrives before the games are loaded waits for them.

**Transfer.** Three at a time, the rest in order. It writes beside the destination and takes the
final name only when complete, so a file with a final name is a whole file. The file goes to the
downloads folder of its game. The name a source gives is reduced to a file name the disk accepts. If
the name is taken by another item, it gains a number. Only `http` and `https`. A name
taken on disk by a file no item owns gains a number too. A server that sends nothing for 60 seconds
fails the transfer and frees its place.

**The user has to click.** After `NeedsUser` the application opens that page and the item waits. The
other queued items of that source stay queued until it is claimed or cancelled: one page at a time.
`Retry` on a waiting item opens its page again. The claim is a link whose request has the same reference, and its grant is used at once. A
batch can be paused, resumed and cancelled. A link the user has just clicked is held neither by the
pause nor by an open page. A link with another reference is an ordinary download.

**Two applications on the same data.** The downloads belong to the one that holds a lock on the data
folder. The other shows the list, starts, changes and cleans nothing, and says that the downloads run
in the CMM that is already open. It takes over when that one closes.

**`Expands`** replaces the item by the requests it expands to, keeping their order. A request for a
source that is not installed becomes an item that failed, naming the source.

**Changing game or profile** asks nothing: the list is per game and what runs goes on.

**Ending.** Failed, cancelled and interrupted items stay and can be tried again. Closing the
application with something running asks, as it does today, and what was running, queued or waiting
comes back as interrupted. Removing an item takes it off the list and leaves the file on disk.

**Install.** Gives the installer the item's FOMOD choices, its name and the folder to update. The mod
gets the item's version and group. An archive installed by hand from a file the list knows gets the
same name, version and group. The choices are kept with the item across restarts. A FOMOD
choice is found by the position of its step, group and option when the names agree, and otherwise by
name when only one has it. If one cannot be found, the wizard opens with those that were. A group the
author left empty stays empty where the installer allows it.

**Source missing.** Its items stay, what is on disk installs, and trying again names what is missing.

**Links.** The application takes any `scheme://` argument at start or from a second instance and
offers it to each source in turn. When none reads it, the user is told. It knows no scheme by name.

## The screen

DOWNLOADS is a workspace tab, after OVERRIDES, built over the SDK alone. It shows the open game's
items: what is running or waiting first, in the order of the queue, then the rest, newest first. Each has its name, file, source,
state and progress, and the actions its state allows. The batch bar shows how many are waiting, and how many of them in other games, with
pause and cancel. Each source's status view goes at the top. The tab leaves the inspector.

## Nexus

Keeps the API, the account, the registration of `nxm://`, search, update checks and tracking. The code
that talks to Nexus changes only in who calls it. When the API refuses a link for lack of Premium the
answer is `NeedsUser`, for one file as for a batch. The free and the paid account take the same path.
A collection is a reference that `Expands`; the browser window queues it that way too.

**What is already there.** On its first start with this version the plugin hands its old list to
`Adopt`, once. The game is the one whose downloads folder holds the file, or else by `IsFor`; what
belongs to no game is left out and logged. The same file in several profiles becomes one item.
`nexus.db` is only read.

## Collections

They stay in the Nexus plugin, as a reference that `Expands`, until the last delivery of
`mod-lists.md` moves them to a plugin of their own.

## Not in this design

Other sources. A plugin depending on another. Updating or removing a whole collection. Resuming a
transfer from the middle.

## Accepted when

Tests with a fake source and a local server, no network:

- download, cancel, fail, try again, and a restart in the middle; a broken transfer leaves no file
  with a final name;
- never more than three transfers, and the order kept;
- a link before the games are loaded, a repeated one, one nobody reads, one for a game that is not
  open, one for a game that is not in CMM;
- a hostile file name stays inside the downloads folder;
- two installs asked for in a row each get their own choices, name and folder;
- a batch that needs the user opens one page at a time, in order; pause, resume, cancel, and an item
  cancelled while its page is open;
- a source missing at the next start;
- a grant reaches neither the database nor the log;
- recorded Nexus answers give the same names, versions and groups as today, for a paid and a free
  account; a recorded collection gives the right order and choices, and its mods take the name and
  version the collection gives them, before and after a restart;
- an existing `nexus.db` appears in the list, once, and is unchanged;
- no file of the application or the SDK on the way of a download names Nexus or `nxm`;
- the DOWNLOADS screen has its picture, and the inspector pictures lose the tab.

The real Nexus API with an account is covered by none of these.
