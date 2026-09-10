# Design principles

Rules the application is held to. They are about what the user is allowed to do, not about how the
code is arranged.

## The manual path is the real path

**Every answer the app discovers on its own, the user must be able to state directly.**

Detection is a convenience layered on top of a path that already works without it. When the game
lives somewhere we never thought of — GOG, Heroic, Lutris, a Wine prefix built by hand, a copy on an
external drive — the app is not allowed to become unusable. It is allowed to stop guessing.

This is one rule with four consequences:

- **Discovery is never the only way in.** A detected value has a field the user can fill instead. If
  writing that field is impossible, the feature is not finished.
- **Discovery is visible.** What was found and where it came from is shown, not merely acted on. A
  path chosen silently is a path that cannot be argued with.
- **A user's answer wins.** It is not a hint to be re-checked against the guess, and it is not
  overwritten the next time detection runs.
- **Failing to detect degrades to manual, never to a dead end.** "Could not find it" is a prompt for
  the value, not an error the user can only read.

The test: *if the app only works when it guesses right, it is broken.*

The other half is also true — where we **can** discover something for the user, we should. The
principle is not a preference for manual work. It is a refusal to make automation load-bearing.

## No hidden control flow

Named after Zig's rule, and meant the same way: nothing important should happen at a distance.

For the code, this reads as it does there — no implicit fallbacks that reroute a call, no magic that
makes a value appear from somewhere the reader cannot see.

For the user it is the same rule wearing different clothes. A mount that quietly picks a different
folder, a launch that quietly repairs a config, a detection that quietly replaces the path that was
typed in — each of them is control flow the user cannot see and cannot predict. Do the thing that
was asked, and say what was done.
