using System;
using Unity.Mathematics;
using DeepWater.Sea.Core;
using POSEIDON.Reckoning;

namespace POSEIDON.Vessels
{
    /// <summary>
    /// Sea State's CPU sea on the Chronometer. A thin adapter: all the wave work stays in
    /// <see cref="SeaSimulation"/>, which never needed a MonoBehaviour. This class adds what a
    /// reckoned system owes: step from the tick, change only through Orders, and put its state in the
    /// Fix and the save.
    ///
    /// Run it first in the written order, so everything after it sees this tick's waves.
    /// </summary>
    public sealed class SeaSystem : IReckonedSystem, IDisposable
    {
        public const uint Id = 10;

        /// <summary>
        /// The issuer of a god-role override. METOC wind growth will replace these Orders later; until
        /// then this label says plainly that the sea was changed by hand, not by weather.
        /// </summary>
        public const uint GodIssuer = 1;

        public const ushort SetSeaKind = 1;

        private const double StepSeconds = Chronometer.BaseTickMicroseconds / 1000000.0;

        private readonly SeaStateTable _table;
        private readonly SeaSimulation _sea;
        private ulong _bakeHash;
        private bool _disposed;

        public SeaSystem(SeaStateTable table, float seaLevel, int inverseIterations)
        {
            _table = table ?? throw new ArgumentNullException(nameof(table));
            _sea = new SeaSimulation(seaLevel, inverseIterations);
        }

        public uint SystemId => Id;
        public string Name => "Sea";

        /// <summary>The sea. Read it, query it and hand it to jobs, but change it only through Orders.</summary>
        public SeaSimulation Sea => _sea;

        /// <summary>Payload of a SetSea Order.</summary>
        public static byte[] SetSeaPayload(int douglasSea, int douglasSwell, float windFromDeg, float swellFromDeg, float transitionSeconds)
        {
            var writer = new StateWriter(20);
            writer.WriteInt(douglasSea);
            writer.WriteInt(douglasSwell);
            writer.WriteUInt(math.asuint(windFromDeg));
            writer.WriteUInt(math.asuint(swellFromDeg));
            writer.WriteUInt(math.asuint(transitionSeconds));
            return writer.ToArray();
        }

        public void ApplyOrder(in Order order, TickContext context)
        {
            if (order.Kind != SetSeaKind)
                throw new InvalidOperationException($"Sea has no Order of kind {order.Kind} (tick {order.Tick}).");

            StateReader reader = order.OpenPayload();
            int sea = reader.ReadInt();
            int swell = reader.ReadInt();
            float wind = math.asfloat(reader.ReadUInt());
            float swellFrom = math.asfloat(reader.ReadUInt());
            float transition = math.asfloat(reader.ReadUInt());

            SeaBakeInput input = _table.Build(sea, swell, wind, swellFrom, out SeaConditions conditions);
            _sea.Apply(input, conditions, transition);
            _bakeHash = HashCurrentBake();

            context.RecordCause(new CauseRecord(context.Tick, Id, 0,
                new[] { new CauseNumber("douglas sea", sea), new CauseNumber("douglas swell", swell), new CauseNumber("transition s", transition) },
                new[] { CauseLink.ToOrder(order) }));
        }

        public void OnEvent(in ScheduledEvent scheduledEvent, TickContext context)
            => throw new InvalidOperationException($"Sea schedules no events, but got one for tick {scheduledEvent.Tick}.");

        public void Step(TickContext context) => _sea.Step(StepSeconds);

        public void WriteFix(ref FixHasher hasher)
        {
            // Time, the fade and a hash of the current bake pin the whole wave field without hashing
            // 8 KB of components on every tick. The hash is taken once, when a bake happens.
            hasher.AddDouble(_sea.SimulationTimeS);
            hasher.AddLong(_sea.StepCount);
            hasher.AddInt(_sea.ActiveComponentCount);
            hasher.AddInt(_sea.PhysicsGroupCount);
            hasher.AddUInt(math.asuint(_sea.TransitionProgress));
            hasher.AddULong(_bakeHash);
            SeaConditions c = _sea.Conditions;
            hasher.AddInt(c.DouglasSea);
            hasher.AddInt(c.DouglasSwell);
        }

        public void SaveState(StateWriter writer)
        {
            SeaSimulationState s = _sea.CaptureState();
            writer.WriteDouble(s.BaseTimeS);
            writer.WriteLong(s.StepsSinceBase);
            writer.WriteDouble(s.StepS);
            writer.WriteLong(s.TotalSteps);
            writer.WriteDouble(s.TransitionStartS);
            writer.WriteDouble(s.TransitionDurationS);
            writer.WriteBool(s.HasState);
            WriteConditions(writer, s.Conditions);
            WriteReport(writer, s.LastBake);
            WriteComponents(writer, s.Current);
            WriteComponents(writer, s.Previous);
            writer.WriteULong(_bakeHash);
        }

        public void RestoreState(StateReader reader)
        {
            var s = new SeaSimulationState
            {
                BaseTimeS = reader.ReadDouble(),
                StepsSinceBase = reader.ReadLong(),
                StepS = reader.ReadDouble(),
                TotalSteps = reader.ReadLong(),
                TransitionStartS = reader.ReadDouble(),
                TransitionDurationS = reader.ReadDouble(),
                HasState = reader.ReadBool(),
                Conditions = ReadConditions(reader),
                LastBake = ReadReport(reader),
                Current = ReadComponents(reader),
                Previous = ReadComponents(reader),
            };
            _bakeHash = reader.ReadULong();
            _sea.RestoreState(s);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _sea.Dispose();
        }

        private ulong HashCurrentBake()
        {
            WaveComponent[] current = _sea.CaptureState().Current;
            FixHasher hasher = FixHasher.Start();
            foreach (WaveComponent w in current)
            {
                hasher.AddUInt(math.asuint(w.Direction.x));
                hasher.AddUInt(math.asuint(w.Direction.y));
                hasher.AddUInt(math.asuint(w.Wavenumber));
                hasher.AddUInt(math.asuint(w.Omega));
                hasher.AddUInt(math.asuint(w.Amplitude));
                hasher.AddUInt(math.asuint(w.Phase));
                hasher.AddUInt(math.asuint(w.Choppiness));
            }
            return hasher.Value;
        }

        private static void WriteFloat(StateWriter w, float value) => w.WriteUInt(math.asuint(value));
        private static float ReadFloat(StateReader r) => math.asfloat(r.ReadUInt());

        private static void WriteComponents(StateWriter w, WaveComponent[] components)
        {
            w.WriteInt(components.Length);
            foreach (WaveComponent c in components)
            {
                WriteFloat(w, c.Direction.x);
                WriteFloat(w, c.Direction.y);
                WriteFloat(w, c.Wavenumber);
                WriteFloat(w, c.Omega);
                WriteFloat(w, c.Amplitude);
                WriteFloat(w, c.Phase);
                WriteFloat(w, c.Choppiness);
            }
        }

        private static WaveComponent[] ReadComponents(StateReader r)
        {
            int count = r.ReadInt();
            if (count < 0 || count > SeaSimulation.MaxComponentsPerState)
                throw new ReckoningFormatException($"A saved sea claims {count} components; the limit is {SeaSimulation.MaxComponentsPerState}.");
            var components = new WaveComponent[count];
            for (int i = 0; i < count; i++)
            {
                components[i] = new WaveComponent
                {
                    Direction = new float2(ReadFloat(r), ReadFloat(r)),
                    Wavenumber = ReadFloat(r),
                    Omega = ReadFloat(r),
                    Amplitude = ReadFloat(r),
                    Phase = ReadFloat(r),
                    Choppiness = ReadFloat(r),
                };
            }
            return components;
        }

        private static void WriteConditions(StateWriter w, in SeaConditions c)
        {
            w.WriteInt(c.DouglasSea);
            w.WriteInt(c.DouglasSwell);
            WriteFloat(w, c.WindSeaHsM);
            WriteFloat(w, c.WindSeaTpS);
            WriteFloat(w, c.SwellHsM);
            WriteFloat(w, c.SwellTpS);
            WriteFloat(w, c.SignificantWaveHeightM);
            WriteFloat(w, c.ResolvedWaveHeightM);
            WriteFloat(w, c.WindSpeedMs);
            WriteFloat(w, c.WindFromDeg);
            WriteFloat(w, c.SwellFromDeg);
            WriteFloat(w, c.WhitecapFraction);
        }

        private static SeaConditions ReadConditions(StateReader r) => new SeaConditions
        {
            DouglasSea = r.ReadInt(),
            DouglasSwell = r.ReadInt(),
            WindSeaHsM = ReadFloat(r),
            WindSeaTpS = ReadFloat(r),
            SwellHsM = ReadFloat(r),
            SwellTpS = ReadFloat(r),
            SignificantWaveHeightM = ReadFloat(r),
            ResolvedWaveHeightM = ReadFloat(r),
            WindSpeedMs = ReadFloat(r),
            WindFromDeg = ReadFloat(r),
            SwellFromDeg = ReadFloat(r),
            WhitecapFraction = ReadFloat(r),
        };

        private static void WriteReport(StateWriter w, in SeaBakeReport b)
        {
            WriteFloat(w, b.WindSeaTargetHsM);
            WriteFloat(w, b.WindSeaResolvedHsM);
            WriteFloat(w, b.SwellTargetHsM);
            WriteFloat(w, b.SwellResolvedHsM);
            w.WriteInt(b.WindSeaCount);
            w.WriteInt(b.SwellCount);
            WriteFloat(w, b.AmplitudeSum);
            WriteFloat(w, b.HorizontalAmplitudeSum);
            WriteFloat(w, b.FoamJacobianThreshold);
            WriteFloat(w, b.FoldedFraction);
        }

        private static SeaBakeReport ReadReport(StateReader r) => new SeaBakeReport
        {
            WindSeaTargetHsM = ReadFloat(r),
            WindSeaResolvedHsM = ReadFloat(r),
            SwellTargetHsM = ReadFloat(r),
            SwellResolvedHsM = ReadFloat(r),
            WindSeaCount = r.ReadInt(),
            SwellCount = r.ReadInt(),
            AmplitudeSum = ReadFloat(r),
            HorizontalAmplitudeSum = ReadFloat(r),
            FoamJacobianThreshold = ReadFloat(r),
            FoldedFraction = ReadFloat(r),
        };
    }
}
