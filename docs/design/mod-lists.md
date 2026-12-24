# Mod lists

A profile is saved to a file and recreated elsewhere: the same mods, in the same order, installed the
same way. A collection is the same thing from another place: whoever reads one translates it into a
list, and everything after that is a single path.

Five deliveries, in this order, after `downloads.md`: the recipe; profiles that list only their own
mods; the plugin order per profile; export and import; collections. Each has its own merge.

## 1. The recipe

The application records, at the end of every install that succeeds:

- **the package:** file name, size, SHA-256 and MD5, both computed in one read. SHA-256 decides
  whether two packages are the same when both sides have it, otherwise MD5 does;
- **the origin**, when it came from a download: source id and reference;
- **the result:** the moves from package to mod folder as they were copied, after every
  `IPostInstallStage`;
- **the choices**, in the format of the installer that made them, and that installer's name. The
  application stores and returns them without reading them. `InstallResult` carries them out of an
  installer and `InstallRequest` carries them in.

With the same package the result is repeated without the installer, the wizard or the plugin that
made it. The same source may go to several places, and a later move overwrites an earlier one. Files of an installed mod are not hashed: the recipe says how it was installed, not how it is.

Updating a mod replaces its recipe, which then describes a clean install of the new package, and uninstalling deletes it. A cancelled or failed install records
nothing. A package that becomes several mods gives each its own recipe. A mod installed from a folder
has no package. No absolute path is ever recorded.

**One owner for the origin.** The Nexus plugin stops storing it and asks the application. What
`nexus.db` holds is adopted once, and that file is only read.

**FOMOD choices** name step, group and option by position, with the names to verify. When position and
name disagree, the only item with that name is the one meant; with none or several the choice does not
match.

**Mods installed before this version** get the origin the Nexus plugin knows, and the hashes when the
package is still in the downloads folder. They have no result and no choices.

## 2. A profile lists only its own mods

- Installing puts the mod in the profile it was installed into, and in no other.
- **Add Installed Mod** offers the mods of the game that this profile does not list.
- **Remove Mod**, when no other profile lists the mod, confirms and deletes it from disk. When others
  do, it names them and offers "only from this profile" or "from all of them, and delete from disk".
  The second is refused while one of those profiles is mounted.
- **Refresh** adds to the open profile only folders the game does not know. A folder that is gone
  leaves the open profile.
- Saving a profile never forgets a mod of the game. The game forgets one when it is uninstalled, or
  when its folder is gone and no profile lists it.
- Deleting a profile offers to uninstall the mods only it lists. Those kept stay available through Add
  Installed Mod.
- On upgrade every profile keeps the rows it has saved, enabled or not.

Capture folders keep their own rule: they belong to one profile and are never offered to another.

## 3. Data of a plugin per profile, and the plugin order

A plugin can store data per profile in the application. It is copied when the profile is duplicated,
deleted with it, and travels in a list.

The order and state of `.esp`, `.esm` and `.esl` files belong to the profile. BethesdaTools:

- writes `plugins.txt` with the order of the profile being mounted, before the mount;
- before writing the order of another profile, reads the file back into the profile mounted last, so
  what LOOT or the game changed is kept;
- the first time, gives the current order to every profile the game already has.

The order is saved when it changes, and the Save button leaves. A name in the order whose file is not
installed stays in the stored order and is not written to `plugins.txt`.

## 4. The file

`.cmmlist` is a zip with `list.json` and, when the user chose to include overrides, `files/`.
`list.json` holds the format number, the game, the name of the list, the mods in order (name, version,
groups, pinned, mount point, recipe), the mount points they use, and one block per plugin with data for
the profile. It never contains a mod. A newer format than the application knows is refused, saying to
update.

## 5. Export

Profile > Export List. Only enabled mods are exported; a disabled one appears neither in the window nor
in the file. The window counts and names the mods in each state:

| State | On the other side |
|---|---|
| Complete | downloads and installs by itself |
| No origin | the user points at the file, the hash confirms it, and it installs by itself |
| No result | downloads by itself, and the user installs |
| Neither | name and version, for the user to look for |

**Recognise files** asks the sources for the packages without origin, by MD5, and only when clicked.
Only the hash is sent. With several answers the one with the same file name is used; with none equal,
the package stays without origin. A source that cannot be reached is reported and changes nothing.

Overrides are listed by folder with their size, unticked. The window says that files outside the game
folder, such as INIs, are not included.

A mount point inside the game folder is written relative to it. Of any other only the name is written.

## 6. Import

Profile > Import List, or a list a source answered to a link. It always creates a new profile and
changes no other. A list of another game is refused.

Before anything is created the window shows: mods already installed, to download and to look for;
optional mods, unticked; mount points to create; mount points whose folder the user must choose;
missing plugins; overrides included; and what the list asks for that CMM does not do. Executables and
libraries among the overrides are named and enter only with a confirmation of their own.

Each mod takes the first of these that applies:

1. The game has it with the same package and the same result: both profiles use that mod. Its name,
   version and groups stay as they are.
2. The package is in the downloads folder, by hash: it is installed from there, beside any other
   install of the same mod.
3. It has an origin whose source is installed: it is queued for download.
4. Otherwise it waits for the user to point at the file.

**What is missing is never a row of the mod list.** It is an item in DOWNLOADS with its name, reason and
action: downloading, click on the site, point at the file, failed, answer the installer. Items are
grouped by the list that asked for them, with how many are missing. Removing an item gives up on that
mod. Nothing opens by itself: an installer that needs an answer waits behind a button.

**When a package arrives** the mod is installed into the profile of the import, even with another one
open, right after the nearest earlier mod of the list that the profile holds, or first when there is
none. What the user reordered meanwhile stays where they put it. A package two lists wait for is
downloaded once and serves both.

With the expected hash the result is repeated; with no result the choices are used if all of them match
the package. In any other case the installer opens from the item, with what matched already selected. A
file gone from its origin becomes "point at the file".

Overrides and plugin data enter when the profile is created. The data of a missing plugin is kept and
delivered when that plugin appears. An incomplete profile mounts what it has. The pending list is
stored whole, so closing the application loses nothing. Deleting the profile gives up on the rest.

## 7. Collections

A download source can answer a link with a list, which opens the import window. That answer takes the
place of `Expands`, and `CmmPlugin.NexusCollections` of `downloads.md` is delivered here. It only
translates the manifest:

| In the manifest | In the list |
|---|---|
| Nexus file, with MD5 and size | origin and package |
| FOMOD choices by step, group and position | choices |
| file list with a hash for each | result, matched by content when extracted |
| "before" and "after" rules | the order; without a rule, the order of the manifest |
| phases | nothing: installing in phases is not needed |
| optional | optional |
| mod bundled in the collection | a local file, installed from there |
| page or manual instruction | point at the file, with the text and a link that opens on click |
| plugin order | the BethesdaTools data |
| LOOT rules, INI tweaks, tools, binary patches, file overrides | not applied, and the window says which and for what mods |

In a cycle of rules the order of the manifest wins among those involved, and the log names them.

Removing a collection is deleting its profile. Updating one is importing the new revision, which makes
another profile and reuses what did not change.

## 8. Trust

A list comes from a stranger. Nothing is downloaded from an address found in one, only by reference to
an installed source. No move leaves the mod folder and no override leaves its folder. The unpacked size
is shown and limited to the free space. A list that cannot be read creates nothing.

## Not in this design

Publishing to the Nexus site: it needs their account and rules. Mods inside a list: it would
redistribute the work of others. Signed lists: a list only names files of installed sources.

## Accepted when

- Exporting, importing into an empty application and mounting gives a game folder identical byte for
  byte, with a FOMOD, a chosen layout, a package that becomes two mods and a fake plugin installer,
  without the plugins that installed them.
- Importing into the same game changes no file, order or plugin order of the other profiles.
- Every row of the export table, each of the four import paths, and the application killed at each
  step and resumed.
- Two groups with the same name in different steps.
- Items arriving out of order with another profile open end in the order of the list; with the profile
  reordered meanwhile, what the user moved stays. Two lists waiting for the same package.
- A mod installed in one profile is not in the others, even after Refresh. Both answers of Remove Mod,
  and the refusal while mounted. A folder placed by hand enters only the open profile. Saving a profile
  keeps the recipe of a mod it does not list. The upgrade deletes no file.
- Two profiles with different plugin orders mounted in turn, with `plugins.txt` changed from outside in
  between.
- Recognise files with one answer, several, none, and the source offline.
- Hostile lists: a path that escapes, a huge zip, broken JSON, a newer format.
- A disabled mod leaves no trace in the file, and neither does an absolute path or a user name.
- A manifest with every row of the collections table, in the published format, gives the expected
  profile, and so does one with a cycle of rules.
- Pictures of both windows, of Remove Mod with other profiles, and of DOWNLOADS with a list half done.
- `eng/ci.sh` passes for each delivery.
