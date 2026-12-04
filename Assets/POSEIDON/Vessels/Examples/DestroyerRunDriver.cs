using System;
using System.Diagnostics;
using POSEIDON.Reckoning;
using POSEIDON.Vessels.Authoring;
using Unity.Mathematics;
using UnityEngine;

namespace POSEIDON.Vessels.Examples
{
    /// <summary>
    /// Plays the destroyer run: steps the reckoned world on its own clock, moves Unity objects after
    /// it, and shows whether a replay of the Log lands on the same Fix as the live run, tick by tick.
    ///
    /// The line between the two worlds is one way. This class reads reckoned state and draws it; nothing
    /// it draws or smooths goes back in. So the speed buttons, the frame rate and the camera cannot
    /// change the outcome, and the running Fix readout is the proof.
    /// </summary>
    public sealed class DestroyerRunDriver : MonoBehaviour
    {
        /// <summary>Which run is on screen.</summary>
        public enum RunMode { Live, Replay }

        [SerializeField] private DestroyerRunSO scenario;
        [SerializeField] private Transform destroyerView;
        [SerializeField] private Transform rhibView;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private DestroyerRunSeaView seaView;
        [Tooltip("Most reckoned ticks per rendered frame, so a slow frame cannot snowball into slower frames.")]
        [SerializeField, Min(1)] private int maxTicksPerFrame = 64;
        [Tooltip("Camera offset from the midpoint of the two hulls, m. AUTHORED.")]
        [SerializeField] private Vector3 wideViewOffset = new Vector3(120f, 90f, -260f);

        private VesselRunSetup _setup;
        private ReckonedVesselRun _live;
        private ReckonedVesselRun _replay;
        private readonly Stopwatch _tickClock = new Stopwatch();
        private double _pendingTicks;
        private int _speed = 1;
        private long _replayMismatchTick = -1;
        private int _replayMatched;
        private double _meanTickMs;
        private VesselState[] _previous;
        private VesselState[] _current;

        /// <summary>Time multiple: 0 paused, 1, 4 or 16.</summary>
        public int Speed => _speed;
        public RunMode Mode { get; private set; } = RunMode.Live;
        public long LiveTick => _live?.World.Now ?? 0;
        public long ReplayTick => _replay?.World.Now ?? 0;
        public long DurationTicks => scenario != null ? scenario.DurationTicks : 0;
        public bool LiveFinished => LiveTick >= DurationTicks;
        /// <summary>Ticks the replay has reached and compared against the live trace.</summary>
        public int ReplayMatchedTicks => _replayMatched;
        /// <summary>First tick the replay differed from the live run, or -1 if it has not.</summary>
        public long ReplayMismatchTick => _replayMismatchTick;
        public bool ReplayCaughtUp => _replay != null && ReplayTick >= LiveTick;
        public ContactStats LiveContacts => _live.Vessels.Contacts;
        public ContactStats ReplayContacts => _replay != null ? _replay.Vessels.Contacts : default;
        public ReckonedVesselRun ActiveRun => Mode == RunMode.Replay && _replay != null ? _replay : _live;
        public Transform DestroyerView => destroyerView;
        public Transform RhibView => rhibView;

        public void SetSpeed(int multiple)
        {
            if (multiple != 0 && multiple != 1 && multiple != 4 && multiple != 16)
                throw new ArgumentOutOfRangeException(nameof(multiple), $"Speeds are 0, 1, 4 and 16; got {multiple}.");
            _speed = multiple;
            _pendingTicks = 0;
        }

        /// <summary>
        /// Builds a second world from the bytes of the Log alone and runs it from tick 0 up to where the
        /// live run stopped. The live run waits meanwhile.
        /// </summary>
        public void StartReplay()
        {
            _replay?.Dispose();
            _replay = ReckonedVesselRun.Replay(_setup, _live.World.Log.ToBytes());
            Mode = RunMode.Replay;
            _replayMismatchTick = -1;
            _replayMatched = 0;
            _pendingTicks = 0;
            CaptureInto(_replay, ref _current);
            CaptureInto(_replay, ref _previous);
        }

        /// <summary>Back to the live run, from where it waited.</summary>
        public void ReturnToLive()
        {
            Mode = RunMode.Live;
            _replay?.Dispose();
            _replay = null;
            _pendingTicks = 0;
            CaptureInto(_live, ref _current);
            CaptureInto(_live, ref _previous);
        }

        private void Awake()
        {
            if (scenario == null || destroyerView == null || rhibView == null || seaView == null)
                throw new InvalidOperationException("DestroyerRunDriver needs its scenario and views assigned; run POSEIDON > Vessels > Build Destroyer Run Scene.");

            _setup = scenario.BuildSetup();
            _live = ReckonedVesselRun.Live(_setup);
            scenario.IssueScript(_live.World);
            CaptureInto(_live, ref _current);
            CaptureInto(_live, ref _previous);
        }

        private void OnDestroy()
        {
            _replay?.Dispose();
            _live?.Dispose();
        }

        private void Update()
        {
            // Real time times the chosen multiple, in whole ticks. The fraction left over only blends
            // the picture between the last two ticks.
            _pendingTicks += Time.unscaledDeltaTime * Chronometer.TicksPerSecond * _speed;
            int ticks = (int)Math.Min(Math.Floor(_pendingTicks), maxTicksPerFrame);
            for (int i = 0; i < ticks; i++)
            {
                if (!StepActive())
                {
                    _pendingTicks = 0;
                    break;
                }
                _pendingTicks -= 1;
            }
            // Past the cap, drop the backlog rather than chase it. This loses display time, not sim state.
            if (_pendingTicks > 1) _pendingTicks = 1;

            float alpha = _speed == 0 ? 1f : Mathf.Clamp01((float)_pendingTicks);
            DrawHull(destroyerView, 0, alpha);
            DrawHull(rhibView, 1, alpha);
            seaView.Draw(ActiveRun.Sea.Sea);
            DrawCamera();
        }

        private bool StepActive()
        {
            ReckonedVesselRun run = ActiveRun;
            bool replaying = Mode == RunMode.Replay;
            long limit = replaying ? LiveTick : DurationTicks;
            if (run.World.Now >= limit) return false;

            (_previous, _current) = (_current, _previous);

            _tickClock.Restart();
            run.World.Step();
            _tickClock.Stop();
            _meanTickMs += (_tickClock.Elapsed.TotalMilliseconds - _meanTickMs) * 0.02;

            CaptureInto(run, ref _current);

            if (replaying)
            {
                int index = run.Trace.Count - 1;
                if (run.Trace.WorldFixAt(index) != _live.Trace.WorldFixAt(index))
                {
                    if (_replayMismatchTick < 0) _replayMismatchTick = run.Trace.TickAt(index);
                }
                else if (_replayMismatchTick < 0)
                {
                    _replayMatched++;
                }
            }
            return true;
        }

        private static void CaptureInto(ReckonedVesselRun run, ref VesselState[] states)
        {
            VesselSystem vessels = run.Vessels;
            if (states == null || states.Length != vessels.VesselCount) states = new VesselState[vessels.VesselCount];
            for (int v = 0; v < states.Length; v++) states[v] = vessels.StateOf(v);
        }

        /// <summary>Display only: the box's centre from the blended state. Nothing here feeds back.</summary>
        private void DrawHull(Transform view, int vessel, float alpha)
        {
            VesselHull hull = ActiveRun.Vessels.HullOf(vessel);
            VesselState a = _previous[vessel], b = _current[vessel];
            Vector3 position = Vector3.Lerp(a.Position, b.Position, alpha);
            Quaternion rotation = Quaternion.Slerp(a.Rotation, b.Rotation, alpha);
            view.SetPositionAndRotation(position + rotation * (Vector3)hull.BoxCentreFromCom, rotation);
        }

        private void DrawCamera()
        {
            if (viewCamera == null) return;
            Vector3 middle = 0.5f * (destroyerView.position + rhibView.position);
            viewCamera.transform.position = middle + wideViewOffset;
            viewCamera.transform.LookAt(middle);
        }

        private void OnGUI()
        {
            if (_live == null) return;

            GUILayout.BeginArea(new Rect(12, 12, 460, 340), GUI.skin.box);
            GUILayout.Label(Mode == RunMode.Live ? "LIVE RUN" : "REPLAY FROM THE LOG");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_speed == 0 ? "[Pause]" : "Pause")) SetSpeed(0);
            if (GUILayout.Button(_speed == 1 ? "[1x]" : "1x")) SetSpeed(1);
            if (GUILayout.Button(_speed == 4 ? "[4x]" : "4x")) SetSpeed(4);
            if (GUILayout.Button(_speed == 16 ? "[16x]" : "16x")) SetSpeed(16);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (Mode == RunMode.Live && LiveTick > 0 && GUILayout.Button("Replay the Log")) StartReplay();
            if (Mode == RunMode.Replay && GUILayout.Button("Back to live")) ReturnToLive();
            GUILayout.EndHorizontal();

            ReckonedVesselRun run = ActiveRun;
            long now = run.World.Now;
            GUILayout.Label($"Tick {now} of {DurationTicks}   ({now / (double)Chronometer.TicksPerSecond:0.0} s)");

            DeepWater.Sea.Core.SeaConditions sea = run.Sea.Sea.Conditions;
            GUILayout.Label($"Sea: Douglas {sea.DouglasSea}, swell {sea.DouglasSwell}, Hs {sea.SignificantWaveHeightM:0.0} m, set by god-role Orders");

            ContactStats contacts = run.Vessels.Contacts;
            string first = contacts.FirstContactTick >= 0 ? $"first at tick {contacts.FirstContactTick}" : "none yet";
            GUILayout.Label($"Contact: {first}, {contacts.Episodes} touch(es), max overlap {contacts.MaxOverlapM:0.000} m");
            GUILayout.Label($"Tick cost: {_meanTickMs:0.00} ms (rolling, Editor or Player as run)");

            if (Mode == RunMode.Live)
            {
                GUILayout.Label(_live.Trace.Count > 0 ? $"Live Fix   {_live.Trace.WorldFixAt(_live.Trace.Count - 1):X16}" : "Live Fix   none yet");
                GUILayout.Label("Press Replay to check it against the Log.");
            }
            else
            {
                int index = _replay.Trace.Count - 1;
                if (index >= 0)
                {
                    GUILayout.Label($"Live Fix     {_live.Trace.WorldFixAt(index):X16}");
                    GUILayout.Label($"Replay Fix {_replay.Trace.WorldFixAt(index):X16}");
                }
                if (_replayMismatchTick >= 0)
                    GUILayout.Label($"DESYNC: first differs at tick {_replayMismatchTick}");
                else
                    GUILayout.Label($"MATCH on all {_replayMatched} ticks so far{(ReplayCaughtUp ? " (caught up with live)" : "")}");
            }

            GUILayout.Label("Grey boxes are placeholders. The sea is a CPU mesh from the reckoned waves.");
            GUILayout.EndArea();
        }
    }
}
