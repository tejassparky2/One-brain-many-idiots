# Known issues and risks

## Environment limitations
- **E1. Not compiled by Unity.** The core is built with the .NET 8 SDK against netstandard2.1 and
  C# 9 to match Unity 6's profile. It has not been opened in a Unity Editor, and the asmdef files
  have not been loaded by Unity.
- **E2. No physics, networking, UI, art or audio exists yet.** Everything "funny" is still unproven.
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

## Security notes
- **S1. Listen-server hosts can see hidden state.** Fine for friends-only private rooms; dedicated
  servers are required before any ranked or public play.
- **S2.** `PlayerId` must come from the transport's authenticated connection. Any adapter that
  reads the sender from the payload breaks the security model.

## Test-suite notes
- Soak outcome ratios (for example, Saboteur victory in 80 of 120 chaotic matches) come from
  random bots and are **not balance data**.
