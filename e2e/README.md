# Browser end-to-end tests

Real browser clients (headless Chromium through Playwright) play against a real server.

```bash
# terminal 1: Turbo mode makes matches 60 s long so a full match fits in a test
ONEBRAIN_TURBO=1 dotnet run --project ../dotnet/OneBrain.Server

# terminal 2
npm install
npx playwright install chromium
BASE_URL=http://localhost:5080/ npm test
```

Screenshots are written to `e2e/out/` (or `OUT_DIR`). The tests read client state through
`window.__onebrain` and drive the game only through keyboard, mouse and DOM clicks.

- `four-clients.js`: four separate browser contexts. Covers the lobby and ready-up, role briefings
  (exactly one Saboteur), two leg players walking the body with WASD, a mouse grab of the carrot, a
  number-key hijack (only the victim is warned, only the Saboteur's client shows the Saboteur panel, and
  the Saboteur drives the stolen channel), the meeting board, parallel voting, and results revealing the
  Saboteur on every client, then back to the lobby with no page errors.
- `local-spectator-resume.js`: two people on one screen plus two bots (the second player moves with
  IJKL), a spectator joining mid-match, and a page refresh that resumes the same seat with its briefing.

Software WebGL is slow with several pages open, so the walking loop taps keys near its target, and votes
are cast in parallel to fit Turbo's 8-second voting window.
