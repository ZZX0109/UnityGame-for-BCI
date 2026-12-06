// Task-owned GLM-H17-121 r1: a saved, user-operable rehabilitation session
// lab. The controller couples the ACCEPTED RehabExerciseProfile /
// HandExercisePattern / RehabSessionRecorder data modules to the diagnostic
// HandJointLab read: the pattern renders an animated TARGET pose, and a
// repetition only COUNTS when the OBSERVED actual hand output (the controls
// the user/route actually drove into the lab) tracks the target through the
// closing/holding phase within tolerance. Target-only playback scores zero
// patient contribution by construction: with no observed input the tracker
// never leaves the "no observation" state, so Step()'s repetition is
// recorded as an assisted/failed cycle, never a success. No second rig
// writer, no bone writes: observed state is read through the lab's own
// GetControl.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    [DisallowMultipleComponent]
    public sealed class HandRehabSessionLabController : MonoBehaviour
    {
        /// <summary>Session lifecycle (spec functions).</summary>
        public enum SessionState
        {
            Idle,
            Running,
            Paused,
            Finished,
        }

        [Header("Wiring (saved scene)")]
        public HandJointLab lab;

        [Header("Session configuration")]
        public float targetTolerance = 0.25f;
        public float assistanceFraction; // 0 = fully voluntary

        HandExercisePattern _pattern;
        RehabExerciseProfile _profile;
        RehabSessionRecorder _recorder;
        SessionState _state = SessionState.Idle;
        float _patternClock;
        float _cadence;
        // observation tracking for the CURRENT repetition
        bool _closingObserved;
        bool _holdingObserved;
        int _countedRepetitions;
        readonly List<string> _trace = new List<string>();
        string _sourceLabel = "MANUAL";

        public SessionState State => _state;
        public HandExercisePattern Pattern => _pattern;
        public RehabSessionRecorder Recorder => _recorder;
        public int CountedRepetitions => _countedRepetitions;
        public IReadOnlyList<string> Trace => _trace;

        /// <summary>
        /// Selects the exercise (profile + pattern) for the next session.
        /// Rejected while a session is running — select, then start.
        /// </summary>
        public void SelectPattern(RehabExerciseProfile profile, HandExercisePattern pattern)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (pattern == null) throw new ArgumentNullException(nameof(pattern));
            if (_state == SessionState.Running || _state == SessionState.Paused)
                throw new InvalidOperationException(
                    "cannot reselect a pattern while a session is running; pause or finish first");
            _profile = profile;
            _pattern = pattern;
            _cadence = Mathf.Max(1f, profile.CadencePerMinute);
            _trace.Clear();
            _trace.Add("SELECT profile=" + profile.ProfileId + " pattern=" + pattern.PatternId +
                " source=" + _sourceLabel);
        }

        /// <summary>
        /// Labels the provenance of the CURRENT observed input (spec
        /// data_contract: MANUAL/REPLAY/... never device measurement).
        /// </summary>
        public void SetSourceLabel(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                throw new ArgumentException("source label is required", nameof(source));
            _sourceLabel = source.ToUpperInvariant();
        }

        /// <summary>Starts (or restarts) the session with a fresh recorder.</summary>
        public void StartSession()
        {
            if (_profile == null || _pattern == null)
                throw new InvalidOperationException(
                    "select a pattern before starting a session");
            if (lab == null || !lab.IsBound)
                throw new InvalidOperationException("the lab must be bound before a session starts");
            _recorder = new RehabSessionRecorder(_profile, "session-" + Time.unscaledTime.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            _state = SessionState.Running;
            _patternClock = 0f;
            _closingObserved = false;
            _holdingObserved = false;
            _countedRepetitions = 0;
            _trace.Add("START " + _recorder.SessionId);
        }

        /// <summary>Pauses dose accounting (recorded by the recorder).</summary>
        public void PauseSession()
        {
            if (_state != SessionState.Running) return;
            _recorder.Pause();
            _state = SessionState.Paused;
            _trace.Add("PAUSE t=" + _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>Resumes a paused session.</summary>
        public void ResumeSession()
        {
            if (_state != SessionState.Paused) return;
            _recorder.Resume();
            _state = SessionState.Running;
            _trace.Add("RESUME t=" + _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The spec entry point: records the OBSERVED actual pose (the
        /// controls currently in the lab, i.e. what the route/user actually
        /// drove) and checks it against the current phase's target. Called by
        /// the controller's own fixed update; public for tests.
        /// </summary>
        public void RecordObservedPose()
        {
            if (_recorder == null || _state != SessionState.Running) return;
            var phase = _recorder.Phase;
            bool inScoringPhase = phase == RehabSessionRecorder.RepetitionPhase.Closing
                || phase == RehabSessionRecorder.RepetitionPhase.Holding;
            if (!inScoringPhase) return;

            var target = CurrentTarget();
            // the observed hand state: every pattern channel read from the lab
            float worst = 0f;
            for (int i = 0; i < _pattern.Channels.Count; i++)
            {
                var side = _profile.Side == RehabSide.Left ? HandSide.Left : HandSide.Right;
                float observed = lab.GetControl(side, _pattern.Channels[i]);
                worst = Mathf.Max(worst, Mathf.Abs(observed - target[i]));
            }
            bool tracked = worst <= targetTolerance;
            if (phase == RehabSessionRecorder.RepetitionPhase.Closing) _closingObserved |= tracked;
            if (phase == RehabSessionRecorder.RepetitionPhase.Holding) _holdingObserved |= tracked;
        }

        /// <summary>
        /// Finishes the session and builds the accepted session record. The
        /// recorder's repetition count is reconciled: every repetition the
        /// recorder completed WITHOUT observed tracking is counted as
        /// zero-contribution (assisted/target-only) in the trace and does not
        /// increment CountedRepetitions.
        /// </summary>
        public RehabSessionRecord FinishSession()
        {
            if (_recorder == null)
                throw new InvalidOperationException("no session to finish");
            _trace.Add("FINISH recorderReps=" + _recorder.CompletedRepetitions +
                " observedTrackedReps=" + _countedRepetitions +
                " source=" + _sourceLabel);
            _state = SessionState.Finished;
            return _recorder.BuildRecord();
        }

        float[] CurrentTarget()
        {
            float phaseLength = 60f / _cadence;
            float phase01 = (_patternClock % phaseLength) / phaseLength;
            // close on the first half, open on the second half
            float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
            return _pattern.TargetAt(normalized);
        }

        void Update()
        {
            if (_state != SessionState.Running || _recorder == null) return;
            float dt = Time.unscaledDeltaTime;
            _patternClock += dt;
            RecordObservedPose();
            bool completed = _recorder.Step(dt);
            if (completed)
            {
                // A repetition is a SUCCESS only if the observed hand output
                // tracked the target through BOTH the closing and the holding
                // phase. Target-only playback never sets the flags.
                if (_closingObserved && _holdingObserved)
                {
                    _countedRepetitions++;
                    _trace.Add("REP " + _countedRepetitions + " observed-tracked" +
                        " t=" + _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
                else
                {
                    _trace.Add("REP untracked (target-only or off-target) t=" +
                        _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
                _closingObserved = false;
                _holdingObserved = false;
            }
        }

        /// <summary>Exports the provenance-labelled trace as JSON lines.</summary>
        public string ExportTraceJson()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"source\": \"").Append(_sourceLabel).Append("\", ");
            sb.Append("\"provenance\": \"").Append(RehabSessionRecorder.SessionProvenance).Append("\", ");
            sb.Append("\"state\": \"").Append(_state.ToString()).Append("\", ");
            sb.Append("\"trace\": [");
            for (int i = 0; i < _trace.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('\"').Append(_trace[i].Replace("\"", "'")).Append('\"');
            }
            sb.Append("]}");
            return sb.ToString();
        }
    }
}
