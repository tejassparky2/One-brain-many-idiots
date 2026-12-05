# One Brain, Many Idiots: The Impostor Within

> Six players. One body. One traitor. Zero coordination.

![Godot edition title](Docs/screenshots/godot-title.png)
![Godot edition couch match](Docs/screenshots/godot-match.png)

<sub>Godot edition, rendered by the game (Forward+) on a software Vulkan driver. The second shot is a couch match a few seconds in: a crew member holds Peek and the body has just fallen over.</sub>

An online party game where 4–6 friends each control one body part of a single wobbly character
while cooking soup. One player is secretly the **Saboteur** and can briefly **hijack** someone
else's limb, cause an "accident" and let them take the blame.

**There are two playable editions in this repository:**

- **Godot edition (PC, Steam target)**: Godot 4.7 C# with Jolt physics. A physics-driven active
  ragdoll where every limb is a separate player's channel, a 3D kitchen, couch matches with bots,
  a solo Practice kitchen, synthesised sound, streamer mode and Steam hooks. The restaurant sits in
  a Terrain3D landscape. Vegetables are dug out of a Voxel Tools garden bed. Effects use Effekseer,
  and customers and bot-driven legs walk on Recast navmeshes. Art is CC0 from Poly Haven. Windows and
  Linux builds export. See [`Docs/GodotEdition.md`](Docs/GodotEdition.md) and the release checklist in
  [`Docs/Steam.md`](Docs/Steam.md). Online play is not done yet; it is first on the roadmap.
- **Browser edition**: online multiplayer today. An ASP.NET Core server runs the authoritative
  rules and a 2D kitchen simulation, and a Three.js client renders it in the browser.

Both editions share the same engine-free C# rules package. The Unity version from the original
brief was replaced by Godot, at the project owner's request.

---

## Play it

### Godot edition (PC)

Requires the .NET 8 SDK and Godot 4.7 .NET. Run `godot --path godot` (or open `godot/project.godot`
in the editor). **Practice kitchen** is the solo mode (mouse + keyboard or gamepad drives the whole
body). **Party match** is local couch play for 4–6 seats (keyboard + gamepads, bots fill seats).

### Browser edition (online)

Requires the .NET 8 SDK.

```bash
cd dotnet
dotnet run --project OneBrain.Server          # http://localhost:5080
```

Open `http://localhost:5080` and either:

- **Quick play vs bots**: you plus three bots, starts immediately. A good way to learn the controls.
  Bots never move the body (their limbs are on automatic assistance and you can *pilot* them), but
  a bot can be the Saboteur and hijack you, and bots vote with the humans.
- **Create room**: share the 4-letter code or the invite link. 4–6 players total, and the host can fill
  empty seats with bots. Everyone opens the same server URL. For play over the internet, the server
  must be reachable (port-forward, a tunnel, or the Dockerfile on a host).
- **+ Local player on this screen** (lobby): a second person on the same keyboard (IJKL) or a gamepad.

Options: `PORT=8080` changes the port. `ONEBRAIN_TURBO=1` forces 60-second demo matches, used by
the browser tests. A `Dockerfile` is included (see *Status* for what was verified).

### How a match goes

1. **Roles**: everyone learns their limb. One player secretly learns they are the Saboteur and gets
   two secret missions (for example "make the body drop the tomato").
2. **Warm-up** (20 s): a practice kitchen where nothing counts.
3. **Cooking** (8 min standard, 4 min quick): gather 3 vegetables into the prep bowl, chop them on
   the board (one hand steadies, the other chops), tip them into the pot, set the stove dial to the
   recipe, stir, wipe the grease, then ladle soup into a bowl and carry it two-handed to the right
   customer. The Head can read the recipe card and see which customer ordered. If nobody drives
   the Head, everyone can see.
4. **Meetings** at 2:30 and 5:30 freeze the kitchen. They show an incident board, interference
   traces (the Saboteur is always among the 2–3 suspects) and private "you were / weren't in
   control" notes. Then everyone votes, and a strict majority removes a player.
5. **Results**: the winner, then *what really happened*: every hijack, who truly drove each
   disaster, joke awards, bookmarked moments and Saboteur predictions.

Controls are listed in the in-game **How to play** panel. In short: mouse to reach with an arm
(left click grab, right click use), WASD for legs, Space/Shift for action/grab, Tab to swap channels,
G ping, B bookmark, Enter chat, 1–6 hijack (Saboteur).

---

## Status

| Area | State | Evidence |
|---|---|---|
| Rules core: body-channel router, roles, hijack, secret missions, tasks, evidence, voting, match flow, reconnects | Implemented, verified | 90 NUnit tests incl. a 120-match randomized soak (`Packages/com.onebrain.core/Tests`) |
| Bots (vacant, pilotable channels; may be Saboteur; follow human votes) | Implemented, verified | `BotTests`, `RoomTests` |
| Kitchen simulation (2D top-down assisted ragdoll: legs, arms, grip, balance, falls, throws, spills, chaos events) | Implemented, verified completable | `KitchenWorldTests`: a scripted pilot finishes every task through body inputs only (~168 s) |
| Rooms and server (lobby, host transfer, ready-up, bots, resume tokens, spectators, chat/emotes/pings, awards, highlights, predictions) | Implemented, verified | `RoomTests`, including a JSON-level hidden-information leak test |
| WebSocket host (ASP.NET Core) | Implemented, verified | Browser runs below |
| Browser client (Three.js; HUD, briefing, meeting/voting, results, spectator mode, settings, synthesized SFX) | Implemented, verified in headless Chromium | `e2e/four-clients.js`, `e2e/local-spectator-resume.js` |
| Visuals: cartoon chef with procedural IK animation, dressed kitchen, customers, particle effects, themed UI | Implemented; **checked only in headless screenshots** (software WebGL), not on a real GPU | Known issues B9, B10 |
| Local multiplayer on one screen (keyboard split, gamepads) | Keyboard split verified; **gamepad code untested with real hardware** | `e2e/local-spectator-resume.js` |
| Dockerfile | Build inputs verified by publishing from an identical file set; **`docker build` itself not run** (no Docker daemon available) | — |
| Fun, balance, readability for real people | **Unknown.** No human has played it. | Needs playtests |
| Network conditions (latency/loss/jitter), client prediction | **Not done.** The client renders server snapshots with ~90 ms interpolation and no prediction | Planned |
| Voice chat | **Not done** (text chat, emotes and pings only) | — |
| Godot edition: active ragdoll, 3D kitchen task rules, couch match flow | Implemented, verified headless | `--test=ragdoll`, `--test=kitchen` (every required task done by the ragdoll's hands), `--test=match` (full match). Kitchen and match pass every run, including in the exported Linux binary. The ragdoll test's grab-and-carry stage is flaky (about half the runs; see Known issues) |
| Godot edition: visuals, UI, effects, synthesised audio | Implemented; **checked only in software-rendered screenshots** | `Docs/screenshots/godot-*.png`, Known issues G5 |
| Godot edition: garden digging (Voxel Tools), walking customers and bot legs (Recast navmesh) | Implemented, verified headless | `--test=kitchen` digs all three vegetables out of voxel soil and checks both navmesh paths |
| Godot edition: Terrain3D landscape, Effekseer effects | Built from source and loading. **Terrain3D seen only under the OpenGL renderer** (it crashes the software Vulkan driver used here, so that driver gets a mesh fallback). Neither has run on a real GPU or on Windows | [`Docs/Extensions.md`](Docs/Extensions.md), Known issues G8–G9 |
| Godot exports (Windows x86_64, Linux x86_64) | Both built. **Linux run; Windows never launched** | `Docs/GodotEdition.md#export` |
| Steam (achievements, rich presence) | Code in place; **never run against Steam**; needs your App ID | `Docs/Steam.md`, Known issues G3 |
| Godot online multiplayer, Steam lobbies, audience features | **Not done** (roadmap) | `Docs/Steam.md` |
| Unity 6 project, NGO transport, 3D active ragdoll | **Not started.** The rules package is written for Unity 6 (netstandard2.1, C# 9, `noEngineReferences`) but has never been opened in Unity | Needs a machine with Unity |

The full list of limitations and design risks is in [`Docs/KnownIssues.md`](Docs/KnownIssues.md).

## Repository layout

```
Packages/com.onebrain.core/     Engine-free rules (Unity package; also compiled by dotnet/)
  Runtime/                      Router, hijack, missions, tasks, evidence, voting, match state machine
  Tests/Runtime/                NUnit tests (Unity Test Runner or dotnet)
dotnet/
  OneBrain.Core/                netstandard2.1 build of the rules package
  OneBrain.Core.Tests/          Its test runner
  OneBrain.Game/
    Sim/                        Kitchen physics simulation (driven only by the router's output)
    Rooms/                      GameRoom, GameServer, wire protocol, bots, stats/awards
  OneBrain.Game.Tests/          Kitchen and room tests (autopilot, leak test, flows)
  OneBrain.Server/              ASP.NET Core host: /ws, /healthz, /layout.json, static client
    wwwroot/                    Browser client (ES modules, Three.js vendored in vendor/)
  OneBrain.Sim/                 Narrated headless rules-only match
godot/                          Godot 4.7 C# edition (PC / Steam target)
  scripts/Body/                 Active ragdoll, chef look, props
  scripts/World/                Kitchen set, task rules on physics, camera, customers
  scripts/Game/                 Session host, input, practice bridge, settings
  scripts/UI/, scripts/FX/      HUD and screens; particles, pop-ups, synthesised audio
  scripts/Platform/             Steam service
  scripts/Tests/                Headless ragdoll / kitchen / match tests
  addons/                       Terrain3D, Voxel Tools, Effekseer (compiled from source; Linux + Windows)
  assets/cc0/, assets/effekseer/  CC0 textures, models and sky (Poly Haven); sample effects (MIT)
e2e/                            Playwright browser tests (multi-client, local seats, spectator, resume)
Docs/
  GameDesign.md                 Rules as implemented, numbers, open questions
  TechnicalDesign.md            Architecture and decision records (rules core)
  BrowserEdition.md             Simulation, server, protocol and client design
  GodotEdition.md               Godot edition: modes, controls, architecture, tests, export
  Extensions.md                 How the native extensions were built, fallbacks, what is verified
  Credits.md                    Third-party code, effects and CC0 art
  Steam.md                      Steam release checklist and roadmap
  EdgeCases.md                  Edge cases from the brief, with test names
  KnownIssues.md                Limitations and design risks
```

## Tests

```bash
cd dotnet
dotnet test OneBrain.sln                 # 112 tests: 90 rules core + 22 kitchen/room
```

Last recorded run: rules core 90/90 passed (~24 s), kitchen and rooms 22/22 passed (~1 s).

Browser tests (Playwright with its Chromium; the server must run in Turbo mode):

```bash
ONEBRAIN_TURBO=1 dotnet run --project dotnet/OneBrain.Server &
cd e2e && npm install && npx playwright install chromium
node four-clients.js && node local-spectator-resume.js       # screenshots go to e2e/out/
```

Last recorded run: both passed.
- `four-clients.js`: lobby, roles, legs walking via WASD on two clients, a mouse grab of the
  carrot, a hijack (only the victim warned, only the Saboteur's client shows the Saboteur panel),
  meeting, vote and results revealing the Saboteur on all four clients, then back to the lobby,
  with no page errors.
- `local-spectator-resume.js`: two players on one screen, a mid-match spectator, and a page
  refresh that resumes the same seat.

## Using the rules package in Unity (unverified)

Copy `Packages/com.onebrain.core` into a Unity 6 project's `Packages/` folder and run its tests in
the Test Runner. See [`Docs/TechnicalDesign.md`](Docs/TechnicalDesign.md#unity-integration-plan).
The browser edition's `OneBrain.Game/Sim` shows how a physics layer plugs into the router and
`MatchController` (it reads `GetEffective` and reports steps and incidents).
