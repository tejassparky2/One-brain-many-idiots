# Steam release checklist and roadmap

## Done in the repository

- Godot 4.7 .NET project with Windows x86_64 and Linux x86_64 export presets. Both exports build.
- `SteamService` (Facepunch.Steamworks 2.3.3, MIT):
  - Init with your App ID and the player's Steam name.
  - Achievements: `ACH_FIRST_SOUP`, `ACH_PERFECT_SABOTEUR`, `ACH_CAUGHT_THEM`,
    `ACH_PRACTICE_CLEAR`, `ACH_PRACTICE_SPEEDRUN`, `ACH_BUTTERFINGERS`.
  - Rich presence for the menus, practice and couch matches.
  - Clean shutdown.
  - Everything is a no-op when Steam is not running, no App ID is set, or the platform is not Windows.
- Streamer-friendly features:
  - **Streamer mode** (Settings): secret role and hijack info is drawn only in a fixed bottom-right
    box that can be cropped out in OBS, and player names in the event feed become "Player N".
  - F1 clean feed (hides the HUD), F2 cinematic camera, big readable pop-up words.

**Not verified:** none of the Steam code has run against a real Steam client. That needs Windows,
Steam, and an App ID (480 / Spacewar works for a first smoke test).

## What only you can do (Steamworks partner account)

1. Join Steamworks (steamworks.steampowered.com), pay the app fee, and create the app. You get an **App ID**.
2. Put the App ID in `SteamService.AppId` (`godot/scripts/Platform/SteamService.cs`), or set the
   `STEAM_APP_ID` environment variable. For local testing outside Steam, add `steam_appid.txt`
   containing the ID next to the exe (do **not** ship that file).
3. In the partner site, create the six achievements with exactly the API names above. Add icons and
   texts, then publish.
4. Rich presence: upload a localisation file with the token `#Status` → `{#StatusText}`. The game
   sets the `status` key. Adjust to taste.
5. Depots: upload `build/windows/` (the whole folder: exe, pck and the `data_OneBrainGodot_windows_x86_64` folder)
   with SteamPipe (`steamcmd` + app/depot build scripts). Add a Linux depot from `build/linux/` if wanted.
6. Store page: capsule art, screenshots, trailer, age rating questionnaire, pricing, then
   *Coming Soon* at least two weeks before release, then a review build.
7. Code-sign the Windows exe (optional but avoids SmartScreen warnings). Set
   `application/modify_resources=true` in the preset (needs rcedit) to embed the icon and version.

## Roadmap (not done yet, in order)

1. **Online play** (the core of the design).
   - Godot high-level multiplayer (ENet) with an authoritative host that runs the existing
     `Session` / `MatchController`. Clients send per-channel input; the host replicates ragdoll
     part transforms and props.
   - Hidden information stays on the host. The browser server already shows which fields are per-recipient.
2. **Steam lobbies, invites and P2P**: Steam Networking Sockets as the transport, lobby join through
   the friends list / overlay, and invite codes hidden in streamer mode.
3. **Audience features for streams**: a Twitch/YouTube chat bridge so viewers predict the Saboteur
   (the prediction data already exists in `MatchStats`), plus a delay-safe spectator camera.
4. Real-GPU performance pass, a graphics settings menu (resolution scale, shadows), a keybinding
   screen, localisation, controller glyphs.
5. More kitchens and stations, and balance from real playtests.
