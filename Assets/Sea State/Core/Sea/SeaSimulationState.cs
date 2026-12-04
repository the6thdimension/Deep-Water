namespace DeepWater.Sea.Core
{
    /// <summary>
    /// A <see cref="SeaSimulation"/>'s saved state, as plain data: enough to continue the same sea
    /// bit for bit. Sea State knows nothing of any save format, so a caller decides how to store it.
    /// </summary>
    public sealed class SeaSimulationState
    {
        public double BaseTimeS;
        public long StepsSinceBase;
        public double StepS;
        public long TotalSteps;
        public double TransitionStartS;
        public double TransitionDurationS;
        public bool HasState;
        public SeaConditions Conditions;
        public SeaBakeReport LastBake;
        public WaveComponent[] Current;
        public WaveComponent[] Previous;
    }
}
