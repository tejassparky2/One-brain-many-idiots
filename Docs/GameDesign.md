# Game Design Document: One Brain, Many Idiots

This document records the game **as the rules core currently implements it**. Every number is
an untested starting point taken from the original brief; all of them live in `BalanceConfig`.
Items marked *(planned)* are designed but not implemented.

## 1. Pitch

4–6 friends share one ragdoll character, one body part each, and try to finish everyday jobs in
8 minutes. One of them is secretly the Saboteur, who can briefly hijack another player's limb.
The central question of every match: *"Is my friend this bad at the game, or are they trying to
make us lose?"*

Priorities: fun > fair rules > responsive controls > multiplayer stability > replayability >
visuals > more content.

## 2. Body channels

| Players | Assignment |
|---|---|
| 4 | One limb each (Left Arm, Right Arm, Left Leg, Right Leg). Head and Torso on automatic assistance. |
| 5 | One limb each, and the fifth player drives Head + Torso together. |
| 6 | One channel each. |

Who gets which slot is shuffled each match. Role and channel assignment use separate random
streams, so the Saboteur can land on any channel.

Each channel receives a 2D intent axis plus `Grab` and `Action` buttons. What those do (reach,
step, look, lean) is the physics layer's job. The rules layer guarantees that **each channel has
exactly one effective controller at every moment**, with this precedence:

`Frozen (meetings/results)` > `Hijacker` > `Owner` > `Pilot (teammate on a vacated channel)` > `Automatic assistance`

When control changes hands, motion intent is zeroed and **grip is kept**, so a hand holding the
cake doesn't let go just because authority moved.

Idle detection: a human-driven channel with no meaningful input for 8 s is flagged `Idle`, and
physics should blend in assistance. The rule is identical for Crew and Saboteur, so assistance
never reveals a role.

## 3. Roles

- **Crew**: finish every required task before the active mission timer (8:00) expires.
- **Saboteur** (exactly one): make the timer run out. Same body controls as everyone, plus Body
  Hijack and secret missions.

Selection is weighted. A player's weight is `1 / (1 + times Saboteur in last 3 matches)`, halved
again for last match's Saboteur. No weight is ever zero, so a repeat is rare but never ruled out.

Briefings are the same event type for both roles, with the same number of objective lines (one
main + `SecretMissionsPerMatch`), so the briefing's shape doesn't reveal the role.

## 4. Body Hijack

| Parameter | Value |
|---|---|
| Duration | 2.5 s |
| Cooldown (from hijack end) | 40 s |
| Starting / max charges | 1 / 2 |
| Regeneration | +1 charge per 90 s of active time while below max |
| Initial protection | first 30 s of active time |
| Victim protection | the same player can't be hijacked again for 30 s |
| Simultaneous hijacks | 1 |
| Bonus charges from missions | max 1 per match, never above capacity |

Rules:
- Only human-driven channels (Owner or Pilot) that aren't the Saboteur's own can be targeted.
- While hijacking, the Saboteur's own channel(s) fall back to automatic assistance. **This is a
  known tell. See KnownIssues D1.**
- The victim privately gets "your Right Arm is being overridden" and later "control restored",
  with no attacker information. Nobody else is notified.
- Meetings cancel an active hijack. Meeting time advances neither cooldown nor regeneration.
- A disconnected Saboteur's hijacks are suspended. If the Saboteur is removed or departs, hijacks
  are disabled permanently.
- Ceiling: a Saboteur who hijacks at every legal moment gets **6 hijacks per match, 7 with the
  bonus** (verified by `MaximumHijacksPerMatchMatchesDesignEstimate`).

## 5. Secret missions

Each match, the Saboteur is dealt up to 2 missions that are possible on the map and not already
expired. A mission activates when its task unlocks and expires when the opportunity is gone.

Credit requires the Saboteur to have been the **sole** effective controller of the channel that
physically caused the event, for the whole 1.0 s attribution window. Mixed control, unattributed
events and assisted channels earn nothing. Reward: +100 sabotage score and +1 hijack charge
(subject to the bonus limits above). Missions can never decide the match.

Kitchen missions: drop the tomato, fumble the knife, spill the soup pot, drop the soup bowl,
deliver to the wrong customer.

## 6. Tasks (Kitchen Catastrophe)

```
gather_ingredients ──> chop_vegetables ──> cook_soup ──> serve_customer (unlocks after meeting slot 1)
clean_station (parallel, available from the start)
```

Each task has ordered steps, reported by server-side physics triggers. Setbacks roll a task back
to its last checkpoint and put it in `Recovery` for a few seconds (respawn time). Completed tasks
are immutable, so the Saboteur can never erase finished work.

## 7. Evidence

1. **Public incident board.** At each meeting: every confirmed physical incident since the last
   meeting, e.g. `00:42 - onion released by Right Arm`. It reports facts only, never "sabotage".
2. **Private observations.** For each incident on a channel, that channel's owner privately learns
   whether they alone were driving it during the attribution window.
3. **Interference traces.** Each hijack has a 60% chance to leave a trace: "interference near
   03:20 originated from one of Asha, Chidi, Dana". The Saboteur is always included, with 1–2
   innocent decoys, and the time is rounded to 10 s. Decoys are chosen so that **the intersection
   of all traces never narrows to a single player**. Traces narrow the field; the vote still has
   to settle it.

## 8. Meetings and voting

- Scheduled at 2:30 and 5:30 of active time: 30 s discussion, 15 s voting, 5 s resolution. The
  mission clock is paused throughout.
- Eligible voters are frozen at meeting start (players connected and not eliminated). Votes can be
  changed (limit 10), self-votes are forbidden, the latest vote counts, and non-voters abstain.
- Removal needs **strictly more than half of the frozen voter count** (4 players: 3, 5: 3, 6: 4).
  Ties or pluralities remove nobody.
- Removed Saboteur: control revoked, hijacks and missions disabled, revealed, future meetings
  cancelled. The mission continues.
- Removed innocent: revealed as innocent, their channel goes to assistance, and any active
  teammate may **pilot** the vacated channel (one extra channel at most, released at will).
- The finale task unlocks after the first meeting slot has passed, whether the meeting was held or
  skipped, so every normal match includes a vote.

## 9. Winning

- Crew: every required task complete. Evaluated **before** the timeout on the same tick.
- Saboteur: active timer reaches 8:00 with tasks remaining (also if the Saboteur was removed
  after doing enough damage).
- Saboteur disconnects: 45 s grace with hijacks suspended. After that the Saboteur is revealed as
  departed, meetings stop, and the match finishes cooperatively and **unranked**. A timeout then
  is `NoContest`, not a Saboteur win.
- Host leaves: `Aborted`. All crew gone: `Aborted`.
- Results trigger exactly once, and nothing is processed afterwards.

## 10. Open design questions for playtesting

- Does the Saboteur's assisted limb during a hijack give them away? (KnownIssues D1)
- Is a 60% trace chance with 2–3 candidates the right amount of evidence?
- Does every channel stay busy? Legs may be idle during stationary tasks such as chopping.
- With 4 players, is Torso/Head automatic assistance good enough, or should one limb player also
  steer the head?
- Is 2.5 s long enough to cause a believable accident? Is 40 s of cooldown too long to matter?
