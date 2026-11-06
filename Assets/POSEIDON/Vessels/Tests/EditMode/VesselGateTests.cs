using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using DeepWater.Sea.Core;
using POSEIDON.Reckoning;
using POSEIDON.Reckoning.Tests;
using POSEIDON.Vessels.Authoring;
using Unity.Burst;
using Unity.Mathematics;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace POSEIDON.Vessels.Tests
{
    /// <summary>
    /// Milestone 1a's five gates on the real assets. Every measurement is logged with a [VESSELS] tag,
    /// so a report quotes the run and not a memory of it.
    /// </summary>
    public class VesselGateTests
    {
        private const string RunPath = "Assets/POSEIDON/Vessels/ScriptableObjects/Profiles/Run.asset";
        private const float Dt = Chronometer.BaseTickMicroseconds / 1000000f;

        private static DestroyerRunSO LoadRun()
        {
            var run = AssetDatabase.LoadAssetAtPath<DestroyerRunSO>(RunPath);
            Assert.IsNotNull(run, $"{RunPath} did not load");
            return run;
        }

        /// <summary>A setup holding one vessel, in a calm sea. No script.</summary>
        private static VesselRunSetup Single(DestroyerRunSO run, VesselProfileSO profile, float heightOffsetM, float heelDeg)
        {
            VesselRunSetup setup = run.BuildSetup();
            VesselDefinition d = profile.Bake(setup.WaterDensity, setup.Gravity);
            setup.Definitions = new[] { d };
            setup.Spawns = new[]
            {
                new VesselSpawn
                {
                    Position = new float3(0f, VesselHullBuilder.RestHeightM(d) + heightOffsetM, 0f),
                    // Heel about the bow axis; positive is starboard down.
                    Rotation = quaternion.RotateZ(-math.radians(heelDeg)),
                },
            };
            return setup;
        }

        private static void IssueCalm(ReckonedVesselRun run)
            => run.World.Issue(0, SeaSystem.GodIssuer, SeaSystem.Id, SeaSystem.SetSeaKind, SeaSystem.SetSeaPayload(0, 0, 0f, 0f, 0f));

        private static float DraftOf(in VesselState s, in VesselHull hull)
            => -(s.Position + math.mul(s.Rotation, hull.KeelFromCom)).y;

        private static float HeelDeg(in VesselState s)
        {
            float3 starboard = math.mul(s.Rotation, new float3(1f, 0f, 0f));
            return -math.degrees(math.asin(math.clamp(starboard.y, -1f, 1f)));
        }

        // Gate 1 ---------------------------------------------------------------------------------

        [Test]
        public void Gate1_Destroyer_FloatsAtDesignDraft() => FloatsAtDraft(LoadRun().destroyer, 0.02f, 240f);

        [Test]
        public void Gate1_Rhib_FloatsAtDesignDraft() => FloatsAtDraft(LoadRun().rhib, 0.02f, 240f);

        private static void FloatsAtDraft(VesselProfileSO profile, float toleranceM, float seconds)
        {
            DestroyerRunSO run = LoadRun();
            // Dropped from 30 cm off, so it has to find its waterline rather than start on it.
            using var r = ReckonedVesselRun.Live(Single(run, profile, 0.3f, 0f), trace: false);
            IssueCalm(r);
            int ticks = (int)(seconds / Dt);
            int window = (int)(30f / Dt);
            double sum = 0;
            float min = float.MaxValue, max = float.MinValue;
            for (int t = 0; t < ticks; t++)
            {
                r.World.Step();
                if (t < ticks - window) continue;
                float d = DraftOf(r.Vessels.StateOf(0), r.Vessels.HullOf(0));
                sum += d;
                min = math.min(min, d);
                max = math.max(max, d);
            }
            float mean = (float)(sum / window);
            float design = profile.designDraftM;
            Debug.Log($"[VESSELS] G1 {profile.name}: design draft {design:0.000} m, mean over last {30f:0} s {mean:0.0000} m, " +
                      $"error {(mean - design) * 100f:+0.00;-0.00} cm, band {min:0.0000} to {max:0.0000} m, tolerance {toleranceM * 100f:0} cm");
            Assert.AreEqual(design, mean, toleranceM, "mean draft");
            Assert.Less(max - min, 2f * toleranceM, "still bobbing at the end of the settle");
        }

        // Gate 2 ---------------------------------------------------------------------------------

        [Test]
        public void Gate2_Destroyer_RollPeriodWithinTenPercentOfImo()
        {
            DestroyerRunSO run = LoadRun();
            VesselProfileSO p = run.destroyer;
            using var r = ReckonedVesselRun.Live(Single(run, p, 0f, 5f), trace: false);
            IssueCalm(r);

            var crossings = new List<float>();
            float previous = HeelDeg(r.Vessels.StateOf(0));
            float time = 0f, maxHeel = 0f, lastPeak = 0f;
            int ticks = (int)(120f / Dt);
            for (int t = 0; t < ticks; t++)
            {
                r.World.Step();
                time += Dt;
                float heel = HeelDeg(r.Vessels.StateOf(0));
                maxHeel = math.max(maxHeel, math.abs(heel));
                // Upward zero crossing, placed by straight-line blend between the two ticks.
                if (previous < 0f && heel >= 0f) crossings.Add(time - Dt + Dt * (-previous) / (heel - previous));
                if (t > ticks - (int)(15f / Dt)) lastPeak = math.max(lastPeak, math.abs(heel));
                previous = heel;
            }
            Assert.GreaterOrEqual(crossings.Count, 4, "too few roll cycles to time");

            int cycles = crossings.Count - 1;
            float measured = (crossings[cycles] - crossings[0]) / cycles;
            float imo = VesselHullBuilder.ImoRollPeriodS(p.lengthM, p.beamM, p.designDraftM, p.metacentricHeightM);
            float inertia = p.gyradiusM.z * p.gyradiusM.z * (1f + p.addedInertiaFraction.z);
            float predicted = 2f * math.PI * math.sqrt(inertia / (run.rules.gravity * p.metacentricHeightM));
            float errorPercent = (measured - imo) / imo * 100f;

            Debug.Log($"[VESSELS] G2 {p.name}: measured roll period {measured:0.000} s over {cycles} cycles from 5 deg in calm water; " +
                      $"IMO {imo:0.000} s; error {errorPercent:+0.0;-0.0} %; undamped theory with added inertia {predicted:0.000} s; heel left at end {lastPeak:0.00} deg");
            Assert.AreEqual(imo, measured, 0.1f * imo, "roll period against IMO");
            Assert.AreEqual(predicted, measured, 0.05f * predicted, "roll period against this hull's own theory");
        }

        // Gate 3 ---------------------------------------------------------------------------------

        [Test]
        public void Gate3_TwoRunsAndReplay_MatchEveryTick_ThroughTheCollision()
        {
            DestroyerRunSO run = LoadRun();
            long ticks = run.DurationTicks;
            VesselRunSetup setup = run.BuildSetup();

            using var first = ReckonedVesselRun.Live(setup);
            run.IssueScript(first.World);
            using var second = ReckonedVesselRun.Live(setup);
            run.IssueScript(second.World);
            for (long t = 0; t < ticks; t++)
            {
                first.World.Step();
                second.World.Step();
            }

            byte[] logBytes = first.World.Log.ToBytes();
            using var replay = ReckonedVesselRun.Replay(setup, logBytes);
            replay.World.StepTo(ticks);

            FixDiffResult twoRuns = FixDiff.Compare(first.Trace, second.Trace);
            FixDiffResult liveReplay = FixDiff.Compare(first.Trace, replay.Trace);
            ContactStats c = first.Vessels.Contacts;
            VesselState rhib = first.Vessels.StateOf(1);

            Debug.Log($"[VESSELS] G3 {ticks} ticks; two runs {twoRuns.Outcome} over {twoRuns.TicksCompared}; live vs replay {liveReplay.Outcome} over {liveReplay.TicksCompared}; " +
                      $"final Fix {first.Trace.WorldFixAt(first.Trace.Count - 1):X16}; Log {first.World.Log.Count} Orders, {logBytes.Length} bytes; " +
                      $"first contact tick {c.FirstContactTick} ({c.FirstContactTick * (double)Dt:0.0} s), {c.ContactTicks} contact ticks, {c.Episodes} touches, " +
                      $"max overlap {c.MaxOverlapM:0.0000} m, max impulse {c.MaxImpulseNs:0} N s; RHIB ends at ({rhib.Position.x:0.0}, {rhib.Position.y:0.00}, {rhib.Position.z:0.0})");

            Assert.AreEqual(FixDiffOutcome.Identical, twoRuns.Outcome, $"two runs parted at tick {twoRuns.Tick} in {twoRuns.SystemName}");
            Assert.AreEqual(FixDiffOutcome.Identical, liveReplay.Outcome, $"replay parted at tick {liveReplay.Tick} in {liveReplay.SystemName}");
            Assert.AreEqual(ticks, twoRuns.TicksCompared);
            Assert.AreEqual(ticks, liveReplay.TicksCompared);
            Assert.GreaterOrEqual(c.FirstContactTick, 0, "the RHIB never reached the destroyer, so no collision was tested");
            Assert.Less(c.MaxOverlapM, 0.111f, "no better than the spike's soft contact (0.111 m)");
        }

        [Test]
        public void Gate3_FixDiff_NamesAPlantedDesync()
        {
            DestroyerRunSO run = LoadRun();
            VesselRunSetup setup = run.BuildSetup();
            const long Plant = 7000;
            const long Ticks = 7200;

            using var clean = ReckonedVesselRun.Live(setup);
            run.IssueScript(clean.World);
            using var bad = ReckonedVesselRun.Live(setup);
            run.IssueScript(bad.World);

            clean.World.StepTo(Ticks);
            bad.World.StepTo(Plant);
            // A millionth of a metre, on a value near 2 m: small enough to be lost by a coarser check.
            bad.Vessels.PlantDesyncForTest(1, 1e-6f);
            bad.World.StepTo(Ticks);

            FixDiffResult diff = FixDiff.Compare(clean.Trace, bad.Trace);
            Debug.Log($"[VESSELS] G3 planted 1e-6 m on the RHIB between ticks {Plant - 1} and {Plant}: {diff.Outcome}, named tick {diff.Tick}, system {diff.SystemName}");
            Assert.AreEqual(FixDiffOutcome.Diverged, diff.Outcome);
            Assert.AreEqual(Plant, diff.Tick);
            Assert.AreEqual(VesselSystem.Id, diff.SystemId);
        }

        [Test]
        public void GoldenFix_OfTheRun_IsUnchanged()
        {
            // Came out the same in separate Editor processes. If this fails with the profiles
            // untouched, the rules or the sea changed behaviour, and saved Logs of this run no longer
            // replay. Change the number only when that is what you mean to do.
            DestroyerRunSO run = LoadRun();
            using var r = ReckonedVesselRun.Live(run.BuildSetup());
            run.IssueScript(r.World);
            r.World.StepTo(run.DurationTicks);
            Assert.AreEqual(GoldenFinalFix, r.Trace.WorldFixAt(r.Trace.Count - 1), $"final Fix {r.Trace.WorldFixAt(r.Trace.Count - 1):X16}");
        }

        private const ulong GoldenFinalFix = 0x1127097898343ECBUL;

        [Test]
        public void SnapshotMidRun_RestoresAndContinuesIdentically()
        {
            DestroyerRunSO run = LoadRun();
            VesselRunSetup setup = run.BuildSetup();
            long ticks = run.DurationTicks;
            // Mid-fade, so the save has to carry both baked sets, and before the collision.
            const long Save = 3100;

            using var whole = ReckonedVesselRun.Live(setup);
            run.IssueScript(whole.World);
            whole.World.StepTo(Save);
            byte[] snapshot = whole.World.SaveSnapshot();
            byte[] log = whole.World.Log.ToBytes();
            whole.World.StepTo(ticks);

            using var resumed = ReckonedVesselRun.Replay(setup, log);
            resumed.World.RestoreSnapshot(snapshot);
            // A restore clears the trace, because the old one describes a run this world no longer is.
            FixTrace resumedTrace = resumed.World.StartTrace();
            resumed.World.StepTo(ticks);

            FixDiffResult diff = FixDiff.Compare(whole.Trace, resumedTrace);
            Debug.Log($"[VESSELS] snapshot at {Save} ({snapshot.Length} bytes): {diff.Outcome} over {diff.TicksCompared} ticks through the collision");
            Assert.AreEqual(FixDiffOutcome.Identical, diff.Outcome, $"parted at tick {diff.Tick} in {diff.SystemName}");
            Assert.AreEqual(ticks - Save, diff.TicksCompared);
            Assert.AreEqual(whole.Vessels.Contacts.MaxOverlapM, resumed.Vessels.Contacts.MaxOverlapM);
        }

        [Test]
        public void Replay_RefusesALogFromAnotherScenario()
        {
            DestroyerRunSO run = LoadRun();
            VesselRunSetup setup = run.BuildSetup();
            byte[] log;
            using (var live = ReckonedVesselRun.Live(setup)) log = live.World.Log.ToBytes();

            VesselRunSetup other = run.BuildSetup();
            other.Contact.Friction += 0.1f;
            Assert.Throws<InvalidOperationException>(() => ReckonedVesselRun.Replay(other, log));
        }

        // Contact under load ---------------------------------------------------------------------

        // The demo's hit is one clean bounce, which flatters a speculative solver. These push harder.

        [Test]
        public void Contact_RhibAtFullThrottle_PinnedAgainstARollingHull_InHeavySea()
        {
            DestroyerRunSO run = LoadRun();
            VesselRunSetup setup = run.BuildSetup();
            setup.Spawns[1].Position.x = 30f;
            using var r = ReckonedVesselRun.Live(setup, trace: false);
            r.World.Issue(0, SeaSystem.GodIssuer, SeaSystem.Id, SeaSystem.SetSeaKind, SeaSystem.SetSeaPayload(6, 3, 45f, 110f, 0f));
            r.World.Issue(0, VesselSystem.HelmIssuer, VesselSystem.Id, VesselSystem.SetDriveKind, VesselSystem.SetDrivePayload(1, 1f, 0f));
            r.World.StepTo((long)(120f / Dt));
            ReportContact("RHIB pinned, full throttle, Douglas 6, 120 s", r);
            Assert.Less(r.Vessels.Contacts.MaxOverlapM, 0.111f, "worse than the spike's soft contact");
            AssertFinite(r);
        }

        [Test]
        public void Contact_TwoDestroyersClosingBroadside_InRoughSea()
        {
            DestroyerRunSO run = LoadRun();
            VesselRunSetup probe = run.BuildSetup();
            VesselDefinition second = run.destroyer.Bake(probe.WaterDensity, probe.Gravity);
            VesselRunSetup setup = run.BuildSetup(new[] { second }, new[]
            {
                new VesselSpawn
                {
                    Position = new float3(-40f, VesselHullBuilder.RestHeightM(second), 0f),
                    Rotation = quaternion.identity,
                    LinearVelocity = new float3(3f, 0f, 0f),
                },
            });
            using var r = ReckonedVesselRun.Live(setup, trace: false);
            r.World.Issue(0, SeaSystem.GodIssuer, SeaSystem.Id, SeaSystem.SetSeaKind, SeaSystem.SetSeaPayload(5, 3, 45f, 110f, 0f));
            r.World.StepTo((long)(60f / Dt));
            ReportContact("two destroyers broadside at 3 m/s, Douglas 5, 60 s", r);
            Assert.Greater(r.Vessels.Contacts.ContactTicks, 0, "they never touched");
            Assert.Less(r.Vessels.Contacts.MaxOverlapM, 0.111f, "worse than the spike's soft contact");
            AssertFinite(r);
        }

        [Test]
        public void Contact_RhibAt30MetresPerSecond_DoesNotTunnel()
        {
            DestroyerRunSO run = LoadRun();
            VesselRunSetup setup = run.BuildSetup();
            setup.Spawns[1].Position.x = 40f;
            setup.Spawns[1].LinearVelocity = new float3(-30f, 0f, 0f);
            using var r = ReckonedVesselRun.Live(setup, trace: false);
            IssueCalm(r);
            r.World.StepTo((long)(5f / Dt));
            ReportContact("RHIB at 30 m/s, calm, 5 s", r);
            Assert.Greater(r.Vessels.StateOf(1).Position.x, 8f, "the RHIB went through the hull");
            Assert.Less(r.Vessels.Contacts.MaxOverlapM, 0.111f, "worse than the spike's soft contact");
            AssertFinite(r);
        }

        private static void ReportContact(string what, ReckonedVesselRun r)
        {
            ContactStats c = r.Vessels.Contacts;
            VesselState rhib = r.Vessels.StateOf(1);
            float3 up = math.mul(rhib.Rotation, new float3(0f, 1f, 0f));
            Debug.Log($"[VESSELS] contact: {what}: max overlap {c.MaxOverlapM:0.0000} m, {c.ContactTicks} contact ticks, {c.Episodes} touches, max impulse {c.MaxImpulseNs:0} N s; " +
                      $"vessel 1 ends at ({rhib.Position.x:0.0}, {rhib.Position.y:0.00}, {rhib.Position.z:0.0}), upright {up.y:0.00}");
        }

        private static void AssertFinite(ReckonedVesselRun r)
        {
            for (int v = 0; v < r.Vessels.VesselCount; v++)
            {
                VesselState s = r.Vessels.StateOf(v);
                Assert.IsTrue(math.all(math.isfinite(s.Position)) && math.all(math.isfinite(s.LinearVelocity)), $"vessel {v} blew up");
                Assert.Less(math.length(s.LinearVelocity), 60f, $"vessel {v} was thrown at {math.length(s.LinearVelocity)} m/s");
            }
        }

        // Gate 4 ---------------------------------------------------------------------------------

        [Test]
        public void Gate4_TickCost_FourHulls_InBudget()
        {
            DestroyerRunSO run = LoadRun();
            const double BudgetMs = 0.6;

            // Sandbox scale: the run's two hulls plus a second destroyer and a second RHIB, side by
            // side and away from the collision, in the run's own rising sea.
            VesselRunSetup probe = run.BuildSetup();
            VesselDefinition ship2 = run.destroyer.Bake(probe.WaterDensity, probe.Gravity);
            VesselDefinition boat2 = run.rhib.Bake(probe.WaterDensity, probe.Gravity);
            VesselRunSetup setup = run.BuildSetup(new[] { ship2, boat2 }, new[]
            {
                new VesselSpawn { Position = new float3(-200f, VesselHullBuilder.RestHeightM(ship2), 0f), Rotation = quaternion.identity },
                new VesselSpawn { Position = new float3(-300f, VesselHullBuilder.RestHeightM(boat2), 0f), Rotation = quaternion.identity },
            });

            using var r = ReckonedVesselRun.Live(setup, trace: false);
            run.IssueScript(r.World);

            long ticks = run.DurationTicks;
            var clock = new Stopwatch();
            var costs = new List<double>((int)ticks);
            var bakeCosts = new List<double>();
            var orderTicks = new HashSet<long>();
            for (int i = 0; i < r.World.Log.Count; i++) orderTicks.Add(r.World.Log[i].Tick);

            for (long t = 0; t < ticks; t++)
            {
                clock.Restart();
                r.World.Step();
                clock.Stop();
                double ms = clock.Elapsed.TotalMilliseconds;
                if (orderTicks.Contains(t)) bakeCosts.Add(ms);
                else costs.Add(ms);
            }

            // The first second warms up the jobs, so it is not what a run costs.
            List<double> settled = costs.Skip(50).OrderBy(x => x).ToList();
            double mean = settled.Average();
            double median = settled[settled.Count / 2];
            double p99 = settled[(int)(settled.Count * 0.99)];
            double worst = settled[settled.Count - 1];
            string safety = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobDebuggerEnabled ? "on" : "off";

            Debug.Log($"[VESSELS] G4 {r.Vessels.VesselCount} hulls, {r.Vessels.ProbeCount} probes, {r.Sea.Sea.ActiveComponentCount} wave components at end; " +
                      $"{settled.Count} ticks; mean {mean:0.000} ms, median {median:0.000} ms, 99th percentile {p99:0.000} ms, worst {worst:0.000} ms; " +
                      $"budget {BudgetMs} ms; Order ticks (sea bakes) {string.Join(", ", bakeCosts.Select(x => x.ToString("0.0")))} ms; " +
                      $"Editor batchmode, Burst {(BurstCompiler.IsEnabled ? "on" : "off")}, job debugger {safety}, Stopwatch, not Profiler; contacts {r.Vessels.Contacts.ContactTicks}");
            Assert.Less(mean, BudgetMs, "mean tick cost");
        }

        // Gate 5 ---------------------------------------------------------------------------------

        [Test]
        public void Gate5_BannedApiGuard_PassesOnTheVesselsAssembly()
        {
            BannedApiGuard.Report report = BannedApiGuard.Scan(typeof(VesselSystem).Assembly);
            Debug.Log($"[VESSELS] G5 POSEIDON.Vessels: {report.TypesScanned} types, {report.MethodsScanned} method bodies, {report.ReferencesChecked} references, {report.Violations.Count} violations");
            Assert.Greater(report.MethodsScanned, 20, "the guard looked at too little to mean anything");
            Assert.IsEmpty(report.Violations, string.Join("\n", report.Violations));
        }

        /// <summary>
        /// Not a gate: Sea State is not a new assembly and has its own MonoBehaviours. This reports what
        /// the guard would say about the part a reckoned run actually calls, so the risk is on the record.
        /// </summary>
        [Test]
        public void Report_GuardOnTheSeaCoreARunCalls()
        {
            BannedApiGuard.Report report = BannedApiGuard.Scan(
                typeof(SeaSimulation), typeof(SeaBaker), typeof(SeaClock), typeof(BuoyancyModel),
                typeof(SeaFieldPacked), typeof(WaveSpectrum), typeof(SpectrumSampleJob), typeof(SeaFrameBuildJob), typeof(SeaQueryJob));
            Debug.Log($"[VESSELS] sea core guard report: {report.MethodsScanned} method bodies, {report.Violations.Count} violations" +
                      (report.Violations.Count > 0 ? ":\n" + string.Join("\n", report.Violations.Take(30)) : ""));
            Assert.Greater(report.MethodsScanned, 0);
        }

        [Test]
        public void Burst_IsOn_ForTheseMeasurements()
        {
            Assert.IsTrue(BurstCompiler.IsEnabled, "Burst is off, so math.sin and friends fall back to System.Math and the numbers above do not describe a real run");
        }
    }
}
