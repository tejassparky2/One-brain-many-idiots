# Godot edition (PC, Steam target)

The PC version is built in **Godot 4.7 (.NET / C#)** with **Jolt physics**. The rules (router, roles,
hijacks, tasks, evidence, voting, match flow) are the same engine-free C# package the browser server
uses (`Packages/com.onebrain.core`, compiled through `dotnet/OneBrain.Core`). Kitchen layout, match
presets, bots and awards come from `dotnet/OneBrain.Game`. The Godot project adds real 3D physics,
the character, the kitchen, controls, effects, UI, Steam hooks and exports.

![Title](screenshots/godot-title.png)
![Couch match, the body just fell over](screenshots/godot-match.png)
![Role reveal, a crew member peeking](screenshots/godot-roles.png)
![Practice kitchen](screenshots/godot-practice.png)
![The garden: dug-out carrot, voxel soil, CC0 planters and shrubs](screenshots/godot-garden.png)

<sub>Rendered by the game itself (Forward+ renderer) on a software Vulkan driver (lavapipe) under Xvfb.
Not captured on a real GPU. On this driver the ground is the mesh fallback, not Terrain3D (see Extensions.md).</sub>

## Run it

Requires the .NET 8 SDK and Godot 4.7 **.NET** (mono) edition.

```bash
cd godot
godot --path .                     # or open project.godot in the Godot editor and press Play
```

Exported builds: see *Export* below.

## Modes

- **Party match (couch)**: 4–6 seats on one screen. People join in the lobby with Enter (keyboard)
  or A (gamepad). Bots fill the empty seats (+ BOT with P / X). A bot that owns a leg walks the
  body toward the current job along the kitchen navmesh. Bots never use the hands: bot arms, head and
  torso stay on auto-assist. Anyone with a free stick can **pilot** a vacant limb (P / X), which
  takes it away from the bot. A bot
  can be the Saboteur and will hijack human-driven limbs. Each person drives up to two limbs: the
  first with the left stick / WASD, the second with the right stick / IJKL or arrows. **Peek**
  (hold Tab / Y) shows your role, objectives and private observations. The Saboteur also gets the
  hijack menu there (Up/Down choose, Enter/A hijack). Voting: Left/Right and Enter/A.
- **Practice kitchen**: one player drives *every* limb. WASD to walk, the body faces and looks at
  the mouse. Hold the left / right mouse button to reach toward the cursor and grab with that hand;
  release to let go. Q / E use the left / right hand (chop, stir, turn the dial, ladle, throw),
  Space uses both, Ctrl crouches, F braces. On a gamepad: sticks, triggers grab, bumpers use.
  It tracks the same task graph as a match, with no Saboteur.

**The garden.** The vegetables start buried in the garden bed outside the west door. Walk up to a
sprout, push an empty hand down at the soil and press its Use button: the chef stoops and digs.
Three digs unearth the vegetable, which pops out ready to grab. The soil keeps the holes until the
round resets.

Hotkeys: F1 hides the HUD (clean feed), F2 cinematic camera, F11 fullscreen, mouse wheel zoom,
H toggles control hints, Esc / Start pause.

## How it works

| Piece | File | Notes |
|---|---|---|
| Active ragdoll | `scripts/Body/ActiveRagdoll.cs` | 15 rigid bodies with cone-twist and hinge joints. Hover spring on the pelvis, PD torques scaled by each part's real inertia, a velocity drive, procedural stepping feet, PD hands with gravity compensation, and sticky grabs through a 6-DOF joint. Containers hang on a ball joint and level themselves. Balance drains with the splits, puddles and trolley hits. The body falls, then gets up with an assist. Each of the six channels (2 arms, 2 legs, head, torso) is driven independently. |
| Character look | `scripts/Body/ChefLook.cs` | Toon chef dressed onto the ragdoll parts. Each limb shows its public driver's colour; a hijack is never shown. Blinks, dizzy stars, sweat. |
| Kitchen | `scripts/World/Kitchen.cs`, `Tex.cs`, `Look.cs` | Built from the shared `KitchenLayout` (same coordinates as the server). Procedural textures, toon materials with ink outlines, real colliders. |
| Props | `scripts/Body/Prop.cs`, `PropFactory.cs` | Rigid bodies with mass and shapes. Bowls and pots show their contents. |
| Task rules on physics | `scripts/World/KitchenRules.cs` | Reads rigid-body state (where the bowl rests, what each hand holds, how far the pot tilts) and reports task steps, setbacks and incidents through the same `IMatchBridge` as the 2D server world. Also handles spills, breakage, throwing, puddles, and the chaos director: a runaway trolley as a real kinematic body, lights out, a slick floor. |
| Host | `scripts/Game/Session.cs` | Rules tick at 50 Hz (`MatchController`, bots, kitchen rules); physics at 60 Hz. Owns the world lifecycle (warm-up kitchen, then a fresh live kitchen) and the per-player meta inputs (peek, pilot, hijack, vote). |
| Input | `scripts/Game/LocalInput.cs`, `FullBodyControl.cs` | Keyboard by physical key position (works on AZERTY and QWERTZ), any number of gamepads, mouse aim for Practice. |
| UI | `scripts/UI/*` | Title, settings, couch lobby, HUD (tasks, balance, feed, player cards, private peeks, meeting board, voting), results with awards and highlights, pause. |
| FX and audio | `scripts/FX/Fx.cs`, `Sfx.cs` | Particle bursts, pop-up words, camera shake. Every sound is synthesised at start-up; there are no audio files. |
| Landscape | `scripts/World/Landscape.cs` | Procedural height field (flat plateau, a pit under the garden bed, noise hills). Rendered and collided by **Terrain3D** with slope-based grass/rock texturing, or by a mesh + `HeightMapShape3D` fallback. Procedural trees plus CC0 shrubs and ferns. |
| Garden | `scripts/World/Garden.cs` | Soil is a signed-distance field in a **Voxel Tools** `VoxelBuffer`, meshed with Transvoxel and given a trimesh collider. Digging carves the field; buried vegetables are frozen in it until unearthed. |
| Crowd and nav | `scripts/World/Crowd.cs`, `Customer.cs`, `scripts/Game/BotWalker.cs` | Two navmeshes baked at load through `NavigationServer3D` (Recast): the patio and the kitchen + garden. Served customers walk to a table, eat and walk back. Three more diners come and go. Bot-owned legs follow kitchen paths to the current job. |
| Effects | `scripts/FX/Vfx.cs` | **Effekseer** emitters for hits, smashes, task glows, the burner flame, throws, digging and frost, on top of the Godot particle bursts. |
| Dressing | `scripts/World/Dressing.cs`, `Look.cs` | CC0 Poly Haven PBR materials (floor tiles, marble, plaster, cobblestone, soil), HDRI sky, and models (tables, chairs, lamps, garden tools, kitchenware). |
| Steam | `scripts/Platform/SteamService.cs` | Facepunch.Steamworks. Achievements and rich presence. A silent no-op without Steam or an App ID. See `Docs/Steam.md`. |

## Tests (headless, real physics)

```bash
cd godot
godot --headless --path . --fixed-fps 60 -- --test=ragdoll   # stand, walk, splits -> fall, get up, grab, carry
godot --headless --path . --fixed-fps 60 -- --test=kitchen   # every required task completed by the ragdoll's hands
godot --headless --path . --fixed-fps 60 -- --test=match     # full couch match: roles > warm-up > mission > meeting > vote > results
```

Last recorded runs: **kitchen** and **match** pass every time, in the editor binary and in the
exported Linux release binary (`OneBrainManyIdiots.x86_64 --headless --fixed-fps 60 -- --test=kitchen|match`).
**ragdoll** passes about half the time; see the test-suite notes in `KnownIssues.md`.
The kitchen test also digs all three vegetables out of the voxel garden and checks two navmesh paths.

The kitchen test aims the arms by script and snaps some tools into a hand where noted (knife, ladle,
carried bowls). It shows that the task rules work on real rigid-body state. It does not show that
a person finds them easy to perform.

Screenshots: `godot --path . --rendering-driver vulkan -- --shot=title|lobby|practice|match|garden`
(saves to the Godot user data folder).

## Native extensions

Terrain3D, Voxel Tools and Effekseer are compiled from source and committed for Linux and Windows
x86_64. Each has a pure-Godot fallback. Build steps, versions, switches and what has and hasn't been
verified are in [`Extensions.md`](Extensions.md). Third-party credits are in [`Credits.md`](Credits.md).

## Export

`export_presets.cfg` has **Windows Desktop** (x86_64) and **Linux** (x86_64) presets. With the
4.7 .NET export templates installed:

```bash
cd godot
godot --headless --path . --export-release "Windows Desktop" ../build/windows/OneBrainManyIdiots.exe
godot --headless --path . --export-release "Linux" ../build/linux/OneBrainManyIdiots.x86_64
```

Both exports were produced in this environment: Windows 243 MB, Linux 212 MB. Each carries the
Terrain3D, Voxel Tools and Effekseer libraries next to the executable. `steam_api64.dll`
lands next to the game assembly in `data_OneBrainGodot_windows_x86_64/`. The Linux build was run
(the tests above, plus a rendered screenshot). **The Windows build has not been launched**: no
Windows machine was available.
