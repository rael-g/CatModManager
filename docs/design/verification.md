# Verification

What has to pass before a branch reaches `main`, with nobody looking at a screen.

## The command

`eng/ci.sh` runs every check below and exits `0` only when all of them pass. It runs on Linux in the
distrobox `dev`, which `eng/setup-dev.sh` prepares: idempotent, it installs what is missing and the
git hooks. Called from outside a container, `eng/ci.sh`, `eng/check.sh` and `eng/visual.sh` enter `dev`
by themselves. Independent checks run at the same time. At the end it prints one line per check with its
result and duration, and the output of the ones that failed.

`eng/check.sh` is the subset for every commit: build, and the tests that touch no disk.

No check reads or writes the data of the person running it. `CMM_DATA_HOME`, `HOME` and `TMPDIR`
point inside a temporary directory, removed at the end. No check needs the network.

The hosted CI keeps running the build and the tests on Windows.

## Tests

Every test passes, on every run. There is no list of known failures: a test that fails is fixed, and
one that fails at random is fixed at its cause, never retried.

Scanner tests do not depend on what is installed on the machine that runs them.

## Pictures of the screens

A test draws each screen without a window and compares it with a reference kept in
`tests/CatModManager.Tests/Visual/references/`.

- **Screens:** the main window with each workspace tab (MODS, OVERRIDES), the main window with each
  inspector tab (INFO, FILES, TOOLS, LOG), the main window with no game, and the game settings window.
- **Content** is fixed and written through the services that persist it (games, profiles, tools) and
  the mods folder, then opened by the application as it would open the user's. It has a mod in two
  groups, a disabled mod, a pinned mod, two mods that dispute a file, a capture folder with files, a
  game tool and a global one. Nothing drawn depends on the date, the path of the temporary directory,
  the version or the machine.
- **Fonts** come from the packages the application ships, or from the packages `eng/setup-dev.sh`
  installs.
- **Comparison:** a pixel differs when a channel is more than 8 away. The check fails when more than
  0.05% of the pixels differ, or when the size does. It then writes the picture and the difference to
  `artifacts/visual/` and names them.
- `eng/visual.sh --update` rewrites the references. A commit that changes a reference is a change of
  what the user sees, and its design says so.
- These tests carry the trait `Category=Visual` and run only where the fonts are known, so the hosted
  CI leaves them out.

## The whole cycle

A test over the application's own services and real files, with a fake game in a temporary directory:

1. record every file of the game folder: path, content, and modification time;
2. install a mod from an archive and another from a folder, the two disputing one file;
3. mount: the game folder shows the winner's file, and the originals the mods do not touch;
4. change the order and mount again: the other mod wins;
5. while mounted, write a new file, change an original and change a mod's file, as a game would;
6. unmount: the game folder is what step 1 recorded, except what the user chose to leave there, and
   what was captured is in the capture folder;
7. the same with a process that dies while mounted, and a second start that recovers.

## The real application

The built application starts as a process under a virtual display with an empty data directory, and
again with the content used for the pictures. Each time: its window appears, it is asked to close the
way a window manager asks, the process exits with `0`, and `cmm.log` has no line of level error.

## Rules of the repository

- Tests check the structure of the code, as the existing ones do.
- The `commit-msg` hook refuses a message with more than one line, one that is not a Conventional
  Commit, one with an em dash, and one with `Co-Authored-By`. A merge commit may have a body, and its
  subject follows the same form (`merge: ...`), since the changelog is made of them; the messages git
  writes by itself for a merge or a revert are refused. Amending a merge that has a body is refused
  too: it is made again.
- The `pre-commit` hook refuses an em dash in a line being added, except while concluding a merge,
  whose lines were already committed.

The hooks keep what Git LFS installed.

## Accepted when

- `eng/ci.sh` exits `0` in ten runs in a row on `main`.
- Changing a margin of one screen, breaking the restore of one file on unmount, and throwing while the
  main window opens each make it fail, naming the check.
- The hooks refuse one example of each case above.
