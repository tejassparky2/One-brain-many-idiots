# Edge-case analysis (master prompt section 29)

"Rules" means enforced by the rules core and covered by the named test. "Physics" means it depends
on the not-yet-built Unity layer; the expected behavior is specified, but nothing verifies it yet.

| Case | Expected behavior | Status / test |
|---|---|---|
| Saboteur controls a leg and refuses to walk | After 8 s without meaningful input the channel is flagged `Idle` and physics blends in assisted stepping. The rule is identical for every role. | Rules: `IdleChannelIsFlaggedForAssistanceUnderIdenticalRules`. Physics response: not built |
| Head player constantly looks backwards | Every player keeps an independent camera; the head only drives the character's head and inspection tools. | Physics/camera: not built |
| Both arms grab the same object | Both grips are valid; the object is held two-handed. If the hands pull apart, the joint breaks at a force limit. | Physics: not built |
| Saboteur hijacks an arm holding a critical object | Grip state carries over at transfer, so nothing drops by itself. Only the hijacker's release input can drop it. | `ControlTransferKeepsGripButZeroesMotion` |
| Meeting begins during a hijack | The hijack is cancelled with `MeetingStarted`, the victim is notified that control is restored, cooldown starts, and all channels freeze. | `MeetingCancelsHijackAndDoesNotAdvanceCooldownOrRegen` |
| Saboteur voted out during a pending action | Hijack cancelled, abilities disabled, charges set to 0, channel to assistance, inputs rejected. | `EliminatedSaboteurCannotInterfere` |
| Two innocents wrongly removed | Each channel goes to assistance or a teammate pilots it; voting thresholds shrink; tasks stay completable. | `IncorrectAccusationRemovesInnocentAndSaboteurStaysActive`, `TeammateCanPilotVacatedChannel`, soak |
| Every required object falls out of the map | Out-of-bounds objects respawn at a recovery point; the task enters `Recovery` and returns to its checkpoint. | Rules: `SetbackRollsBackToCheckpointAndRecovers`. Respawn: not built |
| Character trapped under furniture | Stuck detector moves the character to the nearest validated position; task progress is kept. | Physics: not built |
| Player disconnects while holding an object | Channel goes to assistance with grip kept; after the 45 s grace the player departs and the channel stays assisted or is piloted. | `HijackVictimDisconnectEndsHijack`, soak |
| Saboteur disconnects | Hijack cancelled and suspended. On reconnect within grace, everything is restored and the briefing re-sent. After grace: departure revealed, meetings stop, match becomes cooperative and unranked. | `SaboteurDisconnectSuspendsHijacksAndReconnectRestores`, `SaboteurDepartureAfterGraceMakesMatchUnranked` |
| Reconnecting client sends outdated inputs | Old-epoch packets get `StaleEpoch`; the sequence restarts with the new epoch. | `ReconnectingClientsOutdatedInputsAreDiscarded` |
| Task completes on the final tick | Crew victory is evaluated before the timeout within the same tick. | `TaskCompletedOnTheFinalTickBeatsTimeout` |
| Client submits unauthorized commands | Inputs for others' channels: `NotController`; crew hijack: `NotSaboteur`; votes outside voting: `NotVotingStage`; garbage numbers rejected; floods rate-limited. | Router, Hijack and Voting tests, soak |
| Players never use voice chat | Quick pings and text chat (planned); incident board and traces still carry evidence. | Not built |
| Players deliberately refuse to cooperate | Idle assistance, bounded forces, recoverable tasks; worst case the Saboteur wins on time. | Partly rules; physics not built |
| Automatic assistance stronger than a skilled human | Assistance must be tuned weaker than a competent player: measure task times for assisted vs human channels. | Playtest metric, not measured |
| A single clue reveals the Saboteur immediately | Every trace has at least 2 candidates and the intersection of all traces never shrinks below 2. | `TracesAlwaysContainTheSaboteurAndNeverPinpointThem` (60 seeds, more than 100 traces) |
| Players never obtain meaningful evidence | Incident board always lists physical facts; victims always learn privately they were overridden; traces at 60%. Whether that's *enough* is a playtest question. | `VictimIsToldOfOverrideButNotByWhom` |
| Spectators attempt to interfere | Eliminated players' inputs, votes and hijacks are all rejected; spectator events use a separate audience. | `IncorrectAccusation…`, `EliminatedSaboteurCannotInterfere` |
| Match ends while messages are in transit | Late inputs, votes, hijacks, task reports, disconnects and aborts are ignored; the result object never changes. | `ResultTriggersOnceAndLateMessagesAreIgnored` |
| Network lag imitating a hijack | Disconnects emit `PlayerConnectionEvent`, never `ControlOverriddenEvent`. | `NetworkLossNeverLooksLikeAHijack` |
