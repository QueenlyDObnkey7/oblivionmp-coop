# Red Diamond Presents OBMP Co-op

**v0.2.4 · ReadyM 1.3.0 · isolated test build**

This dedicated co-op lobby builds on [Dashrendar2507’s Co-op Quest Sync](https://github.com/Dashrendar2507/oblivionmp-coop) at `3af2532810ab4b38015226d4c0cf44c18a81fd95`. The fork retains the original history and [MIT license](../LICENSE). Use this folder for co-op development. The upstream single-campaign plugin shares quests across an entire server and must stay disabled on this host.

## Play with a party

1. Choose **New Campaign** and set a name, a party size of two to four and visibility. Anyone in the lobby can join an open campaign. The owner of a private campaign can share the code shown on its room page.
2. After your character arrives, press **Alt+L** to open the room page. **Set camp here** remembers your position and facing for this character’s ReadyM account in this campaign. Use **Move camp here** to replace it. You must be alive and out of combat.
3. Choose **Back to lobby** and wait for the lobby world to load. Your seat stays reserved during travel. Use **Resume Campaign** to join later, even while the owner is offline.
4. On a visit with a saved camp, choose **Return to camp** once or **Continue here**. Marking a new spot makes it available on the next visit. This bookmark saves a location only. It leaves the game's gear, appearance, stats and quest state alone.
5. **Recent travels** shows the party’s five most recent distinct recognized places, newest first. Outside named areas the game can report the whole province as Cyrodiil. Unmapped interiors add no journal entry.

The splash waits for **Enter** or a click. **Tab** and **Enter** work throughout. **Esc** dismisses the overlay. Reopen it with **Alt+L** to check the server’s current room. If a world load stalls, select **Check campaign**, then reconnect if necessary. Avoid repeating travel commands.

## Build and preview

Use .NET 10 and Node.js 20 or later. Run these commands in this directory.

- `pwsh -File ./package.ps1` builds the server and client and runs the four offline .NET suites and preview tests. An optional `-SdkFeed <folder>` selects a local ReadyM 1.3.0 NuGet feed. The ZIP in `dist` contains the mod only. The existing Bash build, `./package.sh`, prepares the unpacked folder.
- `node preview.mjs` starts a browser preview at http://127.0.0.1:8098. Camp and journal locations are examples. The preview uses a temporary browser identity cookie and a separate catalog in `.local`.
- `node test-preview.mjs` exercises room access, restart and camp isolation on loopback. `node test-lobby.mjs` adds headless browser and simulated ReadyM overlay tests with Playwright and Chromium. Set `PW_CHANNEL=msedge` to use installed Edge.

For native tests use a new, unlisted ReadyM 1.3.0 server with a separate port, password and empty saves. Keep port forwarding off. Extract the ZIP into the stopped test host so it contains `mods/RedDiamond.Coop/manifest.json`. Use the stock SDK and seed loader. Create the empty marker `data/red-diamond-coop/isolated-test-only` under the host working directory. Without it the server rejects lobby requests. Keep the matching client, server and web package together. Keep this experiment separate from RP and existing player saves.

## What persists

- A UUID names each persistent dimension, `rd-coop-<uuid>`. The existing v0.2 catalog `data/red-diamond-coop/campaigns.json` stores membership and owner-only invite codes. Keep the entire data directory private.
- `camps/<campaign>/<account>.json` stores a private point. `travel/<campaign>.json` stores the shared route without account names. Both use atomic writes. Back up the data and world directories together while stopped.
- The server checks the assigned dimension, actual area, character scope and current account. A short-lived ticket ties requests to a single visit. The server reads position and yaw from the character and validates the destination dimension again before travel. It never accepts coordinates from the browser.

## Native acceptance still needed

Server startup and offline simulations cannot demonstrate gameplay isolation. Before treating rooms as complete separate saves, test the following on disposable accounts.

- Put two players in A and a third in B. Interrupt loading and reopen the overlay. Check cursor release, party capacity and return to the main world. Confirm a chest or NPC change in A leaves B untouched.
- Mark separate camps on both accounts in A, then a different one in B. Restart, rejoin A as the guest while the owner is offline, and verify position, yaw, travel history, interiors and exterior world cells. Check that another room’s camp cannot appear. Check retries, combat, death and a failed load.
- Fresh prison starts, character creation and restoring a whole character per campaign remain unfinished. Verify A → B → A with gear, custom items, appearance, class, birthsign, level and effects before allowing real character saves.
- Vanilla quest synchronization remains unfinished. Any future token bridge must validate each source and recipient in their actual campaign at apply time. Test late joins, personal choices, rewards, dialogue, doors and branch conflicts without replaying prior rewards.
