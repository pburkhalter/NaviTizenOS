# Port handover notes

What the finished packages left open (the orchestrator's memo; docs/port-plan.md stays the plan). Every package of
P00–P30 is merged; P31 (Spotify in Navi) and P32 (Tailscale) were not built (S1 and S2 said no, docs/parity.md).
Remove a note once it is done.

## Open

- **TV time.** Run on a TV so far: S4's player probe (docs/research/player-tizen.md §9), the hotfix `939ef8c`, the
  Q60R's first measurements of 2026-11-28 (acfc945, fd95c2a), the Frame's framefix (be19d33, ee8a15d, ea134bd) and the
  Live-TV deep link. The ship-readiness review's fix round (2026-11-28) added its device checks (developer token,
  pairing without raising, the player's key names, crash-safe callbacks, the live cards' steps, memory, the phone page's
  cross-site rule, HA over https). Every check is in **docs/device-checks.md**, in the order of one session (the owner's go):
  S3's look and text, the measurement round (P29, with the first openings: `tools/measure.py tv <ip> --first`), the
  player, the service and API, inputs and pages. With the shader checked, set `Glass.ShaderByDefault = true`.
- **Owner's call (standalone, 2026-11-27):** Tizen's live TV is a source of category `live` and Ansehen's Live-TV
  (device cards, OK switches like a console); Android shows such a source only in Quellen and the wizard. Whether
  Android's Live-TV should also offer a live source where no live TV plugin is ready is open.
- **API state's `focused`:** Tizen writes the focused item's description (the view's `Name` where it keeps Android's
  contentDescription, else its first text) into ui.json after every key and focus move, and when a label set from data
  changes under the focus (`Ui.Describe`: the live cards, the now-playing card; the recycling cells after each
  bind). A new item whose label comes with data uses `Ui.Describe` too.
- **Android to-dos from the parity review (2026-11-28):** none left — Android adopted Tizen's rate limits, admin hash,
  phone-page hardening, `start` check, argument checks, Musik's failure view and remote-only Samsung pairing in the same
  round (docs/parity.md). Same for the person, done differently: a large weather picture is scaled at save on Android and decoded at the card's
  size on Tizen.
- **Owner's calls from the review (2026-11-28):** MIT for both repos (done); the name „Navi“ and the fairy stay; the
  subpages stay as they are; open: a tall console picture for Spielen's art card (both apps keep the design's art: the
  consoles' cards are wide logo cards).
- **The reference shots** (`tools/reference_shots.py`, docs/parity.md → Reference shots): no gap and no question left;
  re-run them when Android's reference shots are retaken (`python3 -I tools/reference_shots.py all`, ≈ 30 min, port
  8801).

## From perf1 (first openings) — for every later view and the TV round
- A new view a page opens often: `Likely(() => new XPage(this))` in its screen's constructor (`again: true` when it
  opens its own kind), a constructor without requests or listeners (it runs in an idle step long before the view
  shows), list rows it keeps itself via `GrowAhead`. Recycling views defer their pool by themselves.
- A view a page opens is registered `near` (one OK from its first view: built for every page) or not (built while its
  page shows, dropped ten minutes after it last showed). Spielen's sheets come in calm steps (texts, then the games'
  row a card a step).
- TV round: `python3 -I tools/measure.py tv <tv-ip> --first` (docs/measure.md → First openings); /diag `slowUi`
  names every UI-thread section over 16 ms by origin (UiGuard: posts, steps, keys, prebuild, binders, config listeners,
  cache answers, pictures) — the list to work from after the round.
- The UI thread does no file I/O any more but: the start's wait for the plugins (`Services.Ready.Wait`, by design),
  DALi's own work (a label's layout when `NaturalSize` is asked: the subpages' buttons measure with DALi, the pages
  with Roboto's tables), a shape never made before where `Shapes.Get` is not used (it is baked where it is first asked;
  the shapes of earlier runs are known from `Shapes.Warm`).
