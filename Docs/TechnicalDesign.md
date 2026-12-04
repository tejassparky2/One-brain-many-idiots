# Technical Design

## 1. Architecture overview

```
 Clients (Unity)                           Host / dedicated server (Unity)
 ───────────────                           ──────────────────────────────────────────────────────
 input sampler ── InputPacket ───────────► transport stamps Sender ─► MatchController.SubmitInput
 hijack button ── HijackRequest ─────────►                         ─► MatchController.RequestHijack
 vote UI       ── VoteRequest ───────────►                         ─► MatchController.SubmitVote
                                                                       │
                                            FixedUpdate (50 Hz):       ▼
                                              match.Tick()  ── rules: timers, meetings, wins
                                              for each channel:
                                                eff = Router.GetEffective(ch)
                                                ragdoll.ApplyChannel(ch, eff)   ◄─ physics (not built yet)
                                              Physics.Simulate()
                                              triggers ─► ReportTaskStep / ReportPhysicalEvent
                                                                       │
 render + UI ◄── snapshots (20–30 Hz) ◄──── NetworkStateReplicator ◄──┤
 private UI  ◄── per-client RPCs      ◄──── EventRouter: send each GameEvent only to its Audience
```

The rules core (`Packages/com.onebrain.core/Runtime`) has **no engine references**. It knows
nothing about rigidbodies, cameras or sockets. That keeps the hardest-to-get-right logic
(authority, secrecy, fairness) testable in milliseconds, and the same rules could later run
on a dedicated server.

## 2. Decision records

### ADR-1: Pure C# rules core, engine adapters outside
*Context:* Unity was not available in the build environment. The brief requires verified work.
*Decision:* All gameplay rules are plain C# targeting netstandard2.1 / C# 9 (Unity 6's
scripting profile) in an asmdef with `noEngineReferences: true`. Tests use NUnit, which Unity's
Test Framework also uses.
*Consequence:* Rules are verifiable now. Unity compatibility is likely but **unverified** until
someone opens the package in Unity.

### ADR-2: Hijack moves input authority, not network ownership
*Decision:* The ragdoll's network ownership never changes. `BodyInputRouter` decides which
authenticated sender's packets are accepted for each channel.
*Why:* Ownership transfer in NGO is asynchronous and visible on the wire (it would leak who
hijacked) and can produce one-frame authority gaps. Routing is atomic and server-local.

### ADR-3: Integer tick clocks, two of them
*Decision:* `ServerTick` (always advances) and `ActiveTick` (advances only during Gameplay). Mission
timer, meetings, cooldowns, regeneration and attribution windows use `ActiveTick`. Grace periods and
meeting stage lengths use `ServerTick`.
*Why:* Exact, reproducible timing. "Meetings don't advance cooldowns" then holds by construction.

### ADR-4: Audience-tagged events as the only output channel
*Decision:* Every observable change is a `GameEvent` with an `Audience` (Everyone / Player /
Spectators / ServerOnly). The network layer must route strictly by audience. Private events are
designed not to *contain* forbidden data (for example, `ControlOverriddenEvent` has no attacker
field), so a routing bug is less likely to leak identities.
*Caveat:* On a **listen server the host's process holds everything**, so a malicious host can
cheat. Acceptable for friends-only private rooms. Competitive play needs dedicated servers.

### ADR-5: Deterministic seeded RNG (SplitMix64), forked per subsystem
*Why:* Same seed gives the same roles, channels, missions and traces on any runtime (Mono, IL2CPP,
CoreCLR), which makes bugs reproducible. Forking means adding a random call in one subsystem
doesn't reshuffle another. Seeds stay on the server.

### ADR-6: Strict attribution or no credit
*Decision:* Secret mission credit and private "you were in control" observations both use the
router's control-history spans. Any mixed control inside the window counts as ambiguous, and
ambiguity earns nothing. Never invent certainty.

### ADR-7: Traces guarantee ambiguity
*Decision:* Interference traces always include the hijacker and at least one decoy, and decoys are
chosen so the running intersection of all traces keeps at least 2 players. If that's impossible,
no trace is left.
*Why:* The brief requires evidence that helps without solving the puzzle mechanically.

### ADR-8: Physics is not deterministic and isn't treated as such
Rigidbody simulation runs only on the authority. Clients interpolate snapshots. Client-side
ragdoll prediction is deferred until latency measurements show it's needed.

## 3. Body input ownership specification

State per channel: `Owner`, `Pilot`, `Hijacker`, `Source`, `Controller`, `Input`,
`LastMeaningfulActiveTick`. The effective controller is recomputed on **every** change
(hijack start/end, pilot change, connect/disconnect, elimination, phase change):

```
if !InputsEnabled                          -> Frozen, None
elif Hijacker set and Hijacker active      -> Hijacker
elif Owner active and not hijacking        -> Owner
elif Pilot active and not hijacking        -> Pilot
else                                       -> AutomaticAssist, None
```

Packet validation order (first failure wins): known sender → sender active → epoch matches →
sequence strictly increasing → finite numbers and valid channel → ≤ 4 packets per sender per tick →
inputs enabled → sender is the channel's current controller. Axes are clamped to the unit disc.
`Sender` comes from the transport connection, never from the payload.

Reconnection increments the player's `SessionEpoch` and resets their sequence. Packets stamped
with the old epoch are discarded.

`CheckInvariants()` asserts: at most one hijack; frozen while inputs are disabled; no inactive
player drives anything; no hijacker also drives their own channel. The soak test checks this on
every tick of 120 randomized matches.

## 4. Server tick order (Gameplay)

1. Fold in physics reports since the last tick (`Tasks.Update`, `Missions.Update`).
2. **Crew victory check** (before the clock can expire).
3. `Hijack.Tick` (expiry, regeneration), then `ActiveTick++`.
4. Timeout check → Saboteur victory, or NoContest if the Saboteur departed.
5. Meeting schedule (skipped slots still count toward task gates when meetings are cancelled).

## 5. Unity integration plan

| Component (Unity, to build) | Responsibility | Core API used |
|---|---|---|
| `MatchHost : NetworkBehaviour` | Owns `MatchController`, calls `Tick()` in `FixedUpdate` on the server only | `Tick`, `Phase` |
| `InputSampler` (client) | Reads the Input System action map for *this player's* channels, sends unreliable-sequenced packets | `InputPacket` |
| `InputReceiver` (server) | Stamps `Sender` from `OwnerClientId` → `PlayerId`, forwards | `SubmitInput` |
| `RagdollChannelDriver` | Per channel: turns `EffectiveControl` into joint targets and IK goals; strengthens assistance when `Idle`, `AutomaticAssist` or `Frozen` | `Router.GetEffective` |
| `TaskTrigger` volumes | Detect "tomato in bowl" and similar physically, then report | `ReportTaskStep`, `ReportTaskSetback` |
| `IncidentDetector` | Grab-release, breakage, falls, wrong delivery, with the causing channel | `ReportPhysicalEvent` |
| `EventRouter` | Sends each `GameEvent` via `ClientRpc` to exactly its audience | `Log`, `Audience` |
| `PublicStateReplicator` | Phase, timer, task progress, channel owners, pilots: **never roles** | read-only properties |
| `BalanceConfigAsset : ScriptableObject` | Wraps `BalanceConfig` for designers | `BalanceConfig` |

Networking candidates (unverified, choose by benchmark): Netcode for GameObjects plus Unity
Transport, Relay plus Lobby for private rooms, Vivox for voice. Package versions must be checked
in the Unity Package Manager at setup. None are pinned here, so none are invented.

## 6. Testing

- `dotnet test dotnet/OneBrain.sln` runs 86 tests (unit, integration-through-`MatchController`, and
  a randomized soak).
- `dotnet run --project dotnet/OneBrain.Sim` runs a narrated scripted match that prints exactly what
  each client may see.
- Not yet possible: Unity PlayMode tests with physics, multi-client network tests under
  latency/loss, and human playtests.
