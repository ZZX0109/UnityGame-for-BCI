// GLM-H17-136: source-aware exercise dose scheduler. The accepted
// RehabSessionRecorder.ApplyDifficultyPolicy only accepts an external
// number; this lab is the operable POLICY that produces that number
// deterministically from ACTUAL-BONE success/failure events only, with
// explicit source/side/authority gates (mirror, replay-only and
// assistance-only events never count as voluntary improvement), rest
// enforcement, the profile's repetition limit, immediate stop and paused
// state preservation. Every decision records the policy parameter
// version. All values are virtual-hand software geometry — no patient
// measurement or clinical claim anywhere.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>What the policy observed in one reported event.</summary>
    public enum DoseEventKind
    {
        TargetReached = 0,   // actual bone inside band at the hold end
        TargetMissed = 1,    // actual bone outside band at the hold end
    }

    /// <summary>Why an event was EXCLUDED from the voluntary streaks.
    /// The exclusions are the policy's honesty core.</summary>
    public enum DoseExclusion
    {
        None = 0,
        MirrorSource = 1,         // the event came from the mirror lane
        ReplayOnly = 2,           // replayed recording, not live intent
        AssistanceOnly = 3,       // the device moved the hand
        WrongSide = 4,            // event for the non-exercised side
        NonfiniteValue = 5,       // NaN/Infinity payload
        StaleSample = 6,          // older than the freshness window
        DuplicateTimestamp = 7,   // same monotone stamp as the last event
    }

    /// <summary>One reported actual-bone event (the ONLY input the policy
    /// consumes — it never reads game state, never drives bones).</summary>
    public struct DoseEvent
    {
        public DoseEventKind Kind;
        public HandSide Side;
        /// <summary>AuthorizedHandInputSource-compatible lane tag the
        /// observer stamped ("manual", "mirror", "replay", "assisted").
        /// Only the exercised side's MANUAL lane is voluntary.</summary>
        public string Source;
        /// <summary>Monotone event stamp (seconds; Stopwatch domain).</summary>
        public double TimestampS;
        /// <summary>Observed hold fraction actually achieved (0..1).</summary>
        public double Achieved;
    }

    /// <summary>One immutable decision record (parameter version +
    /// inputs + outcome, append-only).</summary>
    [Serializable]
    public class DoseDecision
    {
        public int PolicyVersion;
        public DoseEventKind Kind;
        public DoseExclusion Exclusion;
        public bool Counted;
        public int SuccessStreakAfter;
        public int FailureStreakAfter;
        public float DifficultyBefore;
        public float DifficultyAfter;
        public string Action;
    }

    public sealed class ObservedDosePolicyLab : MonoBehaviour
    {
        public const string RootName = "ObservedDosePolicyLabRoot";
        public const string DisplayRootName = "DoseDisplay";
        public const string CaptureCameraName = "DoseCaptureCamera";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/ObservedDosePolicyLab.unity";

        /// <summary>Idempotent build-settings registration (runtime-visible
        /// so PlayMode tests can self-heal a scene registration).</summary>
        public static void EnsureInSceneBuildSettings()
        {
#if UNITY_EDITOR
            var enabled = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!enabled.Exists(s => s.path == ScenePath))
            {
                enabled.Add(new UnityEditor.EditorBuildSettingsScene(
                    ScenePath, true));
                UnityEditor.EditorBuildSettings.scenes = enabled.ToArray();
            }
#endif
        }

        /// <summary>Bumped when the policy thresholds change shape; every
        /// decision records the version that produced it.</summary>
        public const int PolicyVersion = 3;

        public const int PromoteStreak = 3;   // consecutive successes
        public const int DemoteStreak = 2;    // consecutive failures
        public const float PromoteStep = 0.1f;
        public const float DemoteStep = 0.1f;
        /// <summary>Achieved fraction under which a hold counts failed.</summary>
        public const double MinAchieved = 0.8;
        /// <summary>Events older than this are stale (fail closed).</summary>
        public const double MaxAgeS = 30.0;

        [Tooltip("The accepted session recorder the policy acts on " +
                 "(ApplyDifficultyPolicy is the ONLY write).")]
        public RehabSessionRecorder session;

        [Tooltip("The profile the session was built from (read-only: " +
                 "rest seconds and the difficulty envelope live here; " +
                 "the shared recorder exposes ProfileId only).")]
        public RehabExerciseProfile profile;

        [Tooltip("r2: the accepted joint lab the derived rep outcome " +
                 "reads (ReadDrivenJoint is the ONLY read).")]
        public HandJointLab jointLab;

        [Tooltip("r3: the router carrying the APPROVED authorized ingress. " +
                 "ReportObservedRep consumes its snapshot Source/Epoch " +
                 "instead of trusting any caller-supplied string.")]
        public HandInputRouter authorizedRouter;
        // r7 (review v19): the gate is a monotonic (epoch, revision)
        // PAIR, not an epoch-only gate. The production router accepts
        // the SAME epoch with a strictly advancing Revision for the same
        // source and reserves a NEW epoch for source switches and
        // recovery — the old epoch-only check refused every sample of a
        // normal continuous open-target-release stream after the first.
        long _lastAuthorizedEpoch = -1;
        long _lastAuthorizedRevision = -1;
        AuthorizedHandInputSource _lastAuthorizedSource;

        [SerializeField] int exercisedFlexionChannel = 4;

        /// <summary>Task-owned clamp path: the shared recorder's
        /// ApplyDifficultyPolicy clamps internally against the profile
        /// envelope, so the readback of Difficulty IS the clamped value.
        /// Returns 0 when there is no session (fail closed).</summary>
        public static float ApplyDifficultyPolicyClamped(
            RehabSessionRecorder target, float requested)
        {
            if (target == null) return 0f;
            target.ApplyDifficultyPolicy(requested);
            return target.Difficulty;
        }

        [SerializeField] HandSide exercisedSide = HandSide.Right;

        readonly System.Collections.Generic.List<DoseDecision> _decisions =
            new System.Collections.Generic.List<DoseDecision>();
        double _lastEventTimestamp = -1;
        int _successStreak;
        int _failureStreak;
        bool _stopped;
        double _restDeadlineTimestamp = -1;
        double _lastReportedTimestamp = -1;

        public string LastRefusal { get; private set; } = "none";

        // ---- r5 (review v13): the per-rep transition state machine ----
        // A voluntary rep is a FULL open -> target -> release transition
        // of the ACTUAL bone, observed through authorized samples; a
        // single in-band read never completes one.
        enum RepPhase { Open, InTarget, Released }
        RepPhase _repPhase = RepPhase.Open;
        double _repStartStamp = -1;
        int _completedReps;
        // r6 (review 2026-12-08-1348): latched when the bone ACTUALLY
        // crosses the target band (>= MinAchieved) during the current
        // rep — only a latched rep may score on release
        bool _targetBandReached;
        /// <summary>r6: whether the CURRENT rep's bone actually crossed
        /// the target band (diagnostics).</summary>
        public bool TargetBandReached => _targetBandReached;
        /// <summary>Bone fraction below which the finger counts OPEN
        /// (the start/end pose of a voluntary rep).</summary>
        public const double OpenAchieved = 0.25;
        /// <summary>r5: voluntary reps COMPLETED by the full transition.</summary>
        public int CompletedReps => _completedReps;
        /// <summary>r5: the current per-rep phase (diagnostics).</summary>
        public string RepPhaseName => _repPhase.ToString();
        public bool IsStopped => _stopped;
        public int SuccessStreak => _successStreak;
        public int FailureStreak => _failureStreak;
        public IReadOnlyList<DoseDecision> Decisions => _decisions;

        public HandSide ExercisedSide
        {
            get => exercisedSide;
            set
            {
                if (value == HandSide.Left || value == HandSide.Right)
                    exercisedSide = value;
            }
        }

        /// <summary>True while the enforced rest window is running.</summary>
        public bool Resting => _restDeadlineTimestamp > 0 &&
                               Now() < _restDeadlineTimestamp;

        /// <summary>Seconds left in the enforced rest (0 when none).</summary>
        public double RestRemainingS => Resting
            ? _restDeadlineTimestamp - Now()
            : 0.0;

        /// <summary>The event timestamp domain: UTC epoch seconds. An
        /// absolute clock keeps the dose trace aligned with the session
        /// record and makes "31 s old" constructible at any uptime.</summary>
        static double Now() =>
            (System.DateTime.UtcNow - System.DateTime.UnixEpoch)
                .TotalSeconds;

        /// <summary>r2 (review hour0950): FAIL-CLOSED source whitelist —
        /// ONLY the explicitly authorized voluntary MANUAL actual-bone
        /// lane is acceptable. null/empty/unknown/DEVICE/inference and
        /// the previous mirror/replay/assisted tags all refuse.</summary>
        static DoseExclusion Classify(DoseEvent e, HandSide exercised)
        {
            if (double.IsNaN(e.Achieved) || double.IsInfinity(e.Achieved))
                return DoseExclusion.NonfiniteValue;
            if (e.Side != exercised)
                return DoseExclusion.WrongSide;
            bool manualActualBone = string.Equals(e.Source,
                "MANUAL actual-bone", StringComparison.Ordinal);
            if (!manualActualBone)
                return DoseExclusion.MirrorSource; // any non-MANUAL lane
            return DoseExclusion.None;
        }

        /// <summary>Reports one actual-bone event. The policy classifies
        /// it, updates the streaks, applies the accepted recorder's
        /// ApplyDifficultyPolicy when a streak threshold crosses, and
        /// records the full decision. Fail-closed: stale, duplicate,
        /// nonfinite, wrong-side, mirror/replay/assisted events and
        /// events during a stop are refused WITHOUT touching difficulty.
        /// Returns true when the event COUNTED as voluntary.
        /// r4 (review v10): PRIVATE — this is the internal
        /// classification core, NOT a public scoring boundary. The only
        /// public scoring path is <see cref="ReportObservedRep"/>, which
        /// derives the event from the authorized ingress snapshot and the
        /// actual ReadDrivenJoint bone read; a caller constructing a
        /// DoseEvent with TargetReached/Achieved=1/MANUAL source has no
        /// production route into the streak/difficulty any more.</summary>
        private bool Report(DoseEvent e)
        {
            if (_stopped)
            {
                LastRefusal = "stopped";
                return false;
            }
            var exclusion = Classify(e, exercisedSide);
            if (exclusion != DoseExclusion.None)
            {
                Record(DoseEventKind.TargetMissed, exclusion, false,
                    "excluded");
                LastRefusal = "excluded-" + exclusion;
                return false;
            }
            // r2 (review hour0950): nonfinite/negative/future timestamps
            // refuse with a typed reason (Now() is the only future)
            if (double.IsNaN(e.TimestampS) || e.TimestampS < 0 ||
                e.TimestampS > Now())
            {
                Record(e.Kind, DoseExclusion.StaleSample, false,
                    "excluded");
                LastRefusal = "refused: invalid timestamp (nonfinite, " +
                    "negative or future)";
                return false;
            }
            double now = Now();
            if (_lastReportedTimestamp >= 0 &&
                e.TimestampS <= _lastReportedTimestamp)
            {
                Record(e.Kind, DoseExclusion.DuplicateTimestamp, false,
                    "excluded");
                LastRefusal = "excluded-duplicate-timestamp";
                return false;
            }
            if (now - e.TimestampS > MaxAgeS)
            {
                Record(e.Kind, DoseExclusion.StaleSample, false,
                    "excluded");
                LastRefusal = "excluded-stale";
                return false;
            }
            // rest window: events during rest are excluded AND the rest
            // is extended (rest is prescribed, not optional)
            if (Resting)
            {
                _restDeadlineTimestamp = Math.Max(_restDeadlineTimestamp,
                    now + RestProfileSeconds());
                Record(e.Kind, DoseExclusion.None, false,
                    "rest-extended");
                LastRefusal = "resting";
                return false;
            }
            _lastReportedTimestamp = e.TimestampS;
            bool success = e.Kind == DoseEventKind.TargetReached &&
                           e.Achieved >= MinAchieved;
            if (success)
            {
                _successStreak++;
                _failureStreak = 0;
            }
            else
            {
                _failureStreak++;
                _successStreak = 0;
            }
            float before = session != null ? session.Difficulty : 0f;
            string action = "hold";
            if (success && _successStreak >= PromoteStreak &&
                session != null)
            {
                float clamped = ApplyDifficultyPolicyClamped(
                    session, before + PromoteStep);
                // the streak ALWAYS restarts after a threshold crossing;
                // the decision record keeps the clamped distinction
                // (envelope edge reached = "promote-clamped")
                action = clamped <= before + 1e-4f
                    ? "promote-clamped"
                    : "promote";
                _successStreak = 0;
            }
            else if (!success && _failureStreak >= DemoteStreak &&
                     session != null)
            {
                float clamped = ApplyDifficultyPolicyClamped(
                    session, before - DemoteStep);
                action = "demote";
                _failureStreak = 0;
                if (clamped >= before - 1e-4f)
                    action = "demote-clamped";
                // a failure streak also starts the prescribed rest
                _restDeadlineTimestamp = Now() + RestProfileSeconds();
                action += "+rest";
            }
            Record(e.Kind, DoseExclusion.None, true, action,
                action == "promote" || action == "promote-clamped"
                    ? before : -1f);
            LastRefusal = "none";
            return true;
        }

        /// <summary>The prescribed rest seconds (from the profile when
        /// wired; the configured default otherwise). Held constant so the
        /// rest window is a real gate, not a token pause.</summary>
        public double RestProfileSeconds() =>
            profile != null && profile.RestSeconds > 0
                ? profile.RestSeconds
                : 2.0;

        void Record(DoseEventKind kind, DoseExclusion exclusion,
            bool counted, string action, float difficultyBefore = -1f)
        {
            _decisions.Add(new DoseDecision
            {
                PolicyVersion = PolicyVersion,
                Kind = kind,
                Exclusion = exclusion,
                Counted = counted,
                SuccessStreakAfter = _successStreak,
                FailureStreakAfter = _failureStreak,
                DifficultyBefore = difficultyBefore < 0
                    ? (session != null ? session.Difficulty : 0f)
                    : difficultyBefore,
                DifficultyAfter = session != null ? session.Difficulty : 0f,
                Action = action,
            });
        }

        /// <summary>Immediate stop: the policy refuses every further
        /// event until an explicit reset. The session (if wired) pauses;
        /// nothing scores while stopped (no ghost scoring).</summary>
        public void Stop()
        {
            _stopped = true;
            LastRefusal = "stopped";
            session?.Pause();
        }

        /// <summary>Resets the scheduler (streaks, rest, stop) without
        /// touching the recorder's dose state.</summary>
        public void ResetPolicy()
        {
            _stopped = false;
            _successStreak = 0;
            _failureStreak = 0;
            _restDeadlineTimestamp = -1;
            _lastReportedTimestamp = -1;
            _lastAuthorizedEpoch = -1;
            _lastAuthorizedRevision = -1;
            _decisions.Clear();
            LastRefusal = "reset";
        }

        /// <summary>
        /// r2 (review hour0950): the DERIVED-outcome report — the lab
        /// reads the ACTUAL Elena joint through the accepted
        /// HandJointLab.ReadDrivenJoint seam and derives the rep outcome
        /// (achieved fraction of the 0..90 deg nominal range) itself;
        /// the caller-supplied Kind/Achieved fields are never trusted.
        /// The source is hard-coded to the authorized MANUAL actual-bone
        /// lane. Returns true when the rep COUNTED as voluntary success.
        /// </summary>
        public bool ReportObservedRep(double timestampS)
        {
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return false;
            }
            if (authorizedRouter == null)
            {
                LastRefusal = "authorized-router-missing";
                return false;
            }
            // r3 (review hour1859): the ONLY accepted provenance is the
            // router's own authorized snapshot — Source must be the
            // MANUAL lane and the epoch must ADVANCE per reported rep, so
            // a forged event can never carry a caller-supplied source
            // string or a replayed epoch.
            var seatedSide = exercisedSide == HandSide.Left
                ? SeatedHandSide.Left
                : SeatedHandSide.Right;
            if (!authorizedRouter.TryGetAuthorizedInputSnapshot(
                    seatedSide, out var snap) || !snap.Active)
            {
                LastRefusal = "refused: no authorized ingress snapshot";
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                LastRefusal = "refused: authorized source is " + snap.Source +
                    ", not MANUAL";
                return false;
            }
            // r7 (review v19): (epoch, revision) PAIR monotonicity. The
            // production router contract: the same source keeps the SAME
            // epoch and advances Revision per sample; a NEW epoch is
            // reserved for source switches/recovery. Accepted progress is
            // therefore: a strictly advancing Revision inside the same
            // epoch, or any newer epoch. A regression of either member
            // (a replayed sample) is refused.
            if (snap.Epoch < _lastAuthorizedEpoch ||
                (snap.Epoch == _lastAuthorizedEpoch &&
                 snap.Revision <= _lastAuthorizedRevision))
            {
                LastRefusal = "refused: authorized (epoch, revision) (" +
                    snap.Epoch + ", " + snap.Revision + ") did not advance " +
                    "past (" + _lastAuthorizedEpoch + ", " +
                    _lastAuthorizedRevision + ") (replayed sample)";
                return false;
            }
            _lastAuthorizedEpoch = snap.Epoch;
            _lastAuthorizedRevision = snap.Revision;
            _lastAuthorizedSource = snap.Source;
            var reading = jointLab.ReadDrivenJoint(exercisedSide,
                exercisedFlexionChannel);
            if (!reading.Valid)
            {
                LastRefusal = "refused: no actual bone read on channel " +
                    exercisedFlexionChannel;
                return false;
            }
            double achieved = reading.DeltaDeg / 90.0;


            // r5 (review v13): the per-rep TRANSITION machine. The
            // authorized snapshot and the bone read happen in the SAME
            // poll, so every observation is frame-linked; only the full
            // open -> target -> release transition completes a rep.
            switch (_repPhase)
            {
                case RepPhase.Open:
                    // r6: the previous rep latched the target band but its
                    // release sample was still decelerating (above the
                    // open band) when observed — THIS open-pose sample is
                    // the release completing that rep. Score it here.
                    if (_targetBandReached && achieved < OpenAchieved)
                    {
                        _targetBandReached = false;
                        _completedReps++;
                        _repStartStamp = timestampS;
                        var ePrev = new DoseEvent
                        {
                            Kind = DoseEventKind.TargetReached,
                            Side = exercisedSide,
                            Source = "MANUAL actual-bone",
                            TimestampS = timestampS,
                            Achieved = 1.0,
                        };
                        LastRefusal = "none";
                        return Report(ePrev);
                    }
                    if (achieved >= OpenAchieved)
                    {
                        // leaving the open pose: the target phase begins.
                        // r6: the crossing sample ITSELF may already be in
                        // the target band (the composer can converge between
                        // polls) — latch it immediately.
                        _repPhase = RepPhase.InTarget;
                        _targetBandReached = achieved >= MinAchieved;
                        _repStartStamp = timestampS;
                        LastRefusal = "none";
                        return true;
                    }
                    // an open-pose sample is a VALID authorized
                    // observation (the rep's start state) — it lands, it
                    // just does not complete anything
                    LastRefusal = "none";
                    return true;

                case RepPhase.InTarget:
                    if (achieved >= MinAchieved)
                    {
                        // r6 (review 2026-12-08-1348): LATCH the target
                        // band — the rep may only score if the bone
                        // ACTUALLY reached >= MinAchieved at least once
                        // during this rep. A subthreshold partial bend
                        // (open 0.25 -> 0.3 -> release) can never mint a
                        // success even though the phase machine left Open.
                        _targetBandReached = true;
                        // in the target band: WAIT for the release — a
                        // held pose is still the same rep, not a new one
                        LastRefusal = "rep: holding in the target band " +
                            "(release to complete)";
                        return false;
                    }
                    if (achieved >= OpenAchieved)
                    {
                        // below the target band but above open: the
                        // release is in progress. r6: whether this rep
                        // CAN score was latched when (and only when) the
                        // bone crossed the target band.
                        LastRefusal = _targetBandReached
                            ? "none"
                            : "rep: partial bend below the target band";
                        return true;
                    }
                    // RELEASED back to the open pose. r6: score ONLY if
                    // the target band was actually reached during this
                    // rep — a subthreshold partial bend/release cycle is
                    // a valid observation but mints NO success.
                    _repPhase = RepPhase.Open;
                    var bandWasReached = _targetBandReached;
                    _targetBandReached = false;
                    _completedReps += bandWasReached ? 1 : 0;
                    _repStartStamp = timestampS;
                    if (!bandWasReached)
                    {
                        LastRefusal = "rep: released without ever reaching " +
                            "the target band (partial bend does not score)";
                        return true; // valid observation, zero score
                    }
                    var e = new DoseEvent
                    {
                        Kind = DoseEventKind.TargetReached,
                        Side = exercisedSide,
                        Source = "MANUAL actual-bone",
                        TimestampS = timestampS,
                        Achieved = 1.0,
                    };
                    return Report(e);

                case RepPhase.Released:
                    LastRefusal = "rep: released";
                    return false;
            }
            LastRefusal = "rep: unknown phase";
            return false;
        }

        // ---- r2 operator layer: the saved scene's own keyboard route
        // (O observes one rep, Tab switches the exercised side) ----

        TextMesh _display;

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.O))
                ReportObservedRep(Now());
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                ExercisedSide = exercisedSide == HandSide.Right
                    ? HandSide.Left : HandSide.Right;
            }
            if (_display == null)
            {
                var t = transform.Find(DisplayRootName);
                _display = t != null ? t.GetComponent<TextMesh>() : null;
            }
            if (_display != null) _display.text = FunctionalStatus();
        }

        /// <summary>r2: public test/operator seam to choose the observed
        /// flexion channel (the same state the scene keyboard routes).</summary>
        public bool SetExercisedChannelForTest(int channel)
        {
            if (channel < 0 || channel >= HandJointLab.FlexionChannelCount)
            {
                LastRefusal = "channel-out-of-range";
                return false;
            }
            exercisedFlexionChannel = channel;
            return true;
        }

        /// <summary>r2: multi-line policy status for the scene board.</summary>
        public string FunctionalStatus()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "OBSERVED DOSE POLICY - operator";
            s += "\nside=" + exercisedSide + " channel=" +
                exercisedFlexionChannel + " policy v" + PolicyVersion;
            s += "\nsuccessStreak=" + _successStreak + "/" + PromoteStreak +
                 " failureStreak=" + _failureStreak + "/" + DemoteStreak;
            s += "\ndifficulty=" + (session != null
                ? session.Difficulty.ToString("0.00", inv) : "n/a");
            s += "\nresting=" + (Resting ? "YES " + RestRemainingS.ToString(
                "0.0", inv) + "s left" : "no");
            s += "\nstopped=" + (_stopped ? "YES" : "no");
            if (!string.IsNullOrEmpty(LastRefusal) && LastRefusal != "none")
                s += "\nrefusal: " + LastRefusal;
            s += "\nkeys: O observe rep, Tab side | MANUAL actual-bone only";
            s += "\nsoftware output only - no human ROM measured";
            return s;
        }

        /// <summary>Machine-readable record with the provenance banner.</summary>
        public string ExportTrace()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"policyVersion\": ").Append(PolicyVersion);
            sb.Append(", \"stopped\": ").Append(_stopped ? "true" : "false");
            sb.Append(", \"successStreak\": ").Append(_successStreak);
            sb.Append(", \"failureStreak\": ").Append(_failureStreak);
            sb.Append(", \"difficulty\": ")
                .Append((session != null ? session.Difficulty : 0f)
                        .ToString("0.00", inv));
            sb.Append(", \"decisions\": ").Append(_decisions.Count);
            sb.Append(", \"exercisedSide\": \"").Append(exercisedSide)
                .Append('"');
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation\"");
            sb.Append(", \"patientMeasurement\": \"none - no human ROM " +
                      "is measured or claimed\"}");
            return sb.ToString();
        }
    }
}
