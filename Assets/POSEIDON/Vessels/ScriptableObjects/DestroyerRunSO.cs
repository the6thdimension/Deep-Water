using System;
using DeepWater.Sea.Core;
using DeepWater.Sea.ScriptableObjects;
using POSEIDON.Reckoning;
using Unity.Mathematics;
using UnityEngine;

namespace POSEIDON.Vessels.Authoring
{
    /// <summary>
    /// The replayable destroyer run: a destroyer-sized hull and a RHIB in a sea that rises over a few
    /// minutes, with one collision. Its Orders are a script, so a run needs no player and a test can
    /// run the very scenario the demo scene shows.
    /// </summary>
    [CreateAssetMenu(menuName = "POSEIDON/Vessels/Destroyer Run", fileName = "DestroyerRun")]
    public sealed class DestroyerRunSO : ScriptableObject
    {
        [Serializable]
        public struct SeaStep
        {
            public float atSeconds;
            [Range(0, 9)] public int douglasSea;
            [Range(0, 9)] public int douglasSwell;
            [Tooltip("Compass degrees the wind blows from.")] public float windFromDeg;
            [Tooltip("Compass degrees the swell comes from.")] public float swellFromDeg;
            [Min(0f)] public float transitionSeconds;
        }

        [Serializable]
        public struct DriveStep
        {
            public float atSeconds;
            [Tooltip("Index in the run's vessel list: 0 destroyer, 1 RHIB.")] public int vessel;
            [Range(-1f, 1f)] public float throttle;
            [Range(-1f, 1f)] public float rudder;
        }

        public SeaStateLibrarySO library;
        public VesselProfileSO destroyer;
        public VesselProfileSO rhib;
        public VesselRulesSO rules;

        public uint scenarioSeed = 1442;
        [Min(1f)] public float durationSeconds = 240f;
        public float seaLevelM;

        [Header("RHIB start, m and degrees (destroyer at the origin, bow north)")]
        public Vector2 rhibStartXZ = new Vector2(300f, 0f);
        public float rhibHeadingDeg = 270f;

        [Header("Script (AUTHORED)")]
        public SeaStep[] seaSteps;
        public DriveStep[] driveSteps;

        public long DurationTicks => SecondsToTick(durationSeconds);

        /// <summary>Everything the run starts from, copied out so no SO is read during it.</summary>
        public VesselRunSetup BuildSetup() => BuildSetup(null, null);

        /// <param name="extraDefinitions">More hulls after the two the run names, for a heavier world.</param>
        /// <param name="extraSpawns">One per extra hull.</param>
        public VesselRunSetup BuildSetup(VesselDefinition[] extraDefinitions, VesselSpawn[] extraSpawns)
        {
            if (library == null || destroyer == null || rhib == null || rules == null)
                throw new InvalidOperationException($"Destroyer run '{name}' is missing its library, a profile or its rules.");

            float density = library.waterDensityKgM3;
            float gravity = rules.gravity;
            VesselDefinition ship = destroyer.Bake(density, gravity);
            VesselDefinition boat = rhib.Bake(density, gravity);

            int extra = extraDefinitions?.Length ?? 0;
            var definitions = new VesselDefinition[2 + extra];
            var spawns = new VesselSpawn[2 + extra];
            definitions[0] = ship;
            definitions[1] = boat;
            spawns[0] = new VesselSpawn
            {
                Position = new float3(0f, VesselHullBuilder.RestHeightM(ship, seaLevelM), 0f),
                Rotation = quaternion.identity,
            };
            spawns[1] = new VesselSpawn
            {
                Position = new float3(rhibStartXZ.x, VesselHullBuilder.RestHeightM(boat, seaLevelM), rhibStartXZ.y),
                // Setup, not a tick, and its result goes into the scenario hash, so a machine that
                // rounded this differently would show up as a different scenario.
                Rotation = quaternion.RotateY(math.radians(rhibHeadingDeg)),
            };
            for (int i = 0; i < extra; i++)
            {
                definitions[2 + i] = extraDefinitions[i];
                spawns[2 + i] = extraSpawns[i];
            }

            return new VesselRunSetup
            {
                SeaTable = BuildSeaTable(library, scenarioSeed, gravity),
                SeaLevel = seaLevelM,
                InverseIterations = library.inverseIterations,
                WaterDensity = density,
                Gravity = gravity,
                Contact = rules.ToContact(),
                Definitions = definitions,
                Spawns = spawns,
                ScenarioSeed = scenarioSeed,
                BuildId = Application.unityVersion,
            };
        }

        /// <summary>Copies the sea library into the table a run reads.</summary>
        public static SeaStateTable BuildSeaTable(SeaStateLibrarySO library, uint scenarioSeed, float gravity)
        {
            var inputs = new SeaBakeInput[SeaStateTable.Degrees];
            var conditions = new SeaConditions[SeaStateTable.Degrees];
            for (int degree = 0; degree < SeaStateTable.Degrees; degree++)
                inputs[degree] = library.BuildBakeInput(degree, degree, 0f, 0f, scenarioSeed, gravity, out conditions[degree]);
            return new SeaStateTable(inputs, conditions);
        }

        /// <summary>Puts the script's Orders in the run's Log. Call once, before the first step.</summary>
        public void IssueScript(ReckonedWorld world)
        {
            // Sea Orders first and then drive Orders: issuer order within a tick is fixed either way,
            // but the Log has to be appended in tick order, so merge the two lists by time.
            int s = 0, d = 0;
            while (s < seaSteps.Length || d < driveSteps.Length)
            {
                bool seaNext = d >= driveSteps.Length || (s < seaSteps.Length && seaSteps[s].atSeconds <= driveSteps[d].atSeconds);
                if (seaNext)
                {
                    SeaStep step = seaSteps[s++];
                    world.Issue(SecondsToTick(step.atSeconds), SeaSystem.GodIssuer, SeaSystem.Id, SeaSystem.SetSeaKind,
                        SeaSystem.SetSeaPayload(step.douglasSea, step.douglasSwell, step.windFromDeg, step.swellFromDeg, step.transitionSeconds));
                }
                else
                {
                    DriveStep step = driveSteps[d++];
                    world.Issue(SecondsToTick(step.atSeconds), VesselSystem.HelmIssuer, VesselSystem.Id, VesselSystem.SetDriveKind,
                        VesselSystem.SetDrivePayload(step.vessel, step.throttle, step.rudder));
                }
            }
        }

        private static long SecondsToTick(float seconds) => (long)Math.Round((double)seconds * Chronometer.TicksPerSecond);
    }
}
