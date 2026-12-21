# Oblivion CO-OP · Presented by Red Diamond RP

**Seamless Co-op v0.4.0** runs the lobby and campaign worlds in one ReadyM 1.3.0 process. Connect once, create or select a room, and the game loads its persistent dimension. Use **Alt+L** to return to the room controls. This is a local Windows test build.

## Install and play

Use PowerShell 7.2+, .NET 10, Node.js 20+, the ReadyM 1.3.0 Windows server archive and a local SDK feed. Run the following command from `red-diamond` with your own paths. Pick a fresh destination. Keep 0.3.0, RP and any existing saves separate.

```powershell
pwsh -File .\story\Install-Seamless.ps1 -StockArchive "C:\ReadyM\oblivion-server-win64-1.3.0.zip" -SdkFeed "C:\ReadyM\sdk-packages" -Destination "C:\Games\Red Diamond Seamless Co-op"
```

1. Run **Start Seamless Co-op.cmd** and keep it open. In ReadyM use **Direct Connect** to `127.0.0.1:9072` with `Server.Password` from the new folder’s `config.json`.
2. Select **Continue** on the title screen. Create a public or private room for two to four players, join a public room, or select a saved room. A private guest needs the owner's invitation the first time. An existing member can enter the room ID.
3. The lobby closes automatically after the destination body and quest plug-in are ready. Stay in the game during the world load. A new party starts in the Imperial Prison. The film uses the installed game assets. Enter skips it after one second of playback. A late entrant may begin at the sewer checkpoint.
4. **Alt+L** shows the room ID, invite code for its owner, camp and journal. To change worlds, choose **Back to lobby** when out of combat, then select the other room. If saving fails, keep the game open and check the server log before trying again.
5. To stop hosting, leave the room first, press **Ctrl+C** in the server window and wait for the save to finish. Back up `saves` and `data` together. The installation is unlisted and password protected. Public means visible within the lobby. Keep port forwarding disabled for this test.

### What belongs to a room

- Each stable room ID maps to one [persistent ReadyM dimension](https://docs.ready.mp/oblivion-mp/docs/Modding/Concepts/dimensions) covering all areas. ReadyM writes it under `saves/dimensions/rd-coop-<id>`. The main dimension is the lobby.
- ReadyM [keeps one native character per account](https://docs.ready.mp/oblivion-mp/docs/joining-and-saving). This build stores additional character records by room and account in `data/red-diamond-coop/room-characters`. It restores identity, appearance, equipment, inventory and progression through the SDK after the server confirms the destination body. It keeps a separate starting character for new worlds.
- The quest ESP supplies stage markers. `room-quests` holds personal and shared progress per room. The admission sequence waits for the local prison state and keeps past stage rewards suppressed during replay. The shared dialogue extension and the older server-wide party services are excluded.
- Use disposable characters. The full client journey still needs in-game testing. In particular, check the cinematic, creator, prison ambush, item and appearance restoration, late quest items and two-player quest sync. Dynamic items with no stable form ID can block saving. Custom spells, custom classes, perks and complete native script state have no verified round trip. A crash can lose recent changes since the last save.
- No automatic conversion from 0.3.0. Use the older installation to play those worlds. Never combine the two server folders or load the standalone quest mod on this host.

### Verification

The Windows packaging script runs the linked tests for the room list, room changes, character snapshots, quest stages and intro callbacks. The headless browser test is `node test-lobby.mjs` with Playwright and Edge available. The separate Lua test exercises the movie handoff. These tests use simulated clients.

For an in-game check, create a private A and public B with the same account. Give the two characters visibly different appearances and equipment. Move a loose object in A, loot a chest and advance a quest. In B confirm the object, chest, inventory and quest progress are independent. Return to A, then repeat after host restart. Have a second account join A while B is occupied and check both players’ journals. Verify the second account cannot join A by ID before invitation.

---

## Earlier two-connection preview

**Story Co-op v0.3.0 · ReadyM 1.3.0 · local Windows preview**

Each campaign has a separate ReadyM process and directory for its world, characters and shared quests. You choose the room in the lobby, then connect to its server through ReadyM. **The switch requires exiting the game and restarting ReadyM.** Keep the host console running throughout.

This preview uses loopback addresses on the host PC. The lobby and rooms are unlisted. ReadyM may still listen on other network interfaces. A public room appears in this lobby. Creating one does not publish a server to the internet. Keep port forwarding off and use disposable characters until the native multiplayer checks below pass.

## Install once

Use PowerShell 7.2 or later, the .NET 10 SDK, Node.js 20 or later, a local ReadyM 1.3.0 SDK package feed and the matching stock Windows server ZIP. To play, use the ReadyM Launcher and your installed copy of Oblivion Remastered. Start in the repository’s `red-diamond` directory. Replace the example paths with your own.

```powershell
pwsh -File .\story\Install-Story.ps1 `
  -StockArchive "C:\ReadyM\oblivion-server-win64-1.3.0.zip" `
  -SdkFeed "C:\ReadyM\sdk-packages-130" `
  -Destination "C:\Games\Red Diamond Story Co-op"
```

Choose an **absolute destination that does not exist yet**. Keep it outside the game, RP, the old co-op lobby and any live host. The installer builds a fresh lobby and a story template. Leave existing saves, launcher files and `Plugins.txt` alone. For subsequent launches, use the command file below.

## Start or continue

1. In the destination folder, run **Start Story Co-op.cmd**. Leave its console open. Find the lobby password in the generated `Lobby/config.json` under `Server.Password`. Keep this file private.
2. In ReadyM **Direct Connect**, use `127.0.0.1:9071` and the lobby password. Click **Continue** or press **Enter** at the Oblivion CO-OP title screen.
3. Choose **Create a room** to name a new save, choose two to four players and set **Public** or **Private**. For an existing character, use **Continue** under **Your saves** or enter the full room ID under **Continue by room ID**. The same box accepts the owner’s invite code for a first visit to a private room. A room ID alone grants no private access.
4. Wait for **Connect to this room**. Note the room ID, displayed address and password under **Reveal**. The password here belongs to this room. The private invite code only grants lobby membership. The address uses `127.0.0.1` and a port from `19100` through `19123`, assigned as `19100 + slot`.
5. **Exit the game, restart ReadyM and use Direct Connect again** with the room address and password. Allow the room’s client files to load. To switch rooms later, reconnect to the lobby and choose the other save.
6. When finished, exit the game and press **Ctrl+C** in the host console. Wait for shutdown to finish before backing up the entire installation. Preserve the catalog in `Lobby/data/red-diamond-coop` and all of `Rooms` together.

## What happens in a story room

- **New game.** An untouched story starts from the Imperial Prison save. The client requests the opening movie and localized audio from your installed game. Press **Enter** after the first second of playback to skip. If playback is unavailable or times out, the client proceeds to character creation. The native creator handles name, race and appearance. The prison tutorial provides the usual birthsign and class choices.
- **Continue.** Join with the same ReadyM account and room ID. Each room stores its own player saves. A different room starts with its own world and character. An interrupted prison tutorial may resume at the sewer checkpoint because the party shares the intro actors.
- **Joining later.** Once the party has left the sewers, a new player uses the sewer checkpoint and character menus. Shared quest catch-up waits for the tutorial gate. The ESP replay policy suppresses extra historical rewards and cutscenes while restoring shared stages. It still permits absolute faction rank restoration. See the [port notes](../docs/READYM-1.3-PORT.md) for limits.
- **Recovery.** If the room is still starting, use **Check room again**. If the host reports a failure, check the console and resume the existing save. Creating a new room would start a different world.

## Gameplay checks still needed

The real client and multiplayer flow remain unverified. Test the opening with audio, skipping, fallback, native controls, prison escape and sewer checkpoint. Create two different characters on the same account in rooms A and B, restart the host, then return to A and compare appearance, gear, stats, class, birthsign and location. Check that a quest completed in A stays separate from B and a later guest catches up without repeating rewards or scenes.

## Previous dimension lobby · v0.2.4

The following notes describe the earlier dimension-based experiment and its browser preview. Personal camps and the five-stop travel journal belong to that flow. The v0.3.0 story room uses its own server and native save directory. Use the installation instructions above for Story Co-op.

This dedicated co-op lobby builds on [Dashrendar2507’s Co-op Quest Sync](https://github.com/Dashrendar2507/oblivionmp-coop) at `3af2532810ab4b38015226d4c0cf44c18a81fd95`. The fork retains the original history and [MIT license](../LICENSE). Use this folder for co-op development. The upstream single-campaign plugin shares quests across an entire server and must stay disabled on this host.

### Earlier party controls

1. Choose **Create a room** and set a name, a party size of two to four and visibility. Anyone in the lobby can join an open campaign. The owner of a private campaign can share the code shown on its room page.
2. After your character arrives, press **Alt+L** to open the room page. **Set camp here** remembers your position and facing for this character’s ReadyM account in this campaign. Use **Move camp here** to replace it. You must be alive and out of combat.
3. Choose **Back to lobby** and wait for the lobby world to load. Your seat stays reserved during travel. Use **Resume Campaign** to join later, even while the owner is offline.
4. On a visit with a saved camp, choose **Return to camp** once or **Continue here**. Marking a new spot makes it available on the next visit. This bookmark saves a location only. It leaves the game's gear, appearance, stats and quest state alone.
5. **Recent travels** shows the party’s five most recent distinct recognized places, newest first. Outside named areas the game can report the whole province as Cyrodiil. Unmapped interiors add no journal entry.

The splash waits for **Enter** or a click. **Tab** and **Enter** work throughout. **Esc** dismisses the overlay. Reopen it with **Alt+L** to check the server’s current room. If a world load stalls, select **Check campaign**, then reconnect if necessary. Avoid repeating travel commands.

### Lobby-only build and browser preview

Use .NET 10 and Node.js 20 or later. Run these commands in this directory.

- `pwsh -File ./package.ps1` builds the server and client and runs the four offline .NET suites and preview tests. An optional `-SdkFeed <folder>` selects a local ReadyM 1.3.0 NuGet feed. The ZIP in `dist` contains the mod only. The existing Bash build, `./package.sh`, prepares the unpacked folder.
- `node preview.mjs` starts a browser preview at http://127.0.0.1:8098. Camp and journal locations are examples. The preview uses a temporary browser identity cookie and a separate catalog in `.local`.
- `node test-preview.mjs` exercises room access, restart and camp isolation on loopback. `node test-lobby.mjs` adds headless browser and simulated ReadyM overlay tests with Playwright and Chromium. Set `PW_CHANNEL=msedge` to use installed Edge.

For native tests use a new, unlisted ReadyM 1.3.0 server with a separate port, password and empty saves. Keep port forwarding off. Extract the ZIP into the stopped test host so it contains `mods/RedDiamond.Coop/manifest.json`. Use the stock SDK and seed loader. Create the empty marker `data/red-diamond-coop/isolated-test-only` under the host working directory. Without it the server rejects lobby requests. Keep the matching client, server and web package together. Keep this experiment separate from RP and existing player saves.

### Dimension storage

- A UUID names each persistent dimension, `rd-coop-<uuid>`. The existing v0.2 catalog `data/red-diamond-coop/campaigns.json` stores membership and owner-only invite codes. Keep the entire data directory private.
- `camps/<campaign>/<account>.json` stores a private point. `travel/<campaign>.json` stores the shared route without account names. Both use atomic writes. Back up the data and world directories together while stopped.
- The server checks the assigned dimension, actual area, character scope and current account. A short-lived ticket ties requests to a single visit. The server reads position and yaw from the character and validates the destination dimension again before travel. It never accepts coordinates from the browser.

### Original dimension test plan

Server startup and offline simulations cannot demonstrate gameplay isolation. Before treating rooms as complete separate saves, test the following on disposable accounts.

- Put two players in A and a third in B. Interrupt loading and reopen the overlay. Check cursor release, party capacity and return to the main world. Confirm a chest or NPC change in A leaves B untouched.
- Mark separate camps on both accounts in A, then a different one in B. Restart, rejoin A as the guest while the owner is offline, and verify position, yaw, travel history, interiors and exterior world cells. Check that another room’s camp cannot appear. Check retries, combat, death and a failed load.
- Fresh prison starts, character creation and restoring a whole character per campaign remained unfinished in the dimension build. Verify A → B → A with gear, custom items, appearance, class, birthsign, level and effects before allowing real character saves.
- The dimension build lacks vanilla quest synchronization. Any future token bridge must validate each source and recipient in their actual campaign at apply time. Test late joins, personal choices, rewards, dialogue, doors and branch conflicts without replaying prior rewards.
