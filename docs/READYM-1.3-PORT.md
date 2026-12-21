# ReadyM 1.3.0 · Seamless Co-op v0.4.0

The [single-process preview](../red-diamond/README.md) uses the SDK’s [dimension API](https://docs.ready.mp/oblivion-mp/docs/Modding/Concepts/dimensions). Each campaign maps to a persistent, seeded, all-area dimension. The server checks the authenticated member, assigned dimension, current area and body scope before applying the room’s saved actor. A distinct visit ticket gates UI polling. A separate creation ticket binds a completed menu to its triggering visit.

The [native save model](https://docs.ready.mp/oblivion-mp/docs/joining-and-saving) is account-wide. Room records supplement the native character save. The server saves a room before allowing departure. Its character codec checks the applied record and rejects unsupported references. A disconnected body can disappear before the last capture, so the coordinator also retains the last valid snapshot. Quest data is partitioned by room and ReadyM account. The installation expects the reviewed thirteen game masters followed by the stage ESP in slot 0D. Another load order is unsupported.

Use the single-process installer for this mode. The earlier design below remains available for independent host processes.

---

# ReadyM 1.3.0 · Story Co-op v0.3.0

For installation and controls, follow the [Story Co-op guide](../red-diamond/README.md). Use a new standalone installation. Keep the campaign servers, dimension experiment and RP host separate.

## Isolation boundary

- **Lobby.** ReadyM on `127.0.0.1:9071` owns the room catalog and access checks. The server returns the room’s connection details only to authorized members. A new private guest needs an invitation. Preserve the generated lobby data when backing up.
- **Story server.** Each save has its own working directory and process. The lobby assigns a slot from 0 to 23 and the story server uses port `19100 + slot`. Clients exit the game, restart ReadyM and use Direct Connect for the second connection. No automatic in-game transfer is assumed.
- **Character and quest state.** Each room uses ReadyM’s own `saves` directory and a room-local `coop-quest-sync-state.json`. Running the quest mod in the lobby would share stages across rooms. The story template enables `NativeCampaign` and `AutoSync` and disables the separate quest administration webpage.
- **Client content.** The build checks the stock archive, both quest plugins and the prison-start save. In the fresh template it preserves the stock start save and installs the prison start under `modloader/@APPDATA/Mods/OblivionMp/world.sav`. The UI add-on requests the game’s own opening movie and audio. The user can skip with **Enter** after one second. Missing or stalled playback falls back to the native creator.

## Synchronization limits

The server uses the ESP handshake and inventory tokens to observe and propagate shared stages. The first visit to an untouched prison uses the race and appearance creator. Later arrivals can use the sewer checkpoint and character menus. The tutorial gates party catch-up. During catch-up and rejoin, the replay policy allows absolute faction rank assignment and suppresses additional item, status, combat, teleport and cutscene effects. Live progression remains distinct. No extra dialogue reward copies or quest item copies are synthesized by the native campaign policy.

The safeguards still need real clients. Verify a new game, a mid-intro reconnect, late arrival after the sewer exit, one live reward followed by restart and rejoin, and two separate worlds with identical account IDs. Confirm the ESP handshake, stock NPC behavior, audio, intro timing and return of player control. A successful server launch cannot prove these behaviors.

## Earlier single-campaign compatibility work

This branch ports the original MIT-licensed single-campaign quest-sync mod to 1.3.0. It changes SDK/Chat package and manifest versions, accepts dimension-aware joins/leaves, and gives hidden actor and shop cell lookups explicit main-dimension identity. Existing upstream game assets and generated quest/actor data are not modified.

**Keep this out of the campaign lobby build.** The original port shares quest progress, dialogue, rewards and sleep throughout a server. It supplies no per-dimension character save isolation. Compilation is not evidence of native behavior.

Use .NET 10 to build the client and server projects. Before native game approval, use a fresh dedicated unlisted server with only the supported 1.3 stock mods and this candidate. Run a two-player fresh start, shared stages, late join, no duplicate quest effects, revive, dialogue and save/rejoin checkout. Check 1.3's stock NPC spawn/schedule behavior does not double-create or displace NPCs. Real play is still unverified.
