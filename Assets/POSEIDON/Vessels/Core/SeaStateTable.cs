using System;
using Unity.Mathematics;
using DeepWater.Sea.Core;
using POSEIDON.Reckoning;

namespace POSEIDON.Vessels
{
    /// <summary>
    /// The sea profiles a scenario may ask for, copied at setup so nothing reads a ScriptableObject
    /// during a run. It is part of the scenario hash: change a profile and the hash changes, so an
    /// old Log can be told apart from one made for this sea.
    /// </summary>
    public sealed class SeaStateTable
    {
        public const int Degrees = 10;

        private readonly SeaBakeInput[] _inputs;
        private readonly SeaConditions[] _conditions;

        /// <param name="inputs">One per Douglas degree, 0 to 9: wind sea and swell of that degree, direction unset.</param>
        /// <param name="conditions">The published numbers that go with each.</param>
        public SeaStateTable(SeaBakeInput[] inputs, SeaConditions[] conditions)
        {
            if (inputs == null || conditions == null || inputs.Length != Degrees || conditions.Length != Degrees)
                throw new ArgumentException($"A sea table needs {Degrees} inputs and {Degrees} conditions.");
            _inputs = (SeaBakeInput[])inputs.Clone();
            _conditions = (SeaConditions[])conditions.Clone();
        }

        public SeaBakeInput Build(int douglasSea, int douglasSwell, float windFromDeg, float swellFromDeg, out SeaConditions conditions)
        {
            if (douglasSea < 0 || douglasSea >= Degrees || douglasSwell < 0 || douglasSwell >= Degrees)
                throw new ArgumentOutOfRangeException(nameof(douglasSea), $"Douglas degrees run 0 to 9; got sea {douglasSea}, swell {douglasSwell}.");

            SeaBakeInput input = _inputs[douglasSea];
            input.Swell = _inputs[douglasSwell].Swell;
            input.WindSea.DirectionRad = SeaUnits.TravelDirectionRad(windFromDeg);
            input.Swell.DirectionRad = SeaUnits.TravelDirectionRad(swellFromDeg);

            SeaConditions forSwell = _conditions[douglasSwell];
            float windHs = input.WindSea.ComponentCount > 0 ? input.WindSea.SignificantHeightM : 0f;
            float swellHs = input.Swell.ComponentCount > 0 ? input.Swell.SignificantHeightM : 0f;
            conditions = _conditions[douglasSea];
            conditions.DouglasSea = douglasSea;
            conditions.DouglasSwell = douglasSwell;
            conditions.SwellHsM = forSwell.SwellHsM;
            conditions.SwellTpS = forSwell.SwellTpS;
            conditions.SignificantWaveHeightM = math.sqrt(windHs * windHs + swellHs * swellHs);
            conditions.WindFromDeg = windFromDeg;
            conditions.SwellFromDeg = swellFromDeg;
            return input;
        }

        /// <summary>Adds every number that can change a bake, for the scenario hash.</summary>
        public void AddTo(ref FixHasher hasher)
        {
            for (int i = 0; i < Degrees; i++)
            {
                SeaBakeInput input = _inputs[i];
                AddSpec(ref hasher, input.WindSea);
                AddSpec(ref hasher, input.Swell);
                hasher.AddUInt(math.asuint(input.MinWavelengthM));
                hasher.AddUInt(math.asuint(input.Gravity));
                hasher.AddUInt(math.asuint(input.WhitecapFraction));
                hasher.AddInt(input.FoamCalibrationGrid);
            }
        }

        private static void AddSpec(ref FixHasher h, in WaveSystemSpec spec)
        {
            h.AddUInt(math.asuint(spec.SignificantHeightM));
            h.AddUInt(math.asuint(spec.PeakPeriodS));
            h.AddUInt(math.asuint(spec.Gamma));
            h.AddUInt(math.asuint(spec.SpreadingS));
            h.AddUInt(math.asuint(spec.Choppiness));
            h.AddInt(spec.ComponentCount);
            h.AddUInt(spec.Seed);
        }
    }
}
