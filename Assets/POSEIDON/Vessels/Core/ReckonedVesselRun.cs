using System;
using POSEIDON.Reckoning;

namespace POSEIDON.Vessels
{
    /// <summary>Everything a vessel run starts from. Read at setup, never during a run.</summary>
    public sealed class VesselRunSetup
    {
        public SeaStateTable SeaTable;
        public float SeaLevel;
        public int InverseIterations;
        public float WaterDensity;
        public float Gravity;
        public ContactSettings Contact;
        public VesselDefinition[] Definitions;
        public VesselSpawn[] Spawns;
        public ulong ScenarioSeed;
        public string BuildId;
    }

    /// <summary>
    /// A world holding the sea and the vessels, in written order. The same class runs live and replays:
    /// the only difference is whether the Log is new or read back from bytes.
    /// </summary>
    public sealed class ReckonedVesselRun : IDisposable
    {
        private bool _disposed;

        public ReckonedWorld World { get; }
        public SeaSystem Sea { get; }
        public VesselSystem Vessels { get; }
        public FixTrace Trace { get; }

        private ReckonedVesselRun(VesselRunSetup setup, OrderLog log, bool trace)
        {
            World = new ReckonedWorld(log);
            Sea = new SeaSystem(setup.SeaTable, setup.SeaLevel, setup.InverseIterations);
            Vessels = new VesselSystem(Sea.Sea, setup.Definitions, setup.Spawns, setup.Contact, setup.WaterDensity, setup.Gravity);
            World.Register(Sea, Watch.EveryTicks(1));
            World.Register(Vessels, Watch.EveryTicks(1));
            if (trace) Trace = World.StartTrace();
        }

        /// <summary>A new run with an empty Log, to give Orders to.</summary>
        public static ReckonedVesselRun Live(VesselRunSetup setup, bool trace = true)
            => new ReckonedVesselRun(setup, new OrderLog(ScenarioHash(setup), setup.ScenarioSeed, setup.BuildId), trace);

        /// <summary>
        /// A run driven by a saved Log. Refuses a Log made for a different scenario, because that would
        /// replay into a different sea or different hulls and call the mismatch a desync.
        /// </summary>
        public static ReckonedVesselRun Replay(VesselRunSetup setup, byte[] logBytes, bool trace = true)
        {
            OrderLog log = OrderLog.FromBytes(logBytes);
            ulong expected = ScenarioHash(setup);
            if (log.ScenarioHash != expected)
                throw new InvalidOperationException($"This Log was made for scenario {log.ScenarioHash:X16}; the setup is {expected:X16}.");
            return new ReckonedVesselRun(setup, log, trace);
        }

        /// <summary>A fingerprint of everything fixed at the start: sea table, hulls, spawns, contact rule.</summary>
        public static ulong ScenarioHash(VesselRunSetup s)
        {
            FixHasher h = FixHasher.Start();
            s.SeaTable.AddTo(ref h);
            AddFloat(ref h, s.SeaLevel);
            h.AddInt(s.InverseIterations);
            AddFloat(ref h, s.WaterDensity);
            AddFloat(ref h, s.Gravity);
            AddFloat(ref h, s.Contact.SpeculativeBandM);
            AddFloat(ref h, s.Contact.SlopM);
            AddFloat(ref h, s.Contact.OverlapCorrectionPerTick);
            AddFloat(ref h, s.Contact.MaxCorrectionSpeedMs);
            AddFloat(ref h, s.Contact.Restitution);
            AddFloat(ref h, s.Contact.RestitutionMinSpeedMs);
            AddFloat(ref h, s.Contact.Friction);
            h.AddInt(s.Contact.SolverIterations);
            for (int v = 0; v < s.Definitions.Length; v++)
            {
                BoxHullSpec spec = s.Definitions[v].Spec;
                AddFloat(ref h, spec.LengthM);
                AddFloat(ref h, spec.BeamM);
                AddFloat(ref h, spec.HeightM);
                AddFloat(ref h, spec.DraftM);
                AddFloat(ref h, spec.MassKg);
                AddFloat(ref h, spec.MetacentricHeightM);
                AddFloat3(ref h, spec.GyradiusM);
                AddFloat3(ref h, spec.AddedMassFraction);
                AddFloat3(ref h, spec.AddedInertiaFraction);
                h.AddInt(spec.ProbesAcross);
                h.AddInt(spec.ProbesAlong);
                AddFloat(ref h, spec.HeaveDampingRatio);
                AddFloat(ref h, spec.QuadraticDragCd);
                AddFloat3(ref h, spec.DragAxisScale);
                AddFloat(ref h, spec.MaxThrustN);
                AddFloat(ref h, spec.MaxYawMomentNm);
                VesselSpawn spawn = s.Spawns[v];
                AddFloat3(ref h, spawn.Position);
                AddFloat(ref h, spawn.Rotation.value.x);
                AddFloat(ref h, spawn.Rotation.value.y);
                AddFloat(ref h, spawn.Rotation.value.z);
                AddFloat(ref h, spawn.Rotation.value.w);
                AddFloat3(ref h, spawn.LinearVelocity);
                AddFloat3(ref h, spawn.AngularVelocity);
            }
            return h.Value;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Vessels.Dispose();
            Sea.Dispose();
        }

        private static void AddFloat(ref FixHasher h, float value) => h.AddUInt(Unity.Mathematics.math.asuint(value));

        private static void AddFloat3(ref FixHasher h, Unity.Mathematics.float3 v)
        {
            AddFloat(ref h, v.x);
            AddFloat(ref h, v.y);
            AddFloat(ref h, v.z);
        }
    }
}
