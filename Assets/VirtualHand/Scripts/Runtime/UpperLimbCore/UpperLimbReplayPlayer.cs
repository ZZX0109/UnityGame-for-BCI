using System;
using System.Collections.Generic;
using System.Globalization;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Replays version-1 upper-limb JSONL frames through the same input adapter as live controls.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Replay Player")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbReplayPlayer : MonoBehaviour
    {
        public BilateralUpperLimbController controller;
        public TextAsset framesJsonl;
        public bool loop;
        public bool playOnStart;

        readonly List<UpperLimbReplayCommandFrame> _frames = new List<UpperLimbReplayCommandFrame>();
        int _nextFrame;
        float _playStartedAt;
        double _sourceStartedAt;
        bool _isLoaded;
        bool _isPlaying;
        string _status = "No replay loaded.";

        public bool IsPlaying => _isPlaying;
        public int FrameCount => _frames.Count;
        public int NextFrameIndex => _nextFrame;
        public string Status => _status;

        void Start()
        {
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (framesJsonl && TryLoad(out _) && playOnStart)
                Play();
        }

        void Update()
        {
            if (!_isPlaying || _frames.Count == 0)
                return;
            float elapsed = Time.unscaledTime - _playStartedAt;
            int guard = 0;
            while (_nextFrame < _frames.Count && guard++ < _frames.Count)
            {
                UpperLimbReplayCommandFrame next = _frames[_nextFrame];
                if (elapsed + 0.0001f < next.timestampS - _sourceStartedAt)
                    break;
                if (!ApplyFrame(next))
                {
                    _isPlaying = false;
                    return;
                }
                _nextFrame++;
            }
            if (_nextFrame >= _frames.Count)
            {
                if (loop)
                {
                    _nextFrame = 0;
                    _sourceStartedAt = _frames[0].timestampS;
                    _playStartedAt = Time.unscaledTime;
                    _status = "Replay loop restarted.";
                }
                else
                {
                    _isPlaying = false;
                    _status = "Replay completed.";
                }
            }
        }

        public bool TryLoad(out string error)
        {
            error = string.Empty;
            _frames.Clear();
            _isLoaded = false;
            if (!framesJsonl)
            {
                error = "No JSONL replay asset is assigned.";
                _status = error;
                return false;
            }

            string[] lines = framesJsonl.text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            double lastLeft = double.NegativeInfinity;
            double lastRight = double.NegativeInfinity;
            long lastLeftSequence = 0;
            long lastRightSequence = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                    continue;
                UpperLimbReplayCommandFrame frame;
                try
                {
                    frame = JsonUtility.FromJson<UpperLimbReplayCommandFrame>(line);
                }
                catch (Exception exception)
                {
                    error = "Line " + (i + 1).ToString(CultureInfo.InvariantCulture) +
                            " is invalid JSON: " + exception.Message;
                    _status = error;
                    _frames.Clear();
                    return false;
                }

                if (frame.schemaVersion != 1 ||
                    frame.provenance != UpperLimbInputProvenance.Replay ||
                    frame.originalProvenance == UpperLimbInputProvenance.Unknown ||
                    string.IsNullOrWhiteSpace(frame.sourceId) ||
                    (frame.side != SeatedHandSide.Left && frame.side != SeatedHandSide.Right) ||
                    frame.sequence <= 0 ||
                    double.IsNaN(frame.timestampS) || double.IsInfinity(frame.timestampS) ||
                    frame.timestampS < 0d || !frame.jointAngles.IsFinite)
                {
                    error = "Line " + (i + 1).ToString(CultureInfo.InvariantCulture) +
                            " does not satisfy the version-1 replay frame contract.";
                    _status = error;
                    _frames.Clear();
                    return false;
                }

                ref double last = ref (frame.side == SeatedHandSide.Left ? ref lastLeft : ref lastRight);
                ref long lastSequence = ref (frame.side == SeatedHandSide.Left
                    ? ref lastLeftSequence : ref lastRightSequence);
                if (frame.timestampS <= last)
                {
                    error = "Replay timestamps must strictly increase per side; line " +
                            (i + 1).ToString(CultureInfo.InvariantCulture) + " is out of order.";
                    _status = error;
                    _frames.Clear();
                    return false;
                }
                if (frame.sequence <= lastSequence)
                {
                    error = "Replay sequence numbers must strictly increase per side; line " +
                            (i + 1).ToString(CultureInfo.InvariantCulture) + " is out of order.";
                    _status = error;
                    _frames.Clear();
                    return false;
                }
                last = frame.timestampS;
                lastSequence = frame.sequence;
                _frames.Add(frame);
            }

            if (_frames.Count == 0)
            {
                error = "Replay asset contains no frames.";
                _status = error;
                return false;
            }
            _frames.Sort((a, b) => a.timestampS.CompareTo(b.timestampS));
            _sourceStartedAt = _frames[0].timestampS;
            _isLoaded = true;
            _status = "Loaded " + _frames.Count.ToString(CultureInfo.InvariantCulture) + " replay frames.";
            return true;
        }

        public bool Play()
        {
            if (!_isLoaded && !TryLoad(out _))
                return false;
            if (!controller || !controller.TrySetInputProvenance(UpperLimbInputProvenance.Replay))
            {
                _status = "Replay lane could not obtain Host authorization.";
                return false;
            }
            _nextFrame = 0;
            _sourceStartedAt = _frames[0].timestampS;
            _playStartedAt = Time.unscaledTime;
            _isPlaying = true;
            _status = "Replay is running.";
            return true;
        }

        public void Pause()
        {
            _isPlaying = false;
            _status = "Replay paused at frame " + _nextFrame.ToString(CultureInfo.InvariantCulture) + ".";
        }

        public bool Step()
        {
            if (!_isLoaded && !TryLoad(out _))
                return false;
            if (!controller || !controller.TrySetInputProvenance(UpperLimbInputProvenance.Replay))
            {
                _status = "Replay lane could not obtain Host authorization.";
                return false;
            }
            if (_nextFrame >= _frames.Count)
                _nextFrame = 0;
            bool applied = ApplyFrame(_frames[_nextFrame]);
            if (applied)
            {
                _nextFrame++;
                _status = "Stepped to frame " + _nextFrame.ToString(CultureInfo.InvariantCulture) + ".";
            }
            return applied;
        }

        public void Stop()
        {
            _isPlaying = false;
            _nextFrame = 0;
            _status = "Replay stopped.";
        }

        bool ApplyFrame(UpperLimbReplayCommandFrame frame)
        {
            if (!controller.TrySetReplayMetadata(frame.originalProvenance, frame.sourceId))
            {
                _status = "Replay provenance metadata could not be preserved.";
                return false;
            }
            if (!controller.TrySetJointAngles(frame.side, frame.jointAngles,
                    out _, out bool clamped))
            {
                _status = "Replay frame refused by the upper-limb controller.";
                return false;
            }
            _status = clamped ? "Replay frame accepted with ROM clamping." : "Replay frame accepted.";
            return true;
        }
    }
}
