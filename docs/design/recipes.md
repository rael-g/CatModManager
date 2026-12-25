# Recipes

A recipe recreates a profile somewhere else: the same mods, in the same order, installed the same way.

- **A mod belongs to the game.** Every profile shows every mod of the game. Only a capture folder
  belongs to one profile.
- **A profile** says which mods are enabled and in what order, and nothing more about them.
- **Each mod** keeps the data of its own install.
- **A recipe is generated when it is exported**, from the enabled mods of the open profile and the
  install data of each. The application stores no recipe, neither exported nor imported.

## 1. Install data

Recorded at the end of every install that succeeds:

- **the package:** file name, size, SHA-256 and MD5, computed in one read. SHA-256 decides whether two
  packages are the same when both sides have it, otherwise MD5 does;
- **the origin**, when it came from a download: source id and reference;
- **the result:** the files copied from package to mod folder, in order, after every
  `IPostInstallStage`. One source may go to several places, and a later file overwrites an earlier one;
- **the choices**, in the format of the installer that made them, and its name. The application stores
  and returns them without reading them;
- **the time** of the install.

With the same package the result is repeated without the installer or the plugin that made it. Uninstalling
deletes the data; a failed or cancelled install records nothing; a mod installed from a folder has no
package. `updating-mods.md` says what an update and a join do to it. No absolute path is recorded.

The application owns the origin. The Nexus plugin asks for it, and `nexus.db` is adopted once and only read.

FOMOD choices name step, group and option by position, with the names to verify. When they disagree, the
only item with that name is the one meant; with none or several the choice does not match.

Mods installed before this version get the origin the Nexus plugin knows, and the hashes when the package
is still in the downloads folder.

## 2. The mount point of a mod

The game remembers the mount point each mod was installed to, and a profile that says nothing else uses it.
A profile may choose another, which changes neither the game nor the other profiles. On upgrade the oldest
profile that has the mod decides, and no profile changes where it already puts a mod it has.

Remove Mod uninstalls from the game, and its confirmation names the other profiles where the mod is enabled.

## 3. Data of a plugin per profile, and the plugin order

A plugin can store data per profile in the application. It is copied when the profile is duplicated,
deleted with it, and exported in a recipe. Before either, the plugin is asked to bring it up to date. For a
recipe it is also given the enabled mods and may leave part of its data out. The data of a plugin that is not
loaded stays out of the recipe, and the window says so.

The order and state of `.esp`, `.esm` and `.esl` files belong to the profile. `plugins.txt` belongs to the
profile mounted last. BethesdaTools:

- before a mount, reads the file back into the profile that owns it, then writes the order of the one
  being mounted;
- the first time, gives the order in the file to every profile that has none;
- saves every change at once. There is no Save button;
- never loses an order to a missing, unreadable or emptied file;
- keeps the place and state of a stored name whose file is not installed, without writing it;
- puts in a recipe only names an enabled mod brings, or that are in the game folder and no mod brings;
- never removes or changes a name in the file that is in the Data folder and comes from no mod.

## 4. Export

Profile > Export Recipe writes a `.cmmrecipe`: a zip with `recipe.json` and, when the user chose to include
overrides, `files/`. `recipe.json` holds the format number, the game, each enabled mod in order (name, version,
groups, pinned, mount point, install data without its time), the mount points used and the plugin data of the profile. A
mount point inside the game folder is written relative to it; of any other only the name is. It holds no
mod, no absolute path, and so no user name or folder of this machine, and no trace of a disabled mod. Names
are written as they are. What cannot be written without a path is left out, and the window says so.
Overrides go as they are, and the window says that they may name folders of this machine.

The window names the mods in each state:

| State | On the other side |
|---|---|
| Complete | downloads and installs by itself |
| No origin | the user points at the file, the hash confirms it, and it installs by itself |
| No result | downloads by itself, and the user answers the installer |
| Neither | name and version, for the user to look for |

A mod made of several packages is in the worst state among them. The window also names:

- mods changed by hand, with the files added, missing or modified since the install: a recipe repeats the
  install, not the edit;
- downloads this profile still waits for, and enabled mods with no finished install, which are left out;
- the overrides by folder with their size, unticked, and that INIs outside the game folder are not included.

**Recognise files** asks the sources for the packages without origin, by MD5, only when clicked. Only the
hash is sent. With several answers the one with the same file name is used; with none equal, none is. A
source that cannot be reached is reported and changes nothing. The origin found is kept with the mod.

## 5. Import

Profile > Import Recipe, or a file a plugin reads as one. It creates a profile and enables the mods
in it, in order. It changes no other profile. The game is the same when its definition is, or without one
when the executable name is, or the Nexus domain for a list that names only that; another game is refused. A mount point is recognised by its path in the game, and
one outside the game by its name, with the folder shown so that it can be
changed. Another folder is another mount point: those the game has stay as they are.

Before anything is created the window shows: mods the game has, to download and to look for; optional mods,
unticked; mount points to create, and those whose folder the user must choose; missing plugins; overrides;
and what the recipe asks for that CMM does not do. Executables and libraries among the overrides are named
and need a confirmation of their own. Data of a missing plugin is stored, and is there when it appears.
While Import cannot be clicked, a line above it says everything that is missing for it.

Until its profile is whole an import can be undone, and one that fails or is killed before that is: its profile,
its capture folders and the mount points it added are gone, and the game is as it was. A mount point another
profile or mod came to use stays. Once the profile is whole the window never imports a second time, whatever
fails after it.

Each mod takes the first of these that applies:

1. **The game has it:** it is enabled, and keeps the groups it has, which are the game's. It is the same mod when package and result are the same. When one
   side has no hash, the same origin is the same package. When one side has no result, the package is enough; when neither has a package, name and version are. The window
   says when either was the reason.
2. **The package is in the downloads folder**, by hash: it is installed from there.
3. **It has an origin whose source is installed:** it is queued.
4. **Otherwise** an item in DOWNLOADS asks for the file.

Another version, or the same with another result, is installed beside. When the name is taken in the game,
the new mod gets its version in the name, or a number.

**What is missing is a download and nothing else.** The item knows the install data, the profile to enable the
mod in, and which mod or item comes before it. When the package arrives the mod is installed and enabled in
that profile, even with another one open, after the nearest earlier one already installed, or first when
there is none. When what came before is removed, the item points at what came before that. Items are kept
like any download, so closing the application loses nothing.

- With the expected hash the result is repeated. With no result the choices are used if all of them match.
  Otherwise the installer waits behind a button on the item, with what matched selected.
- A file gone from its origin becomes "point at the file".
- Two items waiting for one package download it once.
- A mod made of several packages is one item for each. Nothing of it is installed until all have arrived and
  every question is answered: no half made mod is ever in the game.
- An import deletes no mod of the game, whatever is removed or cancelled.
- Removing an item gives up on that mod. Deleting the profile cancels its items, except a package another
  profile waits for.

## 6. Collections

A collection is a file that says how to recreate a profile, as a `.cmmrecipe` is. The SDK lets a plugin read
such a file: it gets the extracted folder and an empty work folder, and gives back a recipe and its local
files, held to the same rules as a recipe from a stranger. Import Recipe takes those files too, however the
user got them. A download that is one opens the import window instead of installing as a mod. That takes the
place of `Expands` in `downloads.md`.

The account stays in `CmmPlugin.NexusMods`, which answers a collection link with the file to download.
`CmmPlugin.NexusCollections` uses neither the account nor the network, and only translates the manifest:

| In the manifest | In the recipe |
|---|---|
| Nexus file, with MD5 and size | origin and package |
| FOMOD choices by step, group and position | choices |
| file list with a hash for each | result, matched by content when extracted |
| "before" and "after" rules | the order; without a rule or in a cycle, that of the manifest |
| phases | nothing |
| optional | optional |
| mod bundled in the collection, as a folder | a local file packed from it, installed from there |
| instructions of a mod | shown with it |
| instructions of the collection | shown first in the import window |
| page or manual instruction | point at the file, with the text and a link that opens on click |
| plugin order | the BethesdaTools data |
| LOOT rules, INI tweaks, tools, binary patches, file overrides, mod types, rules other than of order, any part not known | not applied, and the window says which and for what mods |

## 7. Trust

A recipe comes from a stranger. Nothing is downloaded from an address found in one, only by reference to an
installed source. No file leaves the mod folder and no override leaves its folder. The unpacked size is shown
and limited to the free space. A recipe that cannot be read, or of a newer format, creates nothing.

## Accepted when

- Exporting, importing into an empty application and mounting gives a game folder identical byte for byte,
  with a FOMOD, a chosen layout, a package that becomes two mods, a mod made of two packages and a fake
  plugin installer, without the plugins that installed them.
- Exporting and importing in the same game installs nothing, also with mods that have no result or no
  package, and the other profiles mount the same as before.
- A mod installed outside the default mount point and enabled in another profile goes to the right place.
- Items arriving out of order, with another profile open, with the profile reordered, with the earlier mod
  removed; two profiles waiting for one package; the profile deleted; the application killed at each step.
- Every row of the tables and each of the four import paths. Two groups with the same name in different steps.
- Two profiles with different plugin orders mounted in turn, with `plugins.txt` changed from outside, and a
  plugin in the Data folder that no mod brings.
- Recognise files with one answer, several, none, and the source offline.
- Hostile recipes: a path that escapes, a huge zip, broken JSON, a newer format.
- No absolute path and no disabled mod in the file, and a mod named like the user keeps its name and data.
- A manifest in the published format with every row of the table, and one with a cycle of rules.
- Pictures of both windows, of Remove Mod, and of DOWNLOADS with an import half done.
- `eng/ci.sh` passes for each delivery.
