# One Brain, Many Idiots: The Impostor Within

> Six players. One body. One traitor. Zero coordination.

An online party game where 4–6 friends each control one body part of a single wobbly character
while doing ordinary jobs (cooking, weddings, deliveries). One player is secretly the **Saboteur**
and can briefly **hijack** someone else's limb, cause an "accident" and let them take the blame.

The game design as currently implemented is summarized in [`Docs/GameDesign.md`](Docs/GameDesign.md).

---

## Current status (honest)

The environment this was built in **cannot run the Unity Editor** (no licensed editor, no GPU,
headless Linux container). Following the brief's own instruction ("complete only the work that can
actually be verified"), this first milestone delivers the **engine-independent, server-authoritative
rules core** together with automated tests, plus design and technical documentation. There is
**no playable build yet** and nothing here proves the game is fun. Only human playtests can do that.

| Area | State | Evidence |
|---|---|---|
| Body-channel input router (ownership, hijack routing, validation, rate limits, epochs) | Implemented, verified | `BodyInputRouterTests`, soak test |
| Role + body-channel assignment (4/5/6 players, anti-streak selection) | Implemented, verified | `RoleAndLobbyTests` |
| Body Hijack (charges, cooldown, regen, protections, cancellation) | Implemented, verified | `HijackTests` |
| Secret sabotage missions with strict attribution | Implemented, verified | `EvidenceAndSecrecyTests` |
| Task system (data-driven, prerequisites, checkpoints, recovery, meeting gates) | Implemented, verified | `TaskTests` |
| Evidence: incident board, private observations, interference traces | Implemented, verified | `EvidenceAndSecrecyTests` |
| Meetings and voting (frozen voter list, strict majority, abstentions) | Implemented, verified | `VotingTests` |
| Match state machine, win resolution, disconnect/reconnect/grace, abort | Implemented, verified | `MatchFlowTests`, soak test |
| Hidden-information routing (event audiences) | Implemented, verified at rules level | `CrewClientsNeverReceiveHiddenRoleInformationBeforeResults` |
| Private lobby room, ready-up, rematch with role history | Implemented, verified | `RoleAndLobbyTests` |
| Kitchen Catastrophe task/mission data | Implemented (data only) | `TaskTests` |
| Compiles under Unity 6's profile (netstandard2.1, C# 9, `noEngineReferences`) | **Assumed, not verified in Unity** | Builds with .NET SDK only |
| Crew personal challenges | Shown in briefing, **not tracked** | Planned |
| Unity project, active-ragdoll physics, character, kitchen scene | **Not started** | Needs a machine with Unity |
| Netcode for GameObjects transport, Relay/Lobby, Vivox voice | **Not started** | Needs Unity + UGS project |
| Spectator cameras, emotes, highlights, replay, cosmetics, UI | **Not started** | Planned |
| Network-condition testing (latency/loss/jitter) | **Not started** | Needs the networked build |
| Human playtests / balance validation | **Not started** | All balance values are untested starting points |

## Repository layout

```
Packages/com.onebrain.core/          Unity package (drop into a Unity 6 project's Packages/ folder)
  Runtime/                           Engine-free rules (asmdef: noEngineReferences = true)
    Body/BodyInputRouter.cs          Who drives each body channel, every tick
    Sabotage/HijackService.cs        Body Hijack rules
    Sabotage/SabotageMissionService.cs
    Tasks/TaskSystem.cs
    Evidence/EvidenceService.cs
    Voting/VotingService.cs
    Match/MatchController.cs         Authoritative state machine; the server loop calls Tick()
    Match/LobbyRoom.cs
    Maps/KitchenCatastrophe.cs       First map's tasks and secret missions
    Config/BalanceConfig.cs          Every tunable number
    Events/GameEvents.cs             Audience-tagged events (the anti-leak contract)
  Tests/Runtime/                     NUnit tests; run in Unity's Test Runner or via dotnet
dotnet/                              .NET projects that compile the same files headlessly
  OneBrain.Core/                     netstandard2.1 library build of Runtime/
  OneBrain.Core.Tests/               Test runner build of Tests/Runtime/
  OneBrain.Sim/                      Narrated headless match (scripted, no physics)
Docs/
  GameDesign.md                      Game design document: rules as implemented, numbers, open questions
  TechnicalDesign.md                 Architecture, authority model, decision records, Unity integration plan
  EdgeCases.md                       Master prompt section 29, case by case, with test names
  KnownIssues.md                     Limitations and design risks found so far
```

## Build and test

Requires the .NET 8 SDK (`apt-get install dotnet-sdk-8.0` on Ubuntu 24.04).

```bash
cd dotnet
dotnet build OneBrain.sln            # warnings are errors for the core library
dotnet test OneBrain.sln             # 86 tests including a 120-match randomized soak
dotnet run --project OneBrain.Sim    # narrated match; optional seed argument: -- 42
```

Last recorded run: `Total tests: 86, Passed: 86` (about 15 s).

## Using the core in Unity (next step, unverified)

1. Create a Unity 6 LTS project (URP template).
2. Copy `Packages/com.onebrain.core` into the project's `Packages/` folder (or reference it with a
   `file:` path in `Packages/manifest.json`). Unity generates the `.meta` files.
3. Open **Window > General > Test Runner** and run the PlayMode/EditMode tests. They are the same
   NUnit files used here. If they fail to compile, record it in `Docs/KnownIssues.md`: Unity
   compatibility has not been verified yet.
4. Build the server-side adapter described in [`Docs/TechnicalDesign.md`](Docs/TechnicalDesign.md#unity-integration-plan).

## Next milestone

Phase 1 of the roadmap: an **offline physics prototype** in Unity. One active-ragdoll character
driven by four local input devices through `BodyInputRouter`, a kitchen greybox with the five
Kitchen Catastrophe tasks wired to `MatchController.ReportTaskStep`, and local hot-seat hijacks.
Exit gate: real people find controlling one body together funny rather than frustrating.
