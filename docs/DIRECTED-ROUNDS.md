# Neutral round-director extension (phase 1 candidate)

`SprocketExpedition.Core.Directing.IRoundDirector` accepts managed run/context data
and asynchronously returns a `DirectedRound` or null. A separately loaded provider
registers itself through `RoundDirectorRegistry`. No provider is included in this
project, its verification script, or its distribution. Without registration the
normal New Game UI and version-7 runs retain their existing behavior.

Version 8 accepts one to five cards, repeated risks, all pinned pool eras and
zero enemies. It pins the complete normalized cards, placements, allies, rewards,
boss identity/character and narrative text. Structure, pinned content identities
and hashes are checked on restore; generation is never replayed for v8 plans.
Completed attempts retain all their offered cards, chosen design/ammunition,
available combat evidence and notes. Unknown measurements remain unavailable.

Providers run on a worker task, with a bounded timeout even if they ignore
cancellation or block before returning a Task. Preparation starts on run creation
and after a completed round; the cards await the task asynchronously. Exceptions
produce v7-generated cards normalized and pinned as version 8. A missing provider
can still continue an existing v8 run through the same fallback. Retry and reload
reuse committed cards. No network code, provider credentials or model-specific
logic belongs in Expedition itself.

The directed pool reads community, reserve, Dangerous, local faction and stock
designs at their own native dates. Existing date/part readability checks still
apply. Only directed preparation disables the name deduplication, stationary-gun
filter and synthetic spreading into later eras. The technical limit includes one
player hull plus all enemies and directed allies. The model context includes the
v7 fleet ceiling, exact player price, affordable ally count and available support
designs. Empty or omitted `allies` receives the normal `RewardRules.Fleet` roster:
own frozen-blueprint copies (`blueprintId:"$player"`) and the same optional pinned
lend-lease/captured reinforcement as v7. `alliesMode:"none"` deliberately chooses
solo and is logged. A nonempty allied roster retains the provider's choice.
Automatic rosters are recomputed against the actual price when prefetched cards
are pinned, then saved with the plan. The friendly cap is eight including player.

The existing SetupGame placement hook consumes only this data. It may duplicate
scene-owned marker objects to the supported maximum of 128; it never teleports a
built vehicle. Directed candidates reuse the nine-sample terrain, water bounds,
map bounds and collider checks. A 25m radial search finds the nearest sampled safe
candidate with 50m spacing. Exhausting its bounded probes aborts the native setup
with a completed Task and a technical failure, preserving the checkpoint. There
is no unvalidated native-marker fallback in directed mode. A zero-enemy card
resolves as a trivial victory without loading a battle scene.

Boss copies use one separately owned native UnitDefinition with a distinct name,
so the existing unique-name boss controller can identify one hull while identical
escorts remain ordinary tanks. PlayerCommand and the shared UI Kit source are
unchanged; the set of Harmony targets is unchanged. Native marker expansion,
boss duplication and live combat have not been tested in game.
