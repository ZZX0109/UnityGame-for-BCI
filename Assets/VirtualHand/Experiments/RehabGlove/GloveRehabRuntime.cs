// Rehab glove module: the scene driver. Wires source -> smoother ->
// calibration -> channel mapping, displays connection state, and (P0
// part 3) feeds the mapped channels into the accepted HandRigDriver
// SetControls path so the virtual hand mirrors the real one in first
// person. One HandRigDriver per hand (assign left, right, or both);
// a null driver simply means that hand is not visualised. The
// accepted driver rejects NaN/out-of-range frames by contract, so
// this class clamps nothing silently — the mapped channels are
// already normalized 0..1 by construction.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(10)]
    public sealed class GloveRehabRuntime : MonoBehaviour
    {
        [Tooltip("Virtual hand visualised from the LEFT glove hand.")]
        public HandRigDriver leftDriver;
        [Tooltip("Virtual hand visualised from the RIGHT glove hand.")]
        public HandRigDriver rightDriver;

        [Header("Simulated device (PRESET lane)")]
        [Tooltip("Editor-only handle; the runtime source is created in Awake.")]
        public SimulatedGloveSource.Mode initialMode =
            SimulatedGloveSource.Mode.Continuous;

        [Range(0.05f, 1f)] public float smoothingAlpha = 0.35f;

        GloveSmoother _smoother = new GloveSmoother(0.35f);
        GloveCalibration _calibration = new GloveCalibration();
        SimulatedGloveSource _source;
        readonly float[][] _channels =
        {
            new float[GloveToChannels.ChannelCount],
            new float[GloveToChannels.ChannelCount],
        };
        readonly bool[] _lastConnected = { true, true };
        readonly bool[] _hasFrame = { false, false };

        public bool IsCalibrated => _calibration.IsCalibrated;
        public bool LeftConnected { get; private set; }
        public bool RightConnected { get; private set; }

        void Awake()
        {
            _source = new SimulatedGloveSource(initialMode);
        }

        void Update()
        {
            PollHand(SeatedHandSide.Left, leftDriver);
            PollHand(SeatedHandSide.Right, rightDriver);
        }

        void PollHand(SeatedHandSide hand, HandRigDriver driver)
        {
            var connected = _source.TryReadFrame(hand,
                Time.timeAsDouble, out var raw);
            var idx = hand == SeatedHandSide.Left ? 0 : 1;
            if (_lastConnected[idx] != connected)
            {
                _lastConnected[idx] = connected;
                _hasFrame[idx] = false;
            }
            LeftConnected = _lastConnected[0];
            RightConnected = _lastConnected[1];
            if (!connected)
            {
                // stale pose held; the HUD shows the drop-out
                return;
            }

            var frame = _smoother.Filter(raw);
            for (var f = 0; f < GloveFingers.Count; f++)
                frame.Bend[f] = _calibration.Normalize(hand, f,
                    frame.Bend[f]);
            var mapped = GloveToChannels.Map(frame);
            Array.Copy(mapped, _channels[idx], mapped.Length);
            _hasFrame[idx] = true;

            if (driver != null && _hasFrame[idx])
                driver.SetControls(_channels[idx]);
        }

        /// <summary>Calibration capture: observe the live raw frame of
        /// one hand into the personal ROM envelope (call repeatedly
        /// while the player sweeps their range).</summary>
        public bool CalibrateNow(SeatedHandSide hand)
        {
            if (!_source.TryReadFrame(hand, Time.timeAsDouble,
                    out var raw)) return false;
            _calibration.Observe(raw);
            return true;
        }

        public void SetSmoothing(float alpha)
        {
            smoothingAlpha = Mathf.Clamp(alpha, 0.05f, 1f);
            _smoother = new GloveSmoother(smoothingAlpha);
        }

        public void SetMode(SimulatedGloveSource.Mode mode) =>
            _source.SetMode(mode);
    }
}
