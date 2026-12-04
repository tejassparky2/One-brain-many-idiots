# Browser edition: technical design

The browser edition makes the game playable without Unity. It reuses the rules core unchanged and adds three
layers on top:

```
Browser (Three.js client)  ──JSON over WebSocket──►  GameServer (50 Hz loop, all rooms on one thread)
  input → per-channel intents                          GameRoom
  snapshots → interpolated 3D view                       ├─ MatchController (rules core, authoritative)
                                                         ├─ KitchenWorld (physics, reads router output only)
                                                         ├─ BotBrain per bot seat
                                                         └─ MatchStats (true-controller attribution, awards)
```

## 1. Kitchen simulation (`OneBrain.Game/Sim`)

The simulation is a top-down 2D "assisted active ragdoll" (meters, +x east, +y south), rendered in 3D by the
client. It is deliberately not a rigid-body 3D ragdoll. A 3D ragdoll would need a physics engine on the server and is
hard to make completable. The 2D model keeps the parts that make the game funny:

- **Legs** give step intents. Both legs pushing the same way is fast (≈1.9 m/s). One leg alone is a slow limp,
  and an absent leg mirrors its partner at 75% (automatic assistance). Opposite pushes cause **the splits**, which
  drain balance, and the body falls. A hard reversal at speed also drains balance.
- **Arms** reach within ±110° of the torso's facing, up to 0.95 m, and grab what is near the hand. An
  assisted (vacant) arm never lets go of what it holds. Two hands sharing a bowl or pot carry it in front.
  Pulling it apart starts a tug of war and it slips. A full soup bowl carried one-handed wobbles and spills.
- **Hand actions**: chop (only with the other hand steadying the bowl on the board), tip the bowl into the
  pot, ladle (fill a bowl or stir), turn the stove dial, or throw.
- **Torso** sets facing, crouch (more reach, slower) and brace (half the balance drain). **Head** sets the look
  direction and pings, and is the only channel that reads the recipe card and customer.
- **Chaos director** (optional): every 40–65 s a telegraphed event happens. A delivery cart crosses (2.5 s
  warning), the lights go out for 7 s (1.5 s flicker warning), or a slick puddle appears.

Stations drive task steps through `IMatchBridge.ReportStep`, which calls the rules core. Drops, spills, falls
and wrong deliveries are reported as `PhysicalEvent`s and become incidents, evidence and secret-mission
progress. The simulation never decides who controls a limb: each tick it receives one `ChannelDrive` per
channel, built from `BodyInputRouter.GetEffective`. A hijack therefore changes physics with no special
case, and attribution comes from the router's control history.

The simulation is deterministic for a given seed and input stream (`SameSeedAndInputsGiveTheSameWorld`).
Nothing depends on that yet.

## 2. Rooms and server (`OneBrain.Game/Rooms`, `OneBrain.Server`)

- **Threading**: one loop thread ticks every room at 50 Hz. WebSocket handlers only parse messages and post
  closures into the room's inbox, so all game state is single-threaded. Each connection has a bounded
  outbound channel drained by its own send task. Slow clients drop their oldest messages and can't stall the loop.
- **Inputs**: within a tick, the latest packet per channel wins, and `Action` is sticky so a tap is never lost.
  The server stamps the session epoch and sequence itself; a client cannot forge them.
- **Lobby**: up to 6 seats, host transfer when the host leaves, a 15 s grace before a disconnected lobby seat is
  freed, bots (a human joining a full room replaces one), kick, colours, and settings (length, bots may be
  Saboteur, chaos). Local players on one screen are extra WebSocket connections from the same page and
  ready up automatically.
- **Match**: on start, the room builds a `MatchController` from the seats. A practice world exists during
  warm-up, and a fresh world (new seed, chaos on) is created when gameplay begins. Bots act before the rules
  tick, and physics steps only while `IsSimulationRunning`.
- **Reconnect**: each seat has a secret resume token kept in the tab's `sessionStorage`. Resuming re-attaches
  the seat, calls `OnPlayerReconnected` and replays every event the player may see.
- **Spectators**: people joining a running match watch as spectators and are seated in the next round.
  Eliminated players also become spectators: they get only spectator-visible events, and their chat goes
  only to other spectators.
- **Rooms** close after 60 s with no connected humans. Up to 500 rooms run per process.

## 3. Wire protocol (JSON)

Client → server: `create`, `join`, `resume`, `ready`, `profile`, `settings`, `addBot`, `removeBot`, `kick`,
`start`, `loaded`, `in {c,x,y,g,a}`, `hijack {c}`, `vote {p}`, `pilot {c}`, `unpilot`, `chat`, `emote`, `ping`,
`bookmark`, `predict {p}`.

Server → client: `joined`, `lobby`, `match` (players, tasks, config, layout), `ev` (one rules event), `s`
(snapshot, 25 Hz in play and 5 Hz otherwise), `chat`, `emote`, `ping`, `hijackResult`, `pilotResult`,
`voteResult`, `toast`, `results`, `err`.

**Where hidden information can leave the server**, and only there:

1. `Protocol.Event` converts rules events, filtered by `EventLog.IsVisibleTo` for each recipient. `ServerOnly`
   events (the hijack record) have no conversion at all.
2. `GameRoom.Personal` appends the recipient-specific tail of each snapshot:
   - `my`: channels you currently drive. A hijacked victim loses the channel here, and the hijacker gains it.
   - `sab`: charges and cooldown, sent to the Saboteur only.
   - `rec` / `cust`: the recipe and the correct customer, sent to whoever drives the Head while looking at the
     card or customer, to everyone if the Head is on assistance, and to spectators.
3. `results`: roles, hijacks and true controllers are revealed only after the match ends.

The public part of each snapshot contains channel owners and pilots but never the hijacker, so a hijacked limb
looks exactly like its owner's limb. The `RoomTests.CrewClientsNeverReceiveSaboteurInformationBeforeResults`
test reads the raw JSON each crew connection received during a match that contained a hijack.

## 4. Client (`wwwroot/js`)

- `net.js`: one WebSocket per local seat with automatic reconnect and resume.
- `input.js`: maps keyboard (WASD or IJKL), mouse and gamepad sticks to per-channel intents in kitchen
  coordinates. A seat driving one channel gets every device it has. A seat driving two (for example the
  Head + Torso player, or a Saboteur during a hijack) gets the mouse on the "pointer" channel (arm or head) and the
  keyboard on the other, and Tab swaps them. Channels a seat holds but isn't driving keep their grip.
- `scene.js`: renderer, lights (ACES tone mapping, soft shadows, a room environment map), the camera, the
  balance and reach rings, and the mapping from server events to effects. It builds the rest from
  `/layout.json` (the server's own geometry):
  - `kitchen.js`: the set (cabinets, wall dressing, stove with flames, sink, hatch), progress badges for
    chopping, stirring, wiping and the dial, the recipe card, animated customers, chaos props and pings.
    Static parts are merged into one mesh per material at build time.
  - `chef.js`: the shared body as a cartoon chef. Arms and legs use two-bone IK to the server's hand and foot
    positions and stretch when out of reach. Springs drive lean, squash, hat flop and the fall and get-up.
    The face reacts: blinks, worry at low balance, dizzy eyes and stars after a fall, happy after a task.
    Limbs, the hat band (Head) and the apron (Torso) take the colour of their public driver (owner or
    pilot). A hijacked limb therefore looks unchanged.
  - `props.js`: food and cookware with visible contents (whole or diced vegetables, soup, steam).
  - `fx.js`: dust, shards, droplets that leave floor splats, confetti, stars, steam and pop-up words.
  - `gfx.js`: shared materials, procedural canvas textures, outlines, text sprites and springs.
  The UI uses the Fredoka font (SIL Open Font License, `wwwroot/fonts/`).
  Software WebGL is detected and gets a cheaper look (see `KnownIssues.md` B10).
- `main.js`: screens, HUD, briefing (with hold-to-peek when several people share a screen), meetings,
  results, chat, settings (volume, UI scale, reduced motion, high contrast, labels).
- `audio.js`: all sound effects are synthesized with WebAudio, so the client needs no audio files.

The client renders 90 ms in the past and interpolates between snapshots. There is no client-side prediction,
so control latency is round-trip time plus about 90 ms.

## 5. Testing

| Layer | Tests |
|---|---|
| Rules core | 90 NUnit tests (see `TechnicalDesign.md`) |
| Simulation | `KitchenWorldTests`: full kitchen completed through body inputs, assisted legs, the splits, falls breaking the bowl, throws, tug of war, hijack attribution, chaos telegraphs, determinism |
| Rooms | `RoomTests`: full match with bots, the hidden-information leak test, legs walking from two connections, resume, spectators, host transfer, start rules, bots replaced by humans, bots excluded from the Saboteur role, chat limits, garbage input |
| Browser | `e2e/four-clients.js`, `e2e/local-spectator-resume.js` (Playwright, headless Chromium with software WebGL) |
