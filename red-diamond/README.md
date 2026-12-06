# Red Diamond Presents: OBMP Co-op

A dedicated Oblivion: Remastered co-op server project based on Dashrendar2507's MIT-licensed Co-op Quest Sync (upstream commit `3af2532810ab4b38015226d4c0cf44c18a81fd95`). The upstream license, source and Git history are retained. This work lives apart from Red Diamond RP.

**Status: first playable-lobby candidate, not a full co-op release.** A black splash with a temporary diamond crest opens into a campaign list. Create a campaign, resume a saved campaign, or join an available party. The preview does not connect to Oblivion. The ReadyM 1.3.0 mod uses named persistent dimensions for the full world, but game-side behavior is not yet verified.

## Browser preview
From this folder, run `node preview.mjs` (Node 20+), then open http://localhost:8098. Create two campaigns, leave each, restart the process, and resume one. The preview saves the campaign catalog locally; no Oblivion saves or accounts are used. `node test-preview.mjs` runs the automated preview tests.

## Native candidate
Run `./package.sh` using .NET 10 to produce `dist/mods/RedDiamond.Coop`. Test only in a **new, unlisted, non-forwarded** ReadyM 1.3.0 host with a fresh save and separate port. Do not install it on any Red Diamond RP host, migrate a world save, or include the upstream 1.2 mod in the mod list. To explicitly enable campaign world transitions on the dedicated test host, create an empty marker file at `data/red-diamond-coop/isolated-test-only` relative to the server working directory. The mod is inert server-side without it. Use the standard ReadyM 1.3.0 seed loader for native NPC/world content. Alt+L toggles the lobby; Tab, arrows and Enter are supported in the page. ReadyM 1.3 has no supported API to summon the mouse cursor for a CEF page, so mouse behavior is a native test, not a promise.

A campaign ID has a stable name `rd-coop-<uuid>` and a separate ReadyM world instance. The catalog is atomically replaced on changes. Empty parties stay saved. There is no delete or overwrite control. The prototype lists test rooms to connected testers; private invitations, durable membership for guests, and production hosting policies are not implemented. Replace `web/crest.svg` with approved Red Diamond logo artwork for release.

## Quest-sync port and release gates

The parent mod assumes one campaign per process. Its quest store, party commands, return positions, token fan-out, stage effects, gate state, wake/clock behavior, dialogue, and admin operations must be scoped. Do not interpret ReadyM world dimensions as proof that stock character saves (inventory, quest tokens, level, location, effects) are keyed by room. Do not run the upstream 1.2 server or UE4SS install bootstrap on 1.3 as a compatibility shortcut.

- Room UUID owns shared state. For per-player state the key is (room UUID, ReadyM account ID), never the temporary connection ID or username. Use a stable serialization version and atomic saves. Do not import old global quest state by default.
- Only read or fan out quest changes after the actual area resolves to the player's selected dimension. Recheck the source and every recipient at apply time; invalidate queued work when anyone changes rooms. No lobby effects. A scoped save cannot be reached by guessing an ID.
- Port the 1.2 token/stage bridge selectively or replace with tested supported 1.3 events. Test idempotent rewards and whether the game independently executes completion scripts. Turn off unported server-wide changes (including admin and fast travel) until scoped. If the actual game clock remains global, disable accelerated wait rather than affecting another room.
- Native acceptance: two campaigns on one relay, two players together in A and a third in B. Advance the same quest and loot the same chest in A. B must see neither change. Make a new character in B using the same account and ensure A's quest stages, tokens, inventory, perks and position don't carry over. Test an interrupted transfer, full room, two distinct names, quest reward retries, restart while rooms are empty, rejoin caught-up and late join. Compare NPC/door/chest state on both sides. Prove overlay input release on arrival and Alt+L return.
- Only after both world and character/quest isolation pass should the build be called a full co-op save. No live publishing or deployment was performed.
