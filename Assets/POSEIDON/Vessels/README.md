# POSEIDON Vessels

The vessels rule pack: six-axis hull motion on the POSEIDON.Reckoning core, with Sea State's CPU
sea on the same clock. This is phase 1, milestone 1a, "a replayable destroyer run". Open
`Examples/Scenes/DestroyerRun.unity` and press Play.

## What the demo does

A destroyer-sized hull and a RHIB sit in a sea that rises from Douglas 2 to Douglas 5 over 240 s.
At 100 s the RHIB runs at the destroyer's beam and hits it at 142.4 s. The panel has Pause, 1x, 4x
and 16x, and **Replay the Log**, which builds a second world from the Log's bytes and shows the live
and replay Fix tick by tick. The hulls are grey and orange placeholder boxes and the sea is a plain
CPU mesh of the same waves the hulls float on. It is not Sea State's HDRP water.

## Layout

| Folder | What | Assembly |
|---|---|---|
| `Core/` | `SeaSystem`, `VesselSystem`, hull builder, `ReckonedVesselRun` | `POSEIDON.Vessels` (reckoned, guarded) |
| `Modules/` | The Burst jobs: probe loads, integrator, contact solver | `POSEIDON.Vessels` |
| `ScriptableObjects/` | Hull profiles, rules, the run's script | `POSEIDON.Vessels.Authoring` |
| `Examples/` | Driver, sea view, demo scene | `POSEIDON.Vessels.Examples` |
| `Editor/` | Scene builder (POSEIDON > Vessels > Build Destroyer Run Scene) | `POSEIDON.Vessels.Editor` |
| `Tests/` | EditMode gates, PlayMode scene run | `POSEIDON.Vessels.Tests`, `.PlayTests` |

One tick runs Orders, then the sea, then the hull probe loads, velocities, contacts and poses, then
the Fix. Sea changes come only from Orders, labelled with the god-role issuer until METOC wind growth
replaces them.

## Why this contact solver

Decision: our own sequential impulse solver, with Unity Physics used only for the distance query.

- **Rejected, Unity Physics' solver for contact pairs.** Its `MotionVelocity` holds one inverse mass
  per body. It could not see that a ship is heavier to heave than to surge, which is why the spike
  chose this integrator (variant B). A collision is where that error would be largest.
- **Rejected, the spike's spring and damper.** It lets hulls overlap by design (0.111 m).
- **Chosen.** Impulses go through the same per-axis masses and inertias as the wave loads. Hulls
  within a 1 m band get a speculative constraint: they may close the gap this tick and no more, so
  they arrive touching rather than overlapped. Pairs run in a fixed order for a fixed number of
  iterations, on one thread, in Burst deterministic mode.

Limits: one contact point per pair, which is the closest point of two boxes. There is no broadphase,
only a sphere test on every pair, which is fine for sandbox scale and not for a fleet. Hulls take no
contact damage.

## Results

Run 2026-11-05: Unity 6000.4.11f1, Windows x64, Editor, Burst on. **Verified** on this one machine.

| Gate | Pass mark | Measured |
|---|---|---|
| 1. Floats at design draft | within 2 cm | Destroyer 6.5230 m of 6.523; RHIB 0.4500 m of 0.450; error under 0.01 cm |
| 2. Roll period | within 10 % of IMO | 11.614 s against IMO 10.833 s, +7.2 %. Own theory 11.523 s |
| 3. Identical Fixes | every tick, through the collision | Two runs and live vs replay identical over 12,000 ticks |
| 3. Fix-diff | catches a planted desync | 1e-6 m on the RHIB named at exact tick 7000, system Vessels |
| 4. Tick cost, 4 hulls | 0.6 ms or less | Mean 0.155 ms, 99th percentile 0.326 ms |
| 5. Banned-API guard | no violations | 23 types, 87 method bodies, 0 violations |

Final Fix `1127097898343ECB`, the same in separate Editor processes and pinned by a test.

**Tick cost detail.** 468 probes, 64 wave components at the end, 11,943 ticks. Worst tick 0.596 ms
in one run and 6.751 ms in another, so a stall can happen. A tick that bakes a new sea costs about
3 ms. These are one-off Stopwatch timings in batchmode with the job debugger on, not Profiler
numbers and not a Player.

**Overlap** (spike: 0.111 m):

| Case | Max overlap | Contact ticks | Touches |
|---|---|---|---|
| The demo's hit, about 7 m/s | 0.0000 m | 1 | 1 |
| RHIB at full throttle against the hull, Douglas 6, 120 s | 0.0251 m | 2,759 | 88 |
| Two destroyers broadside at 3 m/s, Douglas 5 | 0.0153 m | 71 | 5 |
| RHIB at 30 m/s, calm | 0.0000 m, no tunnelling | 1 | 1 |

The full-throttle RHIB is not held in place: it scrapes along the hull and eventually gets away.

**Also tested.** A snapshot at tick 3100, mid-fade, restores and matches for 8,900 ticks through the
collision. A Log from another scenario is refused. The scene ran in Play Mode, in batchmode and in a
windowed Editor: ticks per real second were 50, 201 and about 800 at 1x, 4x and 16x, and the replay
matched on 12,000 of 12,000 ticks.

## Authored and approximate

- **The destroyer is an equivalent box.** Mass, draft, length, beam, gyradii and GM come from
  General Quarters' DDG-51 profile, copied with provenance in the asset. GM there is itself AUTHORED,
  because the real figure is not public. A fill factor on the probe columns keeps mass and draft true.
  KB (3.26 m against 3.916) and BM differ from the real form, so she matches by GM, not by shape.
- **AUTHORED:** added mass and inertia fractions, drag axis scales, thrust and yaw moment, all contact
  tuning, every RHIB number, the scenario script.
- **The roll gate is partly set by authored numbers.** GM and the 0.15 added inertia fraction decide
  the +7.2 %. The gate shows the motion follows those numbers. It does not show that they are DDG-51's.

## Not tested, not enforced

- **Another machine, a Player, IL2CPP.** Those are where floating point could still differ. The final
  Fix above is the first number to compare.
- **The guard does not read `Unity.Mathematics`.** `math.sin` and friends are allowed by it, and they
  fall back to `System.Math` outside Burst. Hull ticks use no trig. The sea's Burst jobs use it
  in deterministic mode. Setup uses it once for the RHIB's heading, and the result goes into the
  scenario hash.
- **Sea State is not guarded as a whole.** It holds MonoBehaviours. A scan of the core types a run
  calls found 0 violations in 59 method bodies, but that list is hand-picked.
- **The Fix pins the sea by time, fade and bake hash**, not by hashing the live wave field each tick.
- **Added mass has no coupling or Munk moments.** Wind growth, wakes and the sandbox toy are later
  milestones.

## Running the tests

```bash
Unity.exe -batchmode -nographics -projectPath "<project>" -runTests -testPlatform EditMode -assemblyNames POSEIDON.Vessels.Tests -testResults results.xml -logFile editor.log
```

Use `-testPlatform PlayMode -assemblyNames POSEIDON.Vessels.PlayTests` for the scene run. Numbers
appear in the log, tagged `[VESSELS]`.
