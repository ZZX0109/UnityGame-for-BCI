// Rehab glove module: the simulated device. Implements the real seam
// (IGloveDataSource) with PRESET-labelled data so the whole pipeline
// is exercisable before the vendor SDK arrives. Two modes per the
// work order: continuous per-finger bend curves and a trigger-style
// whole-hand fist. A programmable drop-out window exercises the
// disconnect detection path of consumers.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed class SimulatedGloveSource : IGloveDataSource
    {
        public const string SourceName = "SimulatedGlove";

        /// <summary>Continuous: each finger follows its own sine wave;
        /// Trigger: all five fingers ramp to a fist and back.</summary>
        public enum Mode { Continuous, TriggerFist }

        readonly float[] _phase = new float[GloveFingers.Count];
        readonly float[] _rate = new float[GloveFingers.Count];
        readonly float[] _amplitude = new float[GloveFingers.Count];
        readonly bool[] _connected = { true, true };

        Mode _mode;

        public string Name => SourceName;
        public GloveProvenance Provenance => GloveProvenance.Preset;
        public Mode CurrentMode => _mode;

        public SimulatedGloveSource(Mode mode = Mode.Continuous)
        {
            _mode = mode;
            // distinct phase/rate per finger so spread/individual-finger
            // training data is not degenerate
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                _phase[f] = f * 0.8f;
                _rate[f] = 0.6f + f * 0.13f;
                _amplitude[f] = 0.55f + f * 0.08f;
            }
        }

        public void SetMode(Mode mode) => _mode = mode;

        /// <summary>Simulates a cable pull: reads for this hand fail
        /// until restored. IsConnected reflects it immediately.</summary>
        public void ForceDisconnect(SeatedHandSide hand, bool disconnected)
        {
            var i = Index(hand);
            if(disconnected) CancelReplay();
            _connected[i] = !disconnected;
        }

        public bool IsConnected => _connected[0] && _connected[1];

        readonly R2Replay r2=new R2Replay();
        public bool Replaying => r2.Enabled;
        public string ReplaySource => r2.Source;
        public string Command => r2.Command;
        public void CancelReplay() { if(r2.Enabled) r2.Stop("interrupted"); }

        public void Connect()
        {
            r2.BeginSimulation();
            for (var i = 0; i < _connected.Length; i++)
            {
                _connected[i] = true;
            }
        }

        public void Disconnect()
        {
            CancelReplay();
            for (var i = 0; i < _connected.Length; i++)
                _connected[i] = false;
        }

        public bool TryReadFrame(SeatedHandSide hand, double timeS,
            out GloveFrame frame)
        {
            frame = null;
            var i = Index(hand);
            if (!_connected[i] || !double.IsFinite(timeS) || timeS<0)
            {
                CancelReplay();
                return false;
            }


            frame = new GloveFrame
            {
                Hand = hand,
                TimeS = timeS, ReceivedS = timeS, Sequence = (long)(timeS*1e6), Origin = Provenance,
                Provenance = GloveProvenance.Preset,
                SourceId = SourceName,
            };
            if(r2.Enabled)
            {
                bool closed=r2.Advance(timeS);
                frame.SourceId="R2-"+r2.Source;
                if(r2.Command=="STOP") { frame=null; return false; }
                // A single classified intent requests a preset, never measured bends.
                if(i==1 && closed) Array.Fill(frame.Bend,.72f);
                return true;
            }
            if (_mode == Mode.Continuous)
            {
                for (var f = 0; f < GloveFingers.Count; f++)
                {
                    frame.Bend[f] = (Mathf.Sin(_phase[f] + (float)timeS*_rate[f])+1)*.5f*_amplitude[f];
                }
            }
            else
            {
                float amount = Standard(timeS);
                for(int f=0;f<5;f++) frame.Bend[f] = amount;
            }
            return true;
        }

        static int Index(SeatedHandSide hand) =>
            hand == SeatedHandSide.Left ? 0 : 1;

        public static float Standard(double seconds)
        {
            float t=(float)(seconds%4);
            return Mathf.SmoothStep(0,1,Mathf.Min((t-.22f)/.5f,(2.58f-t)/.5f));
        }
    }
}
