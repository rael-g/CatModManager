# Design principles

Rules the application is held to. Mostly about what the user is allowed to do rather than how the
code is arranged — the last two are the exceptions, and they earn their place by being the rules
most often broken with the best intentions.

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

## Detection errs towards showing too much

**Listing something that is not a game is a nuisance. Omitting a game is a failure.**

The two mistakes are not symmetric, and the design is not allowed to treat them as if they were. A
redistributable in the list costs the user one glance. A missing game costs them the belief that the
app supports their setup at all — and they have no way to tell an unsupported game from an
undetected one.

So detection is **permissive by default**, and every filter has to earn its place against that:

- **A game is never dropped for something we failed to find.** Not finding its executable narrows
  what we can offer, and the user fills the field — it does not remove the entry.
- **No filtering by proxy.** Install size, file count, folder shape: these stand in for "is this
  real?" and they are wrong about the small game, not about the large one.
- **A store's own statement is not a proxy.** Excluding what the store itself declares is not a
  game — Steam marking a compatibility tool, a store reporting an app as not installed — is reading
  a fact, not inferring one. It is allowed exactly as far as the declaration reaches, and no
  further.
- **Telling a game from a non-game is not built** until nothing can fall through it. That certainty
  is rarely available, and a filter that is right 99% of the time hides the entry 1% of the time,
  silently.

Prefer the error of simplicity to the error of cleverness. A filter that is missing is a list that is
too long; a filter that is subtly wrong is a bug nobody reports, because the user assumes the answer
is no.

## No hidden control flow

Named after Zig's rule, and meant the same way: nothing important should happen at a distance.

For the code, this reads as it does there — no implicit fallbacks that reroute a call, no magic that
makes a value appear from somewhere the reader cannot see.

For the user it is the same rule wearing different clothes. A mount that quietly picks a different
folder, a launch that quietly repairs a config, a detection that quietly replaces the path that was
typed in — each of them is control flow the user cannot see and cannot predict. Do the thing that
was asked, and say what was done.

## The kit comes first

**A capability is built generic before it has a second user, not after.**

The UI is assembled out of kits: the plugin SDK for contribution points, the theme kit for how
things look, the capability kit for behaviour worth sharing. Everything that draws — ours and a
plugin's alike — is built out of the same ones. There is no such thing as a control the host is
allowed to make differently.

Waiting for the second copy does not work. By the time it appears, the first one has grown a shape
nobody wants to disturb, and the cheapest move is always to write the second one too. That is how a
list gets two reorder implementations, a button two definitions, a file picker thirteen. The
duplication is not the failure; it is the symptom of a generic that was skipped when it was cheap.

- **Search before building.** Before writing something new, look for code that already does it. The
  likely find is not a kit member but a one-off buried in a panel — that is the same discovery, and
  the work is to lift it into the kit, then use it.
- **A second copy is not a fork in the road.** Needing a variant is a reason to widen the generic,
  not to write a rival. If it genuinely cannot be widened, the two are different things and must be
  named differently — a shared name over diverged behaviour is worse than either.
- **The host eats its own cooking.** A capability only plugins use is untested by the people who own
  it and drifts out from under them. If ours is the one place that bypasses the contract, the
  contract is wrong.
- **One definition, asked for by name.** The same look written twice — once in XAML, once as
  properties assigned in code — has already parted; it is only a question of when someone notices.

The test: *when the next feature needs this, will it find it, or reinvent it?*

## A comment is the last resort

**Almost every comment that exists could be replaced by no comment at all.** Start from there.

The code is the only description of the code that cannot be wrong. It is checked by the compiler,
rewritten by every refactor, and read by everyone. A comment is checked by nobody. It is written
once, in good faith, and from that moment it can only drift — and nobody deletes a line they did not
write, in case it mattered to someone.

So a comment is not a neutral addition. It is a claim that will outlive whatever made it true.

**A comment usually means the code is badly written.** That is the first thing to suspect when the
urge to write one arrives. A name that does not say what it holds, a function doing three things, a
condition nobody can read at a glance — the comment is a patch over the real defect, and it makes
the defect permanent by making it tolerable.

The order, and it is an order, not a menu:

1. **Write nothing.** The default.
2. **Fix the code.** If something needs explaining, that is the finding. Rename it, split it, spell
   the condition out. The explanation stops being necessary.
3. **Write the comment.** Only once the first two are genuinely unavailable, and only for what the
   code cannot express: a trap in someone else's behaviour, an ordering that looks arbitrary and is
   not, a third-party bug worked around — with a link.

What a comment may never carry: history ("this used to be"), context that lives outside the file,
state (counts, dates, TODOs), a description of what the code plainly does, or an argument for a
decision. History belongs to git; justification belongs to a commit message.

`<summary>` is the exception, and is wanted in quantity — it is the contract the IDE shows on hover.
Which is exactly why it is not the hiding place for anything banned above. The test: *does the
caller, hovering over this name, need this?* They need what goes in, what comes out, what throws,
and what breaks if used wrong.

The test for everything else: *will this still be true after the next refactor?* If the honest answer
is "probably", it is already a liability.
