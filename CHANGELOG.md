# Changelog

## [1.0.0] - 2026-11-28

### Added
First release.

**Save states**
- F5 saves the scene's state, F9 loads the latest and pauses on it, and Play From Latest State starts Play Mode from it.
- Captures every field of your own MonoBehaviours, Transforms, Rigidbodies, Animators, `Random` state and, with the Entities package, every entity. Spawned objects are re-created from their prefabs.
- A coverage report lists anything a capture could not save.

**Recording and the timeline**
- A rolling buffer of the last 30 seconds: poses every frame, keyframes every 0.5 s, logs and markers, and Input System events.
- The Timeline window scrubs the buffer, re-simulates frames so breakpoints hit, and resumes play from a re-simulated frame, edits included.
- The Inspector shows the state at the shown frame. Value graphs plot any captured number under the timeline, and ghosts show recorded paths in the Scene view.
- Find Divergence stops at the first frame that differs from the recording, within a tolerance you set.

**Analysis**
- Compare Recordings shows two recordings side by side, with metrics, graphs, ranked possible issues and a field-by-field state diff, and exports Markdown, CSV and JSON.
- Branches: every load of a save state is kept as a branch that replays the first run's frame steps, so runs from one state can be compared frame by frame.
- The Metrics window shows frame time, recorder cost, GC allocations and your own `Blackbox.Metric` values live, with budgets.
- Watches save or pause when a condition becomes true; error capture saves the buffer when an exception is logged.

**Testing**
- `Blackbox.Load`, `Blackbox.RunFrames`, `Blackbox.Replay`, `BlackboxAssert.Matches` and `BlackboxAssert.NoDivergence` turn captures into tests. Generate Test From Save State writes the start of one.
- Failed tests that loaded a capture are written to a Markdown report for CI, optionally with a bug bundle each.

**Control**
- Feature toggles and presets (Off, Save states only, Lightweight, Full and your own), with project defaults and per-developer settings. Switched off, Blackbox removes its per-frame hooks.
- Network capture modes for networked games, with any networking library.
- Bug bundles from the editor and from development builds (`BLACKBOX_BUILD_CAPTURE`).
- Optional gzip compression for saved files, and JSON export of any capture.

**Formats**
- `.snap` format 4 and `.bbrec` format 4. Files from earlier formats still load; each serializer carries its own version.
