# Only what was added can be captured

After a session, CMM asks about the files that turned up in the game folder. A file that was already
there before the mount is not one of them, whoever changed it and however: a platform update that
replaced it, or the game writing its own settings.

## Behaviour

- Before anything is deployed, CMM records the names of the files in each mount point. Names only:
  nothing is opened, hashed or compared.
- After the unmount, a file whose name was recorded stays where it is. It is not put up for review,
  and no recorded decision applies to it, so a folder rule of Capture cannot take it out of the game.
- A file whose name was not recorded is an addition. It goes through the recorded decisions and the
  review as before, including when a platform update added it.
- What an earlier session left unanswered is asked again, although its name was there at this mount.
- The warning about game files replaced during the session does not change.
- CMM does not try to tell a file changed in place from one replaced.

## Details

- The names are taken once the plan is made and before the first mount point is deployed, for every
  mount point of the deployment. What CMM itself has deployed there, and its working folders, are
  left out.
- They are compared the way the rest of the mount code compares paths (`HardlinkDriver.PathComparer`).
- They are kept with the mount in the database, so a session that crashed is reviewed by the same
  rule, and they go away with it.
- A mount with no recorded names, made by an earlier version or whose record could not be written,
  is surveyed as before, and the log says so.
- The migration only adds. An existing database keeps everything it holds.

## Whose capture folder it is

A capture folder belongs to one profile, by the profile's id, and so does a mount. Both are recorded,
so renaming a profile, or two profiles with the same name, confuses nothing.

A profile keeps the folder it has for a mount point, whatever its name. A new one takes the profile's
name, and gains a number when that name belongs to another profile, of any game, or already exists on
disk. Names that differ only in case are the same name.

What earlier versions recorded has no owner. On upgrade the folder goes to the profile that lists it,
when only one does. Otherwise the first profile to need it decides, by its list and then by its name,
and the answer is recorded. A mount recorded without an id is matched by name.

## Accepted when

Tests over real files show, for a normal unmount and for one recovered after a crash:

- with a Capture rule over the folder, an original replaced by another file and an original rewritten
  in place both stay in the game with their new content, and are not in the review;
- under the same rule, a new file is captured; without a rule, it is asked about;
- a file left unanswered is asked about again after the next session;
- with two nested mount points, an original of the inner one stays out of the review of both;
- a mount with no recorded names is surveyed as before.

The test of the folder rule fails before the change. In the whole cycle, `game.ini` changed by the
game needs no decision. Recording the names of 50,000 files costs less than a second of processor
time.
`eng/ci.sh` passes.
