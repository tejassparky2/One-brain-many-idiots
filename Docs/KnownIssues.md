# Known issues and risks

## Environment limitations
- **E1. Not compiled by Unity.** The core is built with the .NET 8 SDK against netstandard2.1 and
  C# 9 to match Unity 6's profile. It has not been opened in a Unity Editor, and the asmdef files
  have not been loaded by Unity.
- **E2. Nobody has played it.** The browser edition has physics, networking, UI and audio, but
  only automated tests and scripted browser clients have used it. Whether it is funny, readable
  or fair is unknown until people play it.
- **E4. Browser coverage.** Tested only in headless Chromium with software WebGL (SwiftShader).
  Firefox, Safari, mobile browsers and real GPUs are untested. Rendering performance was not
  profiled.
- **E5. Gamepads untested.** The Gamepad API mapping (sticks, triggers, Y to swap) is written
  but has never run against real hardware.
- **E6. Docker image never built.** The Dockerfile's file set was published and run outside Docker,
  but no Docker daemon was available, so `docker build` has not been run.
- **E7. Sound effects not listened to.** They are synthesized at runtime and were never checked by ear.
- **E3. Research links in the original brief were not re-verified** in this session.

## Design risks found while building
- **D1. The Saboteur's own limb goes slack during a hijack.** The brief specifies that the
  Saboteur's channel switches to automatic assistance while they hijack. In a 4-player game,
  observers can notice "the Left Arm went limp exactly when the Right Arm dropped the cake".
  Options to playtest: (a) assistance holds the last pose and grip instead of going neutral;
  (b) let the Saboteur keep driving their own channel and the target at once; (c) accept it as an
  intended skill-based tell.
- **D2. Interference traces may be too strong.** Once two traces exist, the intersection usually
  settles on the Saboteur plus one decoy. Combined with the victim's private knowledge, 4-player
  games may become a coin flip between two people too early. Tune `InterferenceTraceChance`
  (currently 0.6) after playtests.
- **D3. Crew personal challenges are text only.** They appear in briefings (to keep briefing
  shapes identical) but nothing tracks or rewards them yet.
- **D4. Idle detection sets a flag only.** How much extra assistance an idle channel gets is a
  physics-layer decision that hasn't been made.
- **D5. Victims may appear in their own trace's candidate list as a decoy.** This is intentional
  (more ambiguity for others), but players may find it confusing. Revisit after playtests.

## Browser edition limitations
- **B1. No client-side prediction or lag compensation.** Control latency is the round-trip time plus
  about 90 ms of interpolation. That is fine on a LAN but untested over the internet. Packet loss and jitter
  were not simulated.
- **B2. 2D simulation, 3D presentation.** The body is a top-down assisted-ragdoll model, not a
  rigid-body 3D ragdoll. Objects never stack, nothing tips over, and heights are visual only.
- **B3. Crew bots are passive.** They never move the body: their limbs are on automatic assistance
  and can be piloted. Saboteur bots hijack on a timer and make the stolen limb flail. Bots vote
  with the humans' majority. None of this resembles a real player.
- **B4. One screen cannot keep secrets.** With several local players, briefings use hold-to-peek
  and the Saboteur panel only shows while H is held, but anyone can still look.
- **B5. Head information with 4 players.** With 4 players the Head is on assistance, so everyone
  sees the recipe and the customer, and the "the Head might lie" mechanic only exists with 5–6
  players.
- **B6. Catching the Saboteur does not win the match.** Removing the Saboteur stops hijacks, but
  the crew must still serve the soup before time runs out (GameDesign §9). In the scripted browser
  run the Saboteur was voted out and still won on time. Playtests should decide whether this feels
  fair or anticlimactic.
- **B7. Single process, in-memory.** Rooms live in one server process with no persistence and no
  accounts. Resume tokens in `sessionStorage` are the only identity, and anyone with the room code can
  join or spectate.
- **B8. D1 is visible in the browser edition.** While hijacking, the Saboteur's own channel goes to
  automatic assistance, exactly as the rules core specifies (the browser test observed the saboteur
  driving only the stolen channel).
- **B9. The look is checked only in screenshots.** The cartoon visuals (chef rig, kitchen set, effects,
  UI theme) were reviewed in headless Chromium screenshots with software WebGL. They have not been seen
  on a real GPU or a phone, and nobody has judged whether the animation reads well in play.
- **B10. Software WebGL gets a reduced look.** With SwiftShader or llvmpipe (headless browsers, some VMs)
  the client turns off shadows, outlines and environment reflections and renders at 0.6 resolution.
  It then reaches about 18 fps, measured with one headless page. `?gfx=high` or `?gfx=low` overrides the
  detection. Input is sent once per frame, so a very slow machine also adds input latency.

## Godot edition limitations
- **G1. Online play is not implemented yet.** Matches run on one machine (couch play). Every peek,
  hijack menu and private note appears on the shared screen while that player holds Peek, so the
  others must look away. Online play with per-player screens is roadmap item 1 in `Steam.md`.
- **G2. Solo play is Practice only.** In a match, bots only walk the legs toward the current job
  (along the navmesh). They never use the hands, so one person plus three bots can walk to the stove
  but needs a human hand for every grab, chop and stir. A real match needs several people.
- **G3. Steam code never ran against Steam.** It compiles and is a no-op here. The Windows export
  was built but never launched (no Windows machine).
- **G4. Physics tuned headless only.** Ragdoll gains, grab radii, the burner centring and spill
  thresholds were tuned against the headless tests, not against people with gamepads. Expect
  tuning after the first playtests. Frame-rate spikes beyond 8 physics steps per frame slow the
  simulation down rather than making it unstable.
- **G5. Screenshots come from a software renderer** (lavapipe Vulkan, Forward+). Real-GPU
  performance and look are unverified. SSAO and shadows are on in *High quality*.
- **G6. The kitchen test helps the hands.** Some tools are snapped into a hand at the start of a
  step, so the test proves the rules work on physics state, not that a human finds each step easy.
- **G7. No graphics or keybinding menus yet** (quality toggle and volume only). No localisation.

- **G8. Terrain3D has not been seen under Forward+.** In this environment the only Vulkan driver is
  Mesa's software lavapipe, which segfaults in its shader JIT as soon as Terrain3D draws (also in an
  empty test project, with Terrain3D 1.1.0 and 1.2-dev). Under the OpenGL Compatibility renderer the
  same build renders and collides correctly in the game. The game detects Vulkan + llvmpipe and uses
  the mesh landscape there. On real GPUs Terrain3D is enabled but unverified. If it crashes, launch
  with `ONEBRAIN_NO_TERRAIN3D=1`. Details: `Docs/Extensions.md`.
- **G9. Native extensions never ran on Windows.** The Terrain3D, Voxel Tools and Effekseer DLLs were
  cross-compiled with MinGW and are exported with the game, but no Windows machine was available.
  Each feature falls back to plain Godot if its DLL fails to load.
- **G10. Digging is tuned by script.** The stoop-and-dig motion (empty hand pushed down at the soil
  + Use) passes the kitchen test with scripted aiming. Whether people find it easy with a mouse or
  stick is unknown.
- **G11. Effekseer effect sizes were judged in software-rendered screenshots** and may need retuning
  on real hardware.

## Security notes
- **S0. Browser edition.** The server is authoritative and the only process that knows the roles.
  Clients receive hidden information only through the paths listed in `BrowserEdition.md` §3.
  There is no TLS termination built in: put the server behind HTTPS (the client switches to `wss:`
  automatically) when it is exposed to the internet.
- **S1. Listen-server hosts can see hidden state.** Fine for friends-only private rooms; dedicated
  servers are required before any ranked or public play.
- **S2.** `PlayerId` must come from the transport's authenticated connection. Any adapter that
  reads the sender from the payload breaks the security model.

## Test-suite notes
- Soak outcome ratios (for example, Saboteur victory in 80 of 120 chaotic matches) come from
  random bots and are **not balance data**.
- **The Godot ragdoll test's "grab and carry" stage is flaky.** Its scripted walk runs the body into
  the table, so the body falls once or twice in that stage, in the old build too. Whether the
  tomato is still in hand at the check depends on how the falls land, and Jolt's multithreaded
  solver does not give the same result each run, even with `--fixed-fps 60`. Recent tally: 6 of 7
  passes on the commit before the garden work, about half on the current one. Instrumenting the
  failing runs showed the new stoop motion never triggers there. The kitchen and match tests
  passed every run.
- **The release export template logs joint-wiring errors** (`tree_exiting` connect/disconnect and
  "absolute paths from outside the active scene tree") when ragdoll and grab joints are created. The
  editor binary does not log them, and all tests pass in the export. Building the ragdoll's joints
  fully before they enter the tree cut them from 88 to 60 per kitchen test. The rest come from the
  grab joints and from exit.
