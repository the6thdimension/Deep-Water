using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;
using DeepWater.Sea.Core;
using POSEIDON.Reckoning;

[assembly: InternalsVisibleTo("POSEIDON.Vessels.Tests")]

namespace POSEIDON.Vessels
{
    /// <summary>
    /// Six-axis hull motion on the Chronometer: Sea State's probes give the loads, our own integrator
    /// moves the hulls with per-axis added mass and inertia and a gyroscopic term, and Unity Physics is
    /// used only to measure the distance between hulls. The spike's variant B, plus a real contact rule.
    ///
    /// Register it after <see cref="SeaSystem"/>, so it reads this tick's waves.
    /// Holds native memory and collider blobs, so it must be disposed.
    /// </summary>
    public sealed class VesselSystem : IReckonedSystem, IDisposable
    {
        public const uint Id = 20;

        /// <summary>The helm: ordinary crew input, not a god-role override.</summary>
        public const uint HelmIssuer = 2;

        public const ushort SetDriveKind = 1;

        /// <summary>Cause rule id recorded when two hulls first touch.</summary>
        public const uint FirstContactRule = 2001;

        private const float StepSeconds = Chronometer.BaseTickMicroseconds / 1000000f;

        private readonly SeaSimulation _sea;
        private readonly float _waterDensity;
        private readonly float _gravity;
        private readonly ContactSettings _contact;
        private readonly int _pairCount;

        private NativeArray<VesselHull> _hulls;
        private NativeArray<BuoyancyProbe> _probes;
        private NativeArray<int> _probeVessel;
        private NativeArray<VesselState> _states;
        private NativeArray<VesselDrive> _drives;
        private NativeArray<float3x2> _probeLoads;
        private NativeArray<BlobAssetReference<Collider>> _colliders;
        private NativeArray<byte> _pairTouching;
        private NativeArray<ContactStats> _stats;
        private bool _disposed;

        public VesselSystem(SeaSimulation sea, VesselDefinition[] definitions, VesselSpawn[] spawns,
            in ContactSettings contact, float waterDensity, float gravity)
        {
            _sea = sea ?? throw new ArgumentNullException(nameof(sea));
            if (definitions == null || spawns == null || definitions.Length != spawns.Length || definitions.Length == 0)
                throw new ArgumentException("A vessel system needs at least one definition, and one spawn per definition.");
            if (contact.SolverIterations < 1)
                throw new ArgumentException("The contact rule needs at least one solver iteration.");

            _contact = contact;
            _waterDensity = waterDensity;
            _gravity = gravity;

            int n = definitions.Length;
            int probeCount = 0;
            foreach (VesselDefinition d in definitions) probeCount += d.Probes.Length;

            _hulls = new NativeArray<VesselHull>(n, Allocator.Persistent);
            _probes = new NativeArray<BuoyancyProbe>(probeCount, Allocator.Persistent);
            _probeVessel = new NativeArray<int>(probeCount, Allocator.Persistent);
            _states = new NativeArray<VesselState>(n, Allocator.Persistent);
            _drives = new NativeArray<VesselDrive>(n, Allocator.Persistent);
            _probeLoads = new NativeArray<float3x2>(probeCount, Allocator.Persistent);
            _colliders = new NativeArray<BlobAssetReference<Collider>>(n, Allocator.Persistent);
            _pairCount = n * (n - 1) / 2;
            _pairTouching = new NativeArray<byte>(_pairCount, Allocator.Persistent);
            _stats = new NativeArray<ContactStats>(1, Allocator.Persistent);
            _stats[0] = new ContactStats { FirstContactTick = -1 };

            int next = 0;
            for (int v = 0; v < n; v++)
            {
                VesselHull hull = definitions[v].Hull;
                hull.ProbeStart = next;
                hull.ProbeCount = definitions[v].Probes.Length;
                _hulls[v] = hull;
                foreach (BuoyancyProbe probe in definitions[v].Probes)
                {
                    _probes[next] = probe;
                    _probeVessel[next] = v;
                    next++;
                }

                VesselSpawn spawn = spawns[v];
                _states[v] = new VesselState
                {
                    Position = spawn.Position,
                    Rotation = spawn.Rotation,
                    LinearVelocity = spawn.LinearVelocity,
                    AngularVelocity = spawn.AngularVelocity,
                };

                _colliders[v] = BoxCollider.Create(new BoxGeometry
                {
                    Center = hull.BoxCentreFromCom,
                    Orientation = quaternion.identity,
                    Size = hull.BoxSize,
                    BevelRadius = 0.05f,
                }, CollisionFilter.Default);
            }
        }

        public uint SystemId => Id;
        public string Name => "Vessels";

        public int VesselCount => _states.Length;
        public int ProbeCount => _probes.Length;
        public VesselState StateOf(int vessel) => _states[vessel];
        public VesselHull HullOf(int vessel) => _hulls[vessel];
        public VesselDrive DriveOf(int vessel) => _drives[vessel];
        public ContactStats Contacts => _stats[0];

        /// <summary>Payload of a SetDrive Order.</summary>
        public static byte[] SetDrivePayload(int vessel, float throttle, float rudder)
        {
            var writer = new StateWriter(12);
            writer.WriteInt(vessel);
            writer.WriteUInt(math.asuint(throttle));
            writer.WriteUInt(math.asuint(rudder));
            return writer.ToArray();
        }

        public void ApplyOrder(in Order order, TickContext context)
        {
            if (order.Kind != SetDriveKind)
                throw new InvalidOperationException($"Vessels has no Order of kind {order.Kind} (tick {order.Tick}).");

            StateReader reader = order.OpenPayload();
            int vessel = reader.ReadInt();
            if (vessel < 0 || vessel >= _drives.Length)
                throw new InvalidOperationException($"SetDrive at tick {order.Tick} names vessel {vessel}; there are {_drives.Length}.");

            _drives[vessel] = new VesselDrive
            {
                Throttle = math.clamp(math.asfloat(reader.ReadUInt()), -1f, 1f),
                Rudder = math.clamp(math.asfloat(reader.ReadUInt()), -1f, 1f),
            };
        }

        public void OnEvent(in ScheduledEvent scheduledEvent, TickContext context)
            => throw new InvalidOperationException($"Vessels schedules no events, but got one for tick {scheduledEvent.Tick}.");

        public void Step(TickContext context)
        {
            int episodesBefore = _stats[0].Episodes;

            new VesselProbeJob
            {
                Groups = _sea.PhysicsGroups,
                GroupCount = _sea.PhysicsGroupCount,
                SeaLevel = _sea.SeaLevel,
                InverseIterations = _sea.InverseIterations,
                WaterDensity = _waterDensity,
                Gravity = _gravity,
                Probes = _probes,
                ProbeVessel = _probeVessel,
                States = _states,
                Hulls = _hulls,
                Output = _probeLoads,
            }.Schedule(_probes.Length, 32).Complete();

            new VesselStepJob
            {
                States = _states,
                Hulls = _hulls,
                Drives = _drives,
                Colliders = _colliders,
                ProbeLoads = _probeLoads,
                PairTouching = _pairTouching,
                Stats = _stats,
                Contact = _contact,
                Dt = StepSeconds,
                Gravity = _gravity,
                Tick = context.Tick,
            }.Run();

            ContactStats stats = _stats[0];
            if (stats.Episodes > episodesBefore)
            {
                context.RecordCause(new CauseRecord(context.Tick, FirstContactRule, 0,
                    new[] { new CauseNumber("largest impulse so far N s", stats.MaxImpulseNs), new CauseNumber("touches so far", stats.Episodes) },
                    new[] { CauseLink.ToScenario() }));
            }
        }

        public void WriteFix(ref FixHasher hasher)
        {
            for (int v = 0; v < _states.Length; v++)
            {
                VesselState s = _states[v];
                Add(ref hasher, s.Position);
                Add(ref hasher, s.Rotation.value);
                Add(ref hasher, s.LinearVelocity);
                Add(ref hasher, s.AngularVelocity);
                VesselDrive d = _drives[v];
                hasher.AddUInt(math.asuint(d.Throttle));
                hasher.AddUInt(math.asuint(d.Rudder));
            }
            ContactStats stats = _stats[0];
            hasher.AddInt(stats.ContactTicks);
            hasher.AddInt(stats.Episodes);
            hasher.AddLong(stats.FirstContactTick);
            hasher.AddUInt(math.asuint(stats.MaxOverlapM));
            hasher.AddUInt(math.asuint(stats.MaxImpulseNs));
            for (int p = 0; p < _pairTouching.Length; p++) hasher.AddByte(_pairTouching[p]);
        }

        public void SaveState(StateWriter writer)
        {
            writer.WriteInt(_states.Length);
            for (int v = 0; v < _states.Length; v++)
            {
                VesselState s = _states[v];
                Write(writer, s.Position);
                Write(writer, s.Rotation.value);
                Write(writer, s.LinearVelocity);
                Write(writer, s.AngularVelocity);
                VesselDrive d = _drives[v];
                writer.WriteUInt(math.asuint(d.Throttle));
                writer.WriteUInt(math.asuint(d.Rudder));
            }
            ContactStats stats = _stats[0];
            writer.WriteInt(stats.ContactTicks);
            writer.WriteInt(stats.Episodes);
            writer.WriteLong(stats.FirstContactTick);
            writer.WriteUInt(math.asuint(stats.MaxOverlapM));
            writer.WriteUInt(math.asuint(stats.MaxImpulseNs));
            for (int p = 0; p < _pairTouching.Length; p++) writer.WriteByte(_pairTouching[p]);
        }

        public void RestoreState(StateReader reader)
        {
            int count = reader.ReadInt();
            if (count != _states.Length)
                throw new ReckoningFormatException($"The save holds {count} vessels; this world has {_states.Length}.");
            for (int v = 0; v < count; v++)
            {
                _states[v] = new VesselState
                {
                    Position = ReadFloat3(reader),
                    Rotation = new quaternion(ReadFloat4(reader)),
                    LinearVelocity = ReadFloat3(reader),
                    AngularVelocity = ReadFloat3(reader),
                };
                _drives[v] = new VesselDrive { Throttle = math.asfloat(reader.ReadUInt()), Rudder = math.asfloat(reader.ReadUInt()) };
            }
            _stats[0] = new ContactStats
            {
                ContactTicks = reader.ReadInt(),
                Episodes = reader.ReadInt(),
                FirstContactTick = reader.ReadLong(),
                MaxOverlapM = math.asfloat(reader.ReadUInt()),
                MaxImpulseNs = math.asfloat(reader.ReadUInt()),
            };
            for (int p = 0; p < _pairTouching.Length; p++) _pairTouching[p] = reader.ReadByte();
        }

        /// <summary>
        /// Test only: change a hull with no Order, which is exactly what a real desync looks like. The
        /// Log stays the same and only the Fix can tell.
        /// </summary>
        internal void PlantDesyncForTest(int vessel, float heightM)
        {
            VesselState s = _states[vessel];
            s.Position.y += heightM;
            _states[vessel] = s;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int v = 0; v < _colliders.Length; v++) _colliders[v].Dispose();
            _colliders.Dispose();
            _hulls.Dispose();
            _probes.Dispose();
            _probeVessel.Dispose();
            _states.Dispose();
            _drives.Dispose();
            _probeLoads.Dispose();
            _pairTouching.Dispose();
            _stats.Dispose();
        }

        private static void Add(ref FixHasher h, float3 v)
        {
            h.AddUInt(math.asuint(v.x));
            h.AddUInt(math.asuint(v.y));
            h.AddUInt(math.asuint(v.z));
        }

        private static void Add(ref FixHasher h, float4 v)
        {
            h.AddUInt(math.asuint(v.x));
            h.AddUInt(math.asuint(v.y));
            h.AddUInt(math.asuint(v.z));
            h.AddUInt(math.asuint(v.w));
        }

        private static void Write(StateWriter w, float3 v)
        {
            w.WriteUInt(math.asuint(v.x));
            w.WriteUInt(math.asuint(v.y));
            w.WriteUInt(math.asuint(v.z));
        }

        private static void Write(StateWriter w, float4 v)
        {
            w.WriteUInt(math.asuint(v.x));
            w.WriteUInt(math.asuint(v.y));
            w.WriteUInt(math.asuint(v.z));
            w.WriteUInt(math.asuint(v.w));
        }

        private static float3 ReadFloat3(StateReader r)
            => new float3(math.asfloat(r.ReadUInt()), math.asfloat(r.ReadUInt()), math.asfloat(r.ReadUInt()));

        private static float4 ReadFloat4(StateReader r)
            => new float4(math.asfloat(r.ReadUInt()), math.asfloat(r.ReadUInt()), math.asfloat(r.ReadUInt()), math.asfloat(r.ReadUInt()));
    }
}
