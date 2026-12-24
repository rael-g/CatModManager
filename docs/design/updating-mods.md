# Updating mods

An update leaves the mod as a clean install of the new version would, plus what the user put there.
Today the new version is copied over the old one and what it no longer brings stays, and is deployed.

## Which install is an update

- One that names the folder to update, such as Reinstall or an update from a download source, updates
  it without asking.
- One that only has the name of a mod in the open list asks: **Update**, **Join**, **Install beside**
  or **Cancel**. The question names the mod, its version and the package that arrived.
- Importing a recipe never updates and never asks.

## Update

Once every file of the new version is copied, the files that the previous version installed and the
new one did not are deleted, and the folders this empties. A failed or cancelled update deletes nothing.

These are never deleted:

- a file no install data mentions, which is what the user or a tool added;
- a file whose size or time is not what its install left. The log names each one kept;
- anything of a mod whose install data has no result, as those installed before this version. The log says that
  leftovers may remain.

A file the new version also brings is replaced, edited or not, and the log names each edited one. Names are
compared as the game sees them, ignoring case: only the new spelling stays. No deletion leaves the mod folder.

## Join

The package is copied over the mod and nothing is deleted. The mod keeps the install data of each
package, in order, and repeating them in order gives the same mod. Its name, version and origin stay those of the
first.

Updating a joined mod replaces the data of all its packages, since what was joined was made for the version that
leaves. It asks first, naming the packages to join again, even when the folder was named.

## What the install data needs

- The result is recorded by file: a folder that was moved is recorded as the files it held.
- The time of the install, and the size and time of each file as it left them.
- Several packages for one mod, in order. Export, import and the comparison of two mods use all of them.

## Accepted when

- An update that drops, renames, moves and changes the case of files gives the folder a clean install
  gives, plus a file added by hand and a file edited by hand.
- A failed and a cancelled update delete nothing. A mod without a result loses nothing.
- Each answer of the question; two installs of the same name in a row; an install that names its folder
  does not ask.
- A joined mod is repeated from its install data byte for byte; updating it asks and names what leaves.
- A picture of each question.
- `eng/ci.sh` passes.
