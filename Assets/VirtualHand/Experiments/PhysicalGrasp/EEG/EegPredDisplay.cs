using System;
using Neuralife.EyeTracking;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Track one uninterrupted, unassisted fixation, with a fresh frame on both
    // sides of a CLOSE prediction. Timestamps in this gate use the local EegPredClock.
    public sealed class EegPredGaze
    {
        const double MaxGap = .15, Dwell = .8;
        double entered, last, pending;
        int target;
        bool consumed;
        public int ConfirmedTarget { get; private set; }

        public void Reset()
        {
            target = ConfirmedTarget = 0;
            pending = 0;
            consumed = false;
        }

        public void Expire(double now)
        {
            if (!(now >= last && now - last <= MaxGap)) Reset();
            if (now - pending > MaxGap) pending = 0;
        }

        public void Bind(bool close, double sent, double now)
        {
            Expire(now);
            pending = close && !consumed && target != 0 && sent >= entered &&
                sent <= now && now - sent <= MaxGap ? sent : 0;
            ConfirmedTarget = 0;
        }

        // Only call on a new tracked eye sample. Invalid frames explicitly pass zero.
        public bool Observe(int hit, double now)
        {
            Expire(now);
            if (hit == 0 || !(now > last) || double.IsInfinity(now))
            {
                Reset();
                return false;
            }
            if (target != hit)
            {
                Reset();
                target = hit;
                entered = now;
            }
            last = now;
            if (pending == 0 || now - entered < Dwell || now <= pending) return false;
            consumed = true;
            pending = 0;
            ConfirmedTarget = target;
            return true;
        }
    }

    // Optional local Unity preview. No grasp, ownership, score or device output.
    [DisallowMultipleComponent]
    public sealed class EegPredDisplay : MonoBehaviour
    {
        public int port = 51205;
        public GazeSensor sensor;
        public Collider[] targets = Array.Empty<Collider>();
        EegPredReceiver receiver;
        double previousSample;
        public string VirtualIntent => receiver?.Stream.Current;
        public int ConfirmedTarget => receiver?.Stream.Gaze.ConfirmedTarget ?? 0;

        void OnEnable()
        {
            previousSample = double.NegativeInfinity;
            receiver = new EegPredReceiver(port);
        }

        void OnDisable()
        {
            receiver?.Dispose();
            receiver = null;
        }

        void OnApplicationPause(bool paused) { if (paused) enabled = false; }
        void OnApplicationFocus(bool focused) { if (!focused) enabled = false; }

        void Update()
        {
            try
            {
                for (int i = 0; i < 16 && receiver.Poll(out _, out _); i++) { }
                var gate = receiver.Stream.Gaze;
                if (!sensor || !sensor.isActiveAndEnabled || !sensor.view || sensor.source != GazeSource.OpenXREye)
                {
                    gate.Reset();
                    return;
                }
                var frame = sensor.Sample();
                if (!frame.Valid || !frame.HeadTracked ||
                    !Physics.Raycast(frame.Ray, out var hit, 15f, sensor.view.cullingMask, QueryTriggerInteraction.Ignore) ||
                    Array.IndexOf(targets, hit.collider) < 0)
                {
                    gate.Reset();
                    return;
                }
                if (frame.InputTime < previousSample || !double.IsFinite(frame.InputTime)) gate.Reset();
                if (frame.InputTime > previousSample)
                {
                    previousSample = frame.InputTime;
                    gate.Observe(hit.collider.GetInstanceID(), EegPredClock.GetTimestamp() / (double)EegPredClock.Frequency);
                }
            }
            catch
            {
                enabled = false;
                throw;
            }
        }

        void OnGUI()
        {
            GUI.Label(new Rect(16, 16, 560, 32), "Historical PRED • assisted preview: " +
                (VirtualIntent ?? "—") + (ConfirmedTarget == 0 ? "" : " • gaze " + ConfirmedTarget));
        }
    }
}
