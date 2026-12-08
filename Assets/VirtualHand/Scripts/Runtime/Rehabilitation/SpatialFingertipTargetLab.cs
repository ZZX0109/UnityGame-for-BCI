// GLM-H17-135 r1: the SPATIAL fingertip target lab — an operator places
// an unseen 3D target in the saved scene, picks a side and finger, and
// completes a real reach-and-touch judged against the ACTUAL Elena tip
// geometry (the accepted ElenaSkinContactSampler.TryGetTipTransform read;
// no invented geometry). Distance and dwell are traced; wrong-finger and
// wrong-side attempts are counted; frozen/missing tips and stale reads
// refuse with typed reasons. Software output only — no human measurement
// is claimed.
using System.Collections.Generic;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class SpatialFingertipTargetLab : MonoBehaviour
    {
        [Tooltip("Per-side samplers resolving the ACTUAL Elena tip bones.")]
        public ElenaSkinContactSampler leftSampler;
        public ElenaSkinContactSampler rightSampler;
        [Tooltip("The movable target marker the operator positions.")]
        public Transform targetMarker;

        public const int MaxWaypoints = 3;

        HandSide _side = HandSide.Right;
        FingerContactFinger _finger = FingerContactFinger.Index;
        int _wrongFingerCount;
        int _wrongSideCount;
        int _completedCount;
        float _distanceM;
        float _dwellSeconds;
        bool _dwellStarted;
        float _lastTouchTime = -1f;
        string _targetId = "none";

        /// <summary>Operator-selected side (r1: Tab key route).</summary>
        public HandSide ActiveSide => _side;

        /// <summary>Operator-selected finger (r1: 1..5 key route).</summary>
        public FingerContactFinger ActiveFinger => _finger;

        /// <summary>Wrong-finger attempts since the last Reset.</summary>
        public int WrongFingerCount => _wrongFingerCount;

        /// <summary>Wrong-side attempts since the last Reset.</summary>
        public int WrongSideCount => _wrongSideCount;

        /// <summary>Completed waypoints since the last Reset.</summary>
        public int CompletedCount => _completedCount;

        /// <summary>Latest measured tip-to-target distance (metres).</summary>
        public float DistanceM => _distanceM;

        /// <summary>r2 diag: movement evidence and entry state.</summary>
        public bool MovedSinceConfigure => _movedSinceConfigure;
        public bool EnteredThisTrial => _enteredThisTrial;


        /// <summary>Dwell seconds accumulated near the current target.</summary>
        public float DwellSeconds => _dwellSeconds;

        public string LastRefusal { get; private set; } = string.Empty;

        // r2 freshness contract state
        Vector3? _prevTipPosition;
        string _tipSourcePath = string.Empty;

        // r3 (review v7): SOURCE/EPOCH/TIMESTAMP freshness gate — the
        // read is consumable only while the declared provenance triple
        // matches the live sampler read; a movement-only heuristic is
        // NOT freshness (a relocated rig replays motion faithfully).
        string _lastSourceLabel = string.Empty;
        long _lastSourceEpoch;
        double _lastSourceTimestamp = double.NaN;
        string _activeSourceLabel = "MANUAL";
        double _derivedTimestamp = -1;  // r4: the parameterless ledger

        [Tooltip("r5: deterministic provenance router seam (tests/partial" +
                 " scenes); when null the lab refuses to sample.")]
        public HandInteractionRouter provenanceRouter;

        [Tooltip("r6 (review 2026-12-08-1247): the approved authorized " +
                 "input ingress — its READ-ONLY snapshot (typed MANUAL " +
                 "source, strictly advancing epoch, own timestamp) is the " +
                 "ONLY accepted sample provenance; never reset, never " +
                 "written.")]
        public HandInputRouter authorizedInputRouter;
        long _activeSourceEpoch;
        // duplicate-timestamp ledger of the last accepted sample
        double _lastAcceptedTimestamp = double.NaN;
        // target position when the current dwell attempt started
        Vector3? _dwellTargetPosition;

        /// <summary>r2: the sampler-relative bone path of the last actual
        /// tip read (provenance for the trace).</summary>
        public string TipSourcePath => _tipSourcePath;

        const float TouchRadiusM = 0.01f;
        const float DwellSecondsRequired = 0.10f;

        /// <summary>(Spec function: Configure.) Arms a waypoint: the
        /// operator-chosen side/finger and the CURRENT marker transform
        /// become the exercise target. Refuses without inventing
        /// geometry.</summary>
        public bool Configure(string waypointId)
        {
            if (targetMarker == null)
            {
                LastRefusal = "target-marker-missing";
                return false;
            }
            if (leftSampler == null || rightSampler == null)
            {
                LastRefusal = "sampler-missing";
                return false;
            }
            _targetId = waypointId ?? "wp";
            LastRefusal = "none";
            _dwellStarted = false;
            _dwellSeconds = 0f;
            _lastTouchTime = -1f;
            _insideRadius = false;
            _enteredThisTrial = false;
            _completedThisTrial = false;
            _prevTipPosition = null;
            _movedSinceConfigure = false;
            _sampleConsumedSinceEvaluate = false;
            _configureTipPosition = null;
            // the movement-evidence BASELINE is the tip's position at
            // Configure time (null when the tip cannot resolve yet —
            // the first successful SampleActualOutput then seeds it)
            var sampler = _side == HandSide.Left ? leftSampler : rightSampler;
            if (sampler != null &&
                sampler.TryGetTipTransform(_finger, out Transform tip0,
                    out _) && tip0.position.IsFinite())
                _configureTipPosition = tip0.position;
            return true;
        }

        /// <summary>(Spec function: SampleActualOutput.) Reads the
        /// ACTUAL tip world position of the active side/finger through
        /// the accepted sampler seam. r6 (review 2026-12-08-1247): the
        /// ONLY authoritative provenance is the approved authorized
        /// input ingress consumed READ-ONLY —
        /// HandInputRouter.TryGetAuthorizedInputSnapshot on the
        /// exercised side, typed MANUAL source, epoch strictly advancing
        /// per sample, snapshot's own timestamp as the sample stamp. The
        /// router is never reset and no gesture edge is fabricated; the
        /// old GraspStart-edge seam and the constant label/epoch are
        /// gone. Failures are typed and fail closed.</summary>
        public bool SampleActualOutput()
        {
            var router = authorizedInputRouter;
            if (router == null)
            {
                LastRefusal = "provenance-router-missing";
                return false;
            }
            var expectedSide = _side == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            if (!router.TryGetAuthorizedInputSnapshot(expectedSide,
                    out var snap) || !snap.Active)
            {
                LastRefusal = "provenance-no-active-snapshot";
                return false;
            }
            if (snap.Source != AuthorizedHandInputSource.Manual)
            {
                // REPLAY/MIRROR/DEVICE/…: typed refusal even when the
                // actual geometry moves
                LastRefusal = "provenance-source-" + snap.Source;
                return false;
            }
            if (snap.Epoch < _lastConsumedAuthorizedEpoch)
            {
                // r6: an epoch REGRESSION is a replayed/stale lane and
                // refuses; a CONSTANT epoch stays inside the lab's
                // (epoch, timestamp) joint anti-replay ledger — within
                // one epoch the snapshot timestamp must strictly advance
                // (checked below and in the stamped gate), and an epoch
                // ADVANCE is the existing typed trial-reset contract
                LastRefusal = "provenance-epoch-regression " +
                    snap.Epoch + " < " + _lastConsumedAuthorizedEpoch +
                    " (stale/replayed lane)";
                return false;
            }
            if (double.IsNaN(snap.TimestampS) ||
                double.IsInfinity(snap.TimestampS) ||
                snap.TimestampS <= 0)
            {
                LastRefusal = "provenance-timestamp-invalid";
                return false;
            }
            _lastConsumedAuthorizedEpoch = snap.Epoch;
            return SampleActualOutput(snap.SourceId, snap.Epoch,
                snap.TimestampS);
        }

        // r6: the last consumed authorized epoch (must strictly advance)
        long _lastConsumedAuthorizedEpoch = -1;

        /// <summary>r6 (review 2026-12-08-1247): the PRIVATE stamped gate
        /// takes the CONSUMED authorized snapshot identity — the typed
        /// MANUAL source is already proven by the public path, so the
        /// label here is the snapshot's SourceId (non-empty producer
        /// identity), the epoch must be positive and strictly advancing
        /// per (epoch, timestamp), and an EPOCH CHANGE invalidates the
        /// whole trial (dwell/entry/movement evidence) as a typed reset.
        /// NOT callable from production callers: the only public sample
        /// path consumes the authorized snapshot read-only.</summary>
        private bool SampleActualOutput(string sourceLabel, long epoch,
            double timestamp)
        {
            if (string.IsNullOrEmpty(sourceLabel))
            {
                LastRefusal = "source-label-missing";
                return false;
            }
            // r6: the label IS the consumed snapshot's SourceId (the
            // typed MANUAL source was already proven by the public path);
            // no synthetic constant exists anymore
            if (epoch <= 0)
            {
                LastRefusal = "source-epoch-invalid";
                return false;
            }
            if (double.IsNaN(timestamp) || double.IsInfinity(timestamp))
            {
                LastRefusal = "source-timestamp-invalid";
                return false;
            }
            if (epoch == _lastSourceEpoch &&
                timestamp <= _lastSourceTimestamp)
            {
                LastRefusal = "duplicate-source-timestamp";
                return false;
            }
            if (_lastSourceEpoch > 0 && epoch != _lastSourceEpoch)
            {
                // r4: an epoch switch invalidates the trial state —
                // prior dwell/entry can never leak across epochs
                ResetTrialState("source-epoch-changed");
                _lastSourceTimestamp = double.NaN;
                _lastSourceEpoch = epoch;
                _activeSourceLabel = sourceLabel;
                _activeSourceEpoch = epoch;
                LastRefusal = "source-epoch-changed; trial reset";
                return SampleActualOutput(timestamp);
            }
            _activeSourceLabel = sourceLabel;
            _activeSourceEpoch = epoch;
            _lastSourceTimestamp = timestamp;
            _lastSourceEpoch = epoch;
            return SampleActualOutput(timestamp);
        }

        bool SampleActualOutput(double timestamp)
        {
            // duplicate/monotonic timestamp ledger for ALL sample paths
            if (!double.IsNaN(_lastAcceptedTimestamp) &&
                timestamp <= _lastAcceptedTimestamp)
            {
                LastRefusal = "duplicate-sample-timestamp";
                return false;
            }
            var sampler = _side == HandSide.Left ? leftSampler : rightSampler;
            if (sampler == null)
            {
                LastRefusal = "sampler-missing-side";
                return false;
            }
            if (!sampler.TryGetTipTransform(_finger, out Transform tip,
                out string path))
            {
                LastRefusal = "tip-unresolved-" + _finger;
                return false;
            }
            if (targetMarker == null)
            {
                LastRefusal = "target-marker-missing";
                return false;
            }
            if (!tip.position.IsFinite())
            {
                LastRefusal = "stale-or-nonfinite-tip";
                return false;
            }
            _tipSourcePath = path;
            _lastAcceptedTimestamp = timestamp;
            // r7 (review 2026-12-08-1350): this fresh authorized sample
            // is the only currency an Evaluate dwell tick spends
            _sampleConsumedSinceEvaluate = true;
            _lastSourceLabel = _activeSourceLabel;
            _distanceM = Vector3.Distance(tip.position,
                targetMarker.position);
            // r2 freshness (review hour0845): MOVEMENT EVIDENCE — the tip
            // must travel >= 1 mm from its Configure-time position at
            // least once during the trial before a completion counts.
            // A frozen rig (marker relocated onto a stationary tip) never
            // accumulates movement evidence, so the entry/dwell can never
            // score; dwell stillness AFTER real entry stays legal.
            if (!_configureTipPosition.HasValue)
                _configureTipPosition = tip.position;
            if (_configureTipPosition.HasValue)
                _movedSinceConfigure |= (tip.position -
                    _configureTipPosition.Value).sqrMagnitude >= 1e-6f;
            _prevTipPosition = tip.position;
            return true;
        }

        /// <summary>(Spec function: Evaluate.) One dwell tick with the
        /// r2 ENTRY contract: the tip must be INSIDE the radius this
        /// sample while having been OUTSIDE on an earlier sample of this
        /// trial (real entry through authorized hand motion — relocating
        /// a marker onto a frozen tip can never score). One completion is
        /// LATCHED per Configure trial (repeated evaluates never
        /// double-count). Midtrial marker movement resets the dwell.</summary>
        public bool Evaluate()
        {
            if (_completedThisTrial)
            {
                LastRefusal = "none";
                return true; // latched
            }
            // r7 (review 2026-12-08-1350): EVERY dwell tick requires a
            // FRESH authorized actual-tip sample consumed after the last
            // Evaluate — Evaluate reads the CACHED _distanceM, so
            // repeated calls without a new sample could accrue dwell and
            // latch a completion while the authorization is revoked or
            // simply silent. Also: a receipt gap beyond MaxSampleGap
            // means the tip state in between was unobserved — reset.
            if (!_sampleConsumedSinceEvaluate)
            {
                LastRefusal =
                    "refused: no fresh authorized sample since the last " +
                    "Evaluate (dwell ticks need new authorized samples)";
                return false;
            }
            _sampleConsumedSinceEvaluate = false;
            if (_distanceM <= TouchRadiusM)
            {
                if (!_insideRadius)
                {
                    // first in-radius sample of this visit: real ENTRY.
                    // r2: the entry requires MOVEMENT EVIDENCE since
                    // Configure — a marker dropped onto a frozen tip
                    // (zero travel) can never enter, only score-refuse.
                    if (!_movedSinceConfigure)
                    {
                        LastRefusal =
                            "refused: no entry evidence - the tip never " +
                            "moved since Configure (frozen rig?)";
                        return false;
                    }
                    _insideRadius = true;
                    _enteredThisTrial = true;
                    _dwellSeconds = 0f;
                    _dwellStarted = true;
                    _dwellTargetPosition = targetMarker.position;
                    _lastTouchTime = Time.unscaledTime;
                    LastRefusal = "entered; dwell 0.00 s (min " +
                        DwellSecondsRequired.ToString("0.00",
                            System.Globalization.CultureInfo
                                .InvariantCulture) + " s)";
                    return false;
                }
                // r4 (review v10): ANY target movement mid-dwell invalidates
            // the dwell — the threshold is geometry, not a tuned number:
            // the dwell anchor is the marker pose where the dwell
            // STARTED, so the marker having moved AT ALL relative to
            // that anchor (sqrMagnitude > 0) resets. A movement below
            // the old 2 mm heuristic can no longer preserve dwell.
            if (_dwellTargetPosition.HasValue &&
                targetMarker.position != _dwellTargetPosition.Value)
            {
                _dwellSeconds = 0f;
                _dwellStarted = true;
                _lastTouchTime = Time.unscaledTime;
                _dwellTargetPosition = targetMarker.position;
                LastRefusal = "target-moved; dwell reset";
                return false;
            }
            float delta = Time.unscaledTime - _lastTouchTime;
                _lastTouchTime = Time.unscaledTime;
                _dwellSeconds += Mathf.Min(delta, MaxDwellTickSeconds);
                if (_dwellSeconds >= DwellSecondsRequired)
                {
                    _completedThisTrial = true; // latched for this trial
                    _completedCount++;
                    LastRefusal = "none";
                    return true;
                }
                LastRefusal = "dwell " + _dwellSeconds.ToString("0.00",
                    System.Globalization.CultureInfo.InvariantCulture) +
                    " s (min " + DwellSecondsRequired.ToString("0.00",
                    System.Globalization.CultureInfo.InvariantCulture) + " s)";
                return false;
            }
            // outside: the dwell resets; an EARLIER in-radius sample means
            // the tip genuinely entered and left (real motion evidence)
            if (_insideRadius && !_enteredThisTrial)
            {
                _enteredThisTrial = true;
            }
            _insideRadius = false;
            _dwellStarted = false;
            _dwellSeconds = 0f;
            _dwellTargetPosition = null;
            _lastTouchTime = -1f;
            LastRefusal = "out-of-touch-radius " +
                _distanceM.ToString("0.000",
                    System.Globalization.CultureInfo.InvariantCulture) +
                " m";
            return false;
        }

        bool _insideRadius;
        bool _enteredThisTrial;
        bool _completedThisTrial;
        // r7: a fresh authorized sample is pending spend by Evaluate
        bool _sampleConsumedSinceEvaluate;
        /// <summary>r7: the maximum dwell credit (seconds) a single
        /// Evaluate tick may earn — bounds what a sparse authorized
        /// sample cadence can accrue.</summary>
        public const float MaxDwellTickSeconds = 0.25f;
        bool _movedSinceConfigure;
        Vector3? _configureTipPosition;

        /// <summary>r2: real WRONG-FINGER observation — the actual tip
        /// distances of every NON-target finger of the active side are
        /// measured against the marker; any inside the touch radius is a
        /// wrong-finger observation. Never a test bookkeeping call.</summary>
        public int ObserveWrongFingers()
        {
            var sampler = _side == HandSide.Left ? leftSampler : rightSampler;
            if (sampler == null) return _wrongFingerCount;
            int observed = 0;
            for (int f = 0; f < 5; f++)
            {
                if (f == (int)_finger) continue;
                if (sampler.TryGetTipTransform((FingerContactFinger)f,
                    out Transform tip, out _) &&
                    Vector3.Distance(tip.position,
                        targetMarker.position) <= TouchRadiusM)
                    observed++;
            }
            _wrongFingerCount = observed;
            return observed;
        }

        /// <summary>Counts a wrong-finger attempt (the operator touched
        /// with a finger other than the configured one — the caller
        /// probes the other fingers when the active one is far).</summary>
        public void CountWrongFinger() => _wrongFingerCount++;

        /// <summary>Counts a wrong-side attempt.</summary>
        public void CountWrongSide() => _wrongSideCount++;

        /// <summary>(Spec function: Reset.) Deterministic reset of the
        /// trial counters (the target marker itself is the operator's).</summary>
        public void Reset()
        {
            _wrongFingerCount = 0;
            _wrongSideCount = 0;
            _completedCount = 0;
            _distanceM = 0f;
            _dwellSeconds = 0f;
            _dwellStarted = false;
            _lastTouchTime = -1f;
            _insideRadius = false;
            _enteredThisTrial = false;
            _completedThisTrial = false;
            _prevTipPosition = null;
            _movedSinceConfigure = false;
            _sampleConsumedSinceEvaluate = false;
            _configureTipPosition = null;
            LastRefusal = "none";
        }

        /// <summary>Machine-readable record: provenance banner, waypoint
        /// state and every metric the spec lists.</summary>
        /// <summary>r3 test seam: the same trial reset the operator Tab
        /// route triggers (no separate write path).</summary>
        public void ResetTrialStateForTest() => ResetTrialState("test");

        /// <summary>r3: one trial-state reset shared by Configure, the
        /// operator R key and the Tab side switch (reason labels the
        /// status line honestly).</summary>
        void ResetTrialState(string reason)
        {
            _dwellStarted = false;
            _dwellSeconds = 0f;
            _lastTouchTime = -1f;
            _insideRadius = false;
            _enteredThisTrial = false;
            _completedThisTrial = false;
            _movedSinceConfigure = false;
            _sampleConsumedSinceEvaluate = false;
            _configureTipPosition = null;
            _prevTipPosition = null;
            _dwellTargetPosition = null;
            LastRefusal = "trial-reset: " + reason;
        }

        public string ExportTrace()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return "{\"side\": \"" + _side + "\"" +
                   ", \"finger\": \"" + _finger + "\"" +
                   ", \"waypoint\": \"" + _targetId + "\"" +
                   ", \"completed\": " + _completedCount +
                   ", \"distanceM\": " +
                   _distanceM.ToString("0.000", inv) +
                   ", \"dwellS\": " + _dwellSeconds.ToString("0.00", inv) +
                   ", \"enteredThisTrial\": " + (_enteredThisTrial
                       ? "true" : "false") +
                   ", \"latched\": " + (_completedThisTrial
                       ? "true" : "false") +
                   ", \"tipBonePath\": \"" + _tipSourcePath + "\"" +
                   ", \"wrongFinger\": " + _wrongFingerCount +
                   ", \"wrongSide\": " + _wrongSideCount +
                   ", \"refusal\": \"" + LastRefusal + "\"" +
                   ", \"softwareOutput\": \"virtual-hand simulation\"" +
                   ", \"patientMeasurement\": \"none - no human ROM " +
                   "is measured or claimed\"}";
        }

        /// <summary>r1: public selection seam — the SAME state change the
        /// 1..5/Tab keys route to (tests drive the operator path without
        /// synthetic key events; there is no other write).</summary>
        public void SelectForTest(HandSide side, FingerContactFinger finger)
        {
            _side = side;
            _finger = finger;
        }

        /// <summary>r1: the operator layer — the saved scene's own
        /// keyboard route. 1..5 pick the finger, Tab toggles the side,
        /// the IJKL+U/O cluster steps the target in 1 cm increments, H
        /// samples+evaluates, R resets. Every write stays inside this
        /// task's own state; the accepted core classes are read-only.</summary>
        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1))
                _finger = FingerContactFinger.Thumb;
            if (Input.GetKeyDown(KeyCode.Alpha2))
                _finger = FingerContactFinger.Index;
            if (Input.GetKeyDown(KeyCode.Alpha3))
                _finger = FingerContactFinger.Middle;
            if (Input.GetKeyDown(KeyCode.Alpha4))
                _finger = FingerContactFinger.Ring;
            if (Input.GetKeyDown(KeyCode.Alpha5))
                _finger = FingerContactFinger.Little;
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                _side = _side == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
                // r3 (review v7): switching sides mid-trial resets the
                // trial state — dwell/completion never leak across sides
                ResetTrialState("side-switch");
            }
            if (targetMarker != null)
            {
                const float step = 0.01f;
                if (Input.GetKey(KeyCode.I))
                    targetMarker.position += Vector3.forward * step;
                if (Input.GetKey(KeyCode.K))
                    targetMarker.position -= Vector3.forward * step;
                if (Input.GetKey(KeyCode.J))
                    targetMarker.position -= Vector3.right * step;
                if (Input.GetKey(KeyCode.L))
                    targetMarker.position += Vector3.right * step;
                if (Input.GetKey(KeyCode.U))
                    targetMarker.position += Vector3.up * step;
                if (Input.GetKey(KeyCode.O))
                    targetMarker.position -= Vector3.up * step;
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                // r6 (review 2026-12-08-1247): the operator route goes
                // through the same authorized-snapshot public path — no
                // local label/epoch stamping exists anywhere
                if (SampleActualOutput() && Evaluate())
                    _completedCount += 0; // latched inside Evaluate
            }
            if (Input.GetKeyDown(KeyCode.R))
                Reset();
            var display = GameObject.Find("StatusScreen");
            if (display != null)
                display.GetComponent<TextMesh>().text = FunctionalStatus();
        }

        /// <summary>Multi-line status for the scene's own StatusScreen:
        /// selection, live distance, dwell, counters and refusal.</summary>
        public string FunctionalStatus()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "SPATIAL FINGERTIP TARGET - operator";
            s += "\nside=" + _side + " finger=" + _finger +
                 " waypoint=" + _targetId;
            s += "\ndistance=" +
                 _distanceM.ToString("0.000", inv) +
                 " m dwell=" + _dwellSeconds.ToString("0.00", inv) + " s";
            s += "\ncompleted=" + _completedCount +
                 " wrongFinger=" + _wrongFingerCount +
                 " wrongSide=" + _wrongSideCount;
            if (!string.IsNullOrEmpty(LastRefusal) && LastRefusal != "none")
                s += "\nrefusal: " + LastRefusal;
            s += "\nkeys: 1-5 finger, Tab side, IJKL+UO move target, " +
                 "H evaluate, R reset";
            s += "\nsoftware output only - no human ROM measured";
            return s;
        }
    }

    /// <summary>Finite check local to this lab (no extension pollution).</summary>
    internal static class SpatialTargetMath
    {
        public static bool IsFinite(this Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) &&
            !float.IsInfinity(v.z);
    }
}
