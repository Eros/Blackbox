# Blackbox

Blackbox records what your game is doing while you play, so you can go back to it later.

Hit F5 and the current state of the scene is saved. Hit F9 and you're back there, and you can keep playing from that point. Leave the recorder running and you can scrub back through the last 30 seconds, re-run them frame by frame with breakpoints, and save the stretch that went wrong as a file someone else can open. Any of these files can be loaded in a test, so a bug you caught once becomes a test that fails until it's fixed.

Requires Unity 6000.3 or newer.

Licensed under the Standard Unity Asset Store EULA.

## Installing

1. Get Blackbox from its [Asset Store page](https://assetstore.unity.com/packages/tools/blackbox-6648493) and add it to your assets.
2. In Unity, open Window > Package Manager and choose My Assets.
3. Select Blackbox, click Download, then Install.

To try it straight away, import the Drone Yard sample from the Package Manager (Blackbox > Samples). Drones in it should be recycled when their fuel runs out, but they get stranded. The on-screen guide walks you through finding out why with save states, the timeline and a watch. The sample uses URP materials. In a Built-in render pipeline project the drones and ground appear pink, but everything else works.

## Using it in the editor

| Key or menu | What it does |
|---|---|
| F5 | Save the current state |
| F9 | Load the latest saved state and pause on it, so you can change things before playing on |
| F8 | Save a bug bundle |
| Tools > Blackbox > Timeline | Scrub, replay and re-simulate the recording |
| Tools > Blackbox > Quick Actions | A panel beside the Inspector with the buttons above, plus recorder cost and coverage |
| Tools > Blackbox > Watches | Conditions that save or pause when they become true |
| Tools > Blackbox > Compare Recordings | See where two recordings of the same play went different ways |
| Save State button | On the main toolbar, next to Play |

Everything gets written to a `Captures` folder next to `Assets`.

Unity 6.3 and later hide toolbar buttons from packages until you turn them on. Blackbox turns its Save State button on once, the first time it loads. If you hide it and want it back, open the main toolbar's menu (right-click an empty part of the toolbar) and tick Blackbox > Save State.

### The timeline

In Playback mode, clicking or dragging on the timeline shows that frame straight away, without running any game code. In Re-simulate mode, Blackbox goes back to the nearest keyframe and runs real frames up to the one you picked, so your breakpoints hit.

- **The Inspector follows the timeline.** While you scrub, it shows the state at that frame and says which keyframe the fields came from. It's read-only there, because the next scrub would undo your edits. Once you've re-simulated to a frame you can change any field and press Resume Here to play on from your change. A "Resumed from frame N" marker shows where.
- **Value graphs.** Right-click an object's name and pick a field to graph it under the timeline. Several fields can share a lane, and a lane can show a threshold line. Fields are captured with each keyframe, so a graph has one point per keyframe. The tooltip gives the minimum, the maximum and the first sharp change.
- **Ghosts.** Turn on Ghosts and select objects in the scene. The Scene view shows where each one was at the shown frame, the path it took around it, and a dotted line when the live object has drifted from its recorded place. The number next to the button is how many frames of path to draw either side.
- **Find Divergence.** Re-runs from the shown frame and stops at the first frame where anything leaves its recorded path or a captured field changes. The Tolerance field next to it sets how big a difference counts. Physics bodies drift a little after a restore, so scenes with physics need about 0.01.

### Branches

Every time you load a save state, the play that follows is kept as a branch: `<state> #1`, `#2` and so on. The last four are kept until you leave Play Mode. Each later branch runs on the same frame steps as the first and takes its keyframes on the same frames, so any difference between them comes from what you changed, not from how fast the editor happened to run.

To compare two branches, use Compare Last Two Branches in the Quick Actions panel, or the Branch buttons in Compare Recordings. Branches are compared frame by frame.

### Metrics

Tools > Blackbox > Metrics opens a window beside the timeline. It shows frame time, the recorder's own cost, GC allocations and tracked objects, plus anything you report yourself:

```csharp
Blackbox.Metric("enemies alive", enemies.Count);
```

Each metric gets a sparkline. While you scrub, the window shows the values at the shown frame. Give a metric a budget and it turns red whenever it's over. Metrics are saved with recordings, and Compare Recordings lists and graphs each metric both recordings have.

### Switching things off

The Features section of the Quick Actions panel switches each part of Blackbox on or off: the recorder, keyframes, input recording, markers, error capture, watches, metrics, Entities capture and network capture. The presets set them all at once:

| Preset | What runs |
|---|---|
| Off | Nothing; saving and loading states still work when you ask |
| Save states only | No buffer; Blackbox only captures when you save |
| Lightweight | A buffer of poses and markers, without keyframes, input or metrics. Scrubbing still works; re-simulation needs keyframes |
| Full | Everything |

Your switches are yours: they live in `UserSettings`, so turning something off doesn't change it for the rest of the team. The project defaults, and any presets you save for the team, live in `ProjectSettings`. Use Project Defaults puts your switches back to the team's.

"Blackbox on" turns the whole thing off, from the panel, the Blackbox button on the toolbar, or Ctrl+Alt+B. Off, it removes its per-frame hooks, so it costs nothing. From code:

```csharp
Blackbox.ApplyPreset(BlackboxPreset.Lightweight);
Blackbox.SetEnabled(BlackboxFeature.InputRecording, false);
Blackbox.Active = false;
```

### Networked games

Blackbox works with any networking library. Tell it this process's role when a session starts and ends:

```csharp
Blackbox.SetNetworkSession(NetworkRole.Host, peerId);
Blackbox.SetNetworkSession(NetworkRole.None);   // after leaving
```

Network capture in the Quick Actions panel decides which peers record and save: every peer (Off), only the local player's client, every client, or only the host or server. Each capture records the mode, role and peer it came from (`snapshot.Network`). Nothing is restored while a session is live; load networked captures offline.

Blackbox needs to know which objects are which from one session to the next, so it puts a `SnapshotId` on every scene root and prefab root when you save them. You don't have to do anything yourself, and prefab instances you spawn carry theirs with them. Spawning through `Blackbox.Spawn(prefab)` also remembers which prefab it came from, so a restore can bring the object back after it's been destroyed.

## Using it from code

```csharp
using Nerdova.Blackbox;

Blackbox.SaveState("before-boss");        // capture and write before-boss.snap
yield return Blackbox.LoadState("before-boss");

Blackbox.Mark("boss phase 2");            // a named marker on the timeline
var path = Blackbox.SaveRecording();      // write the last 30 seconds to a .bbrec

Watches.Add("fell through floor", () => player.position.y < -50f);
yield return BugBundle.Save("Boss stops attacking after the roar");
```

The recorder keeps `Recorder.BufferSeconds` of play (30 by default) and takes a full keyframe every `Recorder.KeyframeSeconds` (0.5 by default). `ErrorCapture` saves the recording by itself whenever an exception is logged, once per distinct error.

### What gets captured

- Transforms, Rigidbodies, Rigidbody2Ds and Animators.
- Every field on your own MonoBehaviours, including private ones, plus lists, dictionaries, sets, arrays, structs and plain classes. Shared references stay shared and cycles are fine.
- Entities (every world, every chunk), when the Entities package is installed.
- Time scale, fixed timestep and `Random` state.

While Blackbox is running, `UnityEngine.Random` only moves when your own code draws from it. Other code draws from it too: the Entities package at every frame, and the editor while paused. Blackbox undoes those draws, so a restored state plays out the same way every time. The catch is that your game gets a different, equally random, sequence than it would without Blackbox.

Some things can't be captured, and Blackbox says so instead of guessing. Every capture comes with a coverage report listing what it couldn't save, so check the Quick Actions panel or the console after your first capture. The usual gaps:

- Delegates, events and native handles are skipped.
- Components from Unity packages (URP, UI, TextMeshPro) keep only their enabled state.
- Animator transitions that are halfway through come back as the state they were heading from.
- PhysX contact state can't be restored, so bodies that are touching can drift slightly after a restore.

Use `[NoSnapshot]` to leave a field out, `[Snapshot]` to include a property, and `ISnapshotable` for anything the automatic capture can't reach. That includes managers outside the scene: register them with `Blackbox.Register("score", manager)`. If something needs to rebuild a cache after its state comes back, implement `ISnapshotRestoredListener`. `Blackbox.Filter` keeps whole scenes, objects, components or fields out of captures.

## Turning captures into tests

```csharp
[UnityTest]
public IEnumerator BossDiesAtZeroHealth()
{
    yield return Blackbox.Load("Captures/boss-at-1hp.snap");
    yield return Blackbox.RunFrames(60);
    Assert.IsTrue(boss == null);
}

[UnityTest]
public IEnumerator ReplayMatchesRecording()
{
    yield return BlackboxAssert.NoDivergence("Captures/boss-fight.bbrec");
}
```

`Blackbox.Load` loads the scenes a capture needs and restores it. `Blackbox.Replay` re-runs a recording with its original frame times and input. `BlackboxAssert.Matches` compares the live game against a capture, field by field. Tools > Blackbox > Generate Test From Save State writes the loading half of a test like the first one, and leaves the assertion for you to fill in.

When a test fails after loading a capture, Blackbox writes `Blackbox-test-report.md` listing which fields were wrong. Set `BLACKBOX_REPORT_DIR` to put it in your CI artifacts folder, and `BLACKBOX_REPORT_BUNDLES=1` to save a bug bundle for each failure as well.

## In builds

Add the `BLACKBOX_BUILD_CAPTURE` scripting define to a development build and it records from the first scene. With the Input System installed, testers can press F8 to save a bug bundle. Builds without the define compile none of this.

Release builds never run the recorder: Blackbox stays switched off there, with no per-frame hooks, and leaves `UnityEngine.Random` alone. The API still compiles, so your calls to `Blackbox.Mark` and the like can stay in; saving and loading states still work when called.

## File formats

Blackbox writes three kinds of file. `.snap` and `.bbrec` are its own binary formats. `.bbbundle` is an ordinary zip.

Both binary formats are designed to be read by later versions of Blackbox. Each starts with a four-byte tag and a version number. Everything after that is length-prefixed, so a reader can skip over anything it doesn't recognise. Each component also carries the version of the serializer that wrote it, so one serializer can change without affecting the others. Files from every earlier format still load. Strings are .NET's usual length-prefixed UTF-8.

Turn on Compress saved files in the Quick Actions panel (or set `Blackbox.CompressFiles`) to gzip files on disk. Compressed and plain files both load either way. Tools > Blackbox > Export Save State As JSON, the JSON button in the timeline, and `snapshot.ToJson()` write any capture as readable JSON, for code reviews or scripts.

### `.snap`: a save state

One moment of the game: everything needed to put the scene back exactly as it was.

| Part | What's in it |
|---|---|
| Header | Tag `BBOX`, format version, Unity version, product name, the play session it was taken in, capture name, time, and (from format 4) the network capture mode, role and peer |
| Scenes | The scenes that were loaded, so a restore can load any that are missing |
| Filtered keys | Objects left out by `Blackbox.Filter`, which a restore leaves alone |
| Time | Frame count and game time (for reference), time scale, fixed timestep, `Random` state |
| Systems | Each `Blackbox.Register` entry, written by its own `ISnapshotable` |
| Sections | Module data, such as Entities |
| Roots | Each object with a `SnapshotId`: its key, name, prefab, scene and parent, then every child in its hierarchy with its active flag and components. Each component is its type, whether it was enabled, and a block of data written by the matching serializer |
| Object pool | Shared objects and collections referenced by fields, written once each |
| Name table | Every type name, field name and path, written once. Everything above refers to them by number, which keeps files small |
| Coverage | What couldn't be captured, in plain sentences |
| Footer | Where the name table and coverage start, so tools can read them without walking the whole file |

A short example, a scene with one player:

```
BBOX  v4  "6000.4.0f1"  "MyGame"  session 9f2c…  "before-boss"  2026-11-26 21:14  network off
scenes:    Level1 (Assets/Scenes/Level1.unity)
time:      frame 1842, 30.7 s, timeScale 1, fixedDeltaTime 0.02
roots:     Player  key 3a91…e0c2  prefab b41f…
             Transform      position (4, 0, -2)  rotation (0, 0.38, 0, 0.92)  scale (1, 1, 1)
             PlayerHealth   _health = 75   _inventory = pool #0
pool:      #0 List<string> { "key", "potion" }
names:     Level1, Player, UnityEngine.Transform, Game.PlayerHealth, _health, _inventory, …
coverage:  none
```

Restoring objects that only exist in memory, like a material created at runtime, only works in the play session the file was taken in. That's what the session in the header is for. In a later session those references come back empty and the coverage report says so.

### `.bbrec`: a recording

A stretch of play, usually the recorder's last 30 seconds. It's built from keyframes, which are full `.snap` captures, plus a light record of every frame in between.

| Part | What's in it |
|---|---|
| Header | Tag `BBRC` and format version |
| Keyframes | For each one: the frame number, a complete `.snap`, and where the frame sat between physics steps (so re-simulation steps physics on the same frames) |
| Frames | For each frame: frame number, delta time (scaled and unscaled), time scale, game time, how many physics steps ran, and which poses belong to it |
| Poses | Position and rotation of every tracked object, every frame |
| Tracks | One per tracked object: its key, name, scene, and the first and last frame it was seen |
| Markers | Logs, warnings, errors, `Blackbox.Mark` labels and scene loads, each tied to a frame |
| Coverage | The coverage report from the first keyframe |
| Traces | Module data, such as Input System events, which re-simulation feeds back in. A reader without that module skips them |
| Metrics | From format 4: each metric's name and its value on every recorded frame |

A short example, two frames of the same scene:

```
BBRC  v4
keyframes:  frame 1800  <complete .snap>  physics phase 0.0083
frames:     1800  dt 0.0167  timeScale 1  t 30.700  1 physics step  poses 0–0
            1801  dt 0.0167  timeScale 1  t 30.717  1 physics step  poses 1–1
poses:      Player (4.00, 0, -2.00)   Player (4.05, 0, -2.00)
tracks:     Player  key 3a91…e0c2  Level1  frames 1800–1801
markers:    1801  Error  "NullReferenceException … at Game.Boss.Update ()"
traces:     InputSystem  <raw input events per frame, device states per keyframe>
```

Scrubbing restores the nearest keyframe and places objects from the poses, without running any game code. Re-simulating restores the keyframe and then runs real frames with the recorded times and input, which is why your breakpoints hit. `Blackbox.ReplayingFrame` tells you which recorded frame is running, if you want a conditional breakpoint.

Most of a recording's size is its keyframes. Sixty keyframes of a 220 KB scene come to about 13 MB before any poses or input.

### `.bbbundle`: a bug report

A zip with everything needed to look into a bug somewhere else. Rename it to `.zip` to look inside, or open it with Tools > Blackbox > Open Bug Bundle.

| File | What's in it |
|---|---|
| `recording.bbrec` | The recorder's buffer, input included |
| `state.snap` | A capture taken when the bundle was saved |
| `log.txt` | The last 500 log messages, with stack traces for errors |
| `info.json` | Product and Unity version, platform, OS, device, CPU, memory, GPU, screen size, loaded scenes, time |
| `screenshot.png` | The frame it was saved on (missing in batch mode) |
| `note.txt` | The note, if one was given |
