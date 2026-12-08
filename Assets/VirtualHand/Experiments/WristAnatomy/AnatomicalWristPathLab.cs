// GLM-H06-127: bilateral anatomical wrist/forearm PATH lab. An operator
// edits a novel continuous FE/RU/forearm-PS target path (>= 3 waypoints,
// per-side, saved copies, reset), plays it back, and the lab scores the
// ACTUAL rig bones against the interpolated target with continuous
// geodesic (quaternion) comparisons under explicit axis labels — the
// wrist path and the finger posture are tracked independently. The lab
// is a PASSIVE OBSERVER over the accepted H06-122 route (no bone writes,
// no second Host); wall-clock playback so batchmode frame pacing cannot
// distort the path parameter. All values are virtual-hand software
// geometry — no patient measurement or clinical claim anywhere.
using System;
using UnityEngine;
using Neuralife.VirtualHand.H06;

namespace Neuralife.VirtualHand.Experiments.WristAnatomy
{
    /// <summary>One path vertex: anatomical channel angles in degrees
    /// (FE flexion-positive, RU ulnar-positive, PS pronation-positive for
    /// a right hand in its neutral frame — the accepted mapper's
    /// convention, labeled verbatim in the trace).</summary>
    [Serializable]
    public struct PathWaypoint
    {
        public double FeDeg;
        public double RuDeg;
        public double PsDeg;
    }

    /// <summary>One evaluation tick's outcome.</summary>
    public enum PathOutcome
    {
        None = 0,
        Following = 1,   // sampled inside the geodesic tolerance
        Lagging = 2,     // sampled outside the tolerance
        Finished = 3,    // playback reached the last waypoint
        Refused = 4,     // typed refusal in LastRefusal
    }

    public sealed class AnatomicalWristPathLab : MonoBehaviour
    {
        public const string RootName = "AnatomicalWristPathLabRoot";
        public const string DisplayRootName = "PathDisplay";
        public const string CaptureCameraName = "PathCaptureCamera";
        public const string ScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/AnatomicalWristPathLab.unity";
        public const string WristBoneSegment = "hand.R_02";

        /// <summary>Axis labels, verbatim in every trace (the explicit
        /// axis convention the score is computed under).</summary>
        public const string AxisLabels =
            "FE flexion(+)/extension(-), RU ulnar(+)/radial(-), " +
            "forearm-PS pronation(+)/supination(-); geodesic error = " +
            "quaternion angle between the actual bone and the " +
            "interpolated target";

        /// <summary>Geodesic tolerance for "following" (degrees).</summary>
        public const float DefaultToleranceDeg = 15f;

        /// <summary>Fresh end-of-path samples required in band before a
        /// completed playback parameter counts as Finished.</summary>
        public const int CompletionWindow = 3;

        [Tooltip("The accepted H06-122 controller (read-only usage: the " +
                 "lab never writes bones and never submits).")]
        public AnatomicalWristLabController route;

        [Tooltip("Sample both sides every Update tick.")]
        public bool autoTick = true;

        public const string Provenance =
            "software-output virtual-hand actual-bone geometry; " +
            "no patient measurement";

        sealed class SideState
        {
            public Transform WristBone;
            public Transform ForearmBone;
            public AnatomicalWristMotionMapper Mapper;
            public bool Calibrated;
            // path editor
            public readonly System.Collections.Generic.List<PathWaypoint>
                Waypoints = new System.Collections.Generic.List<PathWaypoint>();
            public readonly System.Collections.Generic.List<Quaternion>
                WaypointLocals = new System.Collections.Generic.List<Quaternion>();
            // named path memory (SavePath/LoadPath)
            public readonly System.Collections.Generic.Dictionary<string,
                PathWaypoint[]> Saved = new System.Collections.Generic.Dictionary<string, PathWaypoint[]>();
            // playback
            public bool Playing;
            public bool Finished;
            public double DurationS = 1.0;
            public double StartTimestamp;
            public double LastSampleTimestamp = -1;
            public long LastSampleFrame = -1;
            // scoring
            public double LastErrorDeg = -1;
            public double MaxErrorDeg = -1;
            public int ScoredSamples;
            // finger posture (actual local bones, independent record)
            public readonly System.Collections.Generic.List<Transform>
                FingerBones = new System.Collections.Generic.List<Transform>();
            public readonly System.Collections.Generic.List<Quaternion>
                FingerBaseline = new System.Collections.Generic.List<Quaternion>();
            public double FingerDriftDeg = -1;
            public string LastRefusal = "none";
            public bool Failed;
            /// <summary>The most recent per-sample geodesic errors (the
            /// completion gate needs the last K samples in band).</summary>
            public readonly System.Collections.Generic.List<double>
                RecentErrors = new System.Collections.Generic.List<double>();
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        TextMesh _display;

        SideState Side(SeatedHandSide side)
        {
            switch (side)
            {
                case SeatedHandSide.Left: return _left;
                case SeatedHandSide.Right: return _right;
                default: return null;
            }
        }

        static WristSide Wrist(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? WristSide.Left : WristSide.Right;

        static bool NonFinite(Quaternion q) =>
            float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) ||
            float.IsNaN(q.w) || float.IsInfinity(q.x) ||
            float.IsInfinity(q.y) || float.IsInfinity(q.z) ||
            float.IsInfinity(q.w);

        static double Deg(Quaternion a, Quaternion b) =>
            Quaternion.Angle(a, b);

        static double Now() =>
            (double)System.Diagnostics.Stopwatch.GetTimestamp()
            / System.Diagnostics.Stopwatch.Frequency;

        // ---- binding and calibration ---------------------------------

        public bool BindBones(SeatedHandSide side, Transform wristBone,
            Transform forearmBone)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            s.WristBone = wristBone;
            s.ForearmBone = forearmBone;
            return true;
        }

        /// <summary>Resolves the actual Elena wrist bone (accepted segment
        /// rule) and its parent as the forearm reference.</summary>
        public bool AutoResolveBones(SeatedHandSide side)
        {
            var s = Side(side);
            if (s == null) return false;
            var acceptedRoot = GameObject.Find(
                AnatomicalWristLabController.RootName);
            if (acceptedRoot == null) return false;
            var hand = acceptedRoot.transform.Find(
                side == SeatedHandSide.Left
                    ? AnatomicalWristLabController.LeftHandName
                    : AnatomicalWristLabController.RightHandName);
            if (hand == null) return false;
            foreach (var t in hand.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && ElenaNativeRigProfile.MatchesBone(
                        t.name, WristBoneSegment))
                {
                    s.WristBone = t;
                    s.ForearmBone = t.parent;
                    return true;
                }
            }
            return false;
        }

        /// <summary>REMOVED (review 2026-12-08-0915): the runtime
        /// build-settings registration mutated global ProjectSettings.
        /// The saved task scene is loaded directly with
        /// EditorSceneManager.LoadSceneInPlayMode instead.</summary>

        /// <summary>Freezes BOTH sides' actual neutral: the wrist bone's
        /// LOCAL rotation into the accepted mapper calibration, the
        /// finger bones' local rotations as the posture baseline, and the
        /// forearm world frame as the PS twist axis reference.</summary>
        public bool CaptureNeutral()
        {
            bool ok = true;
            ok &= CaptureNeutralSide(SeatedHandSide.Left, _left);
            ok &= CaptureNeutralSide(SeatedHandSide.Right, _right);
            return ok;
        }

        bool CaptureNeutralSide(SeatedHandSide side, SideState s)
        {
            if (s.WristBone == null && !AutoResolveBones(side))
            {
                s.LastRefusal = "wrist-bone-missing";
                return false;
            }
            var cal = AnatomicalWristCalibration.Neutral(Wrist(side));
            cal.NeutralLocal = s.WristBone.localRotation;
            try
            {
                s.Mapper = new AnatomicalWristMotionMapper(cal,
                    AnatomicalWristMotionMapper.ProvenanceSoftwareReference);
            }
            catch (ArgumentException)
            {
                s.LastRefusal = "invalid-calibration";
                return false;
            }
            // finger posture baseline: every bone UNDER the wrist bone
            // (the wrist's own motion is the path, not posture)
            s.FingerBones.Clear();
            s.FingerBaseline.Clear();
            foreach (var t in s.WristBone.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == s.WristBone) continue;
                s.FingerBones.Add(t);
                s.FingerBaseline.Add(t.localRotation);
            }
            s.Waypoints.Clear();
            s.WaypointLocals.Clear();
            s.Playing = false;
            s.Finished = false;
            s.Failed = false;
            s.RecentErrors.Clear();
            s.LastErrorDeg = -1;
            s.MaxErrorDeg = -1;
            s.ScoredSamples = 0;
            s.FingerDriftDeg = -1;
            s.LastSampleFrame = -1;
            s.LastSampleTimestamp = -1;
            s.Calibrated = true;
            s.LastRefusal = "none";
            return true;
        }

        /// <summary>Composes anatomical angles (degrees) into the wrist
        /// bone's LOCAL rotation through the side's frozen accepted mapper
        /// — the known-answer writer tests use to play the operator's
        /// actual arm. Returns false when uncalibrated or out of ROM.</summary>
        public bool ComposeActualLocal(SeatedHandSide side, double feDeg,
            double ruDeg, double psDeg, out Quaternion localRotation)
        {
            localRotation = Quaternion.identity;
            var s = Side(side);
            if (s == null || !s.Calibrated || s.Mapper == null) return false;
            try
            {
                localRotation = s.Mapper.ComposeCommand(
                    new AnatomicalWristPose
                    {
                        FlexionExtensionRad = feDeg * Math.PI / 180.0,
                        RadialUlnarRad = ruDeg * Math.PI / 180.0,
                        PronationSupinationRad = psDeg * Math.PI / 180.0,
                    });
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        // ---- path editor -----------------------------------------------

        /// <summary>Appends a waypoint (typed refusals: invalid-side,
        /// not-calibrated, nonfinite-waypoint, rom-violation). The
        /// waypoint's local rotation is composed immediately so an
        /// out-of-ROM vertex is refused at EDIT time.</summary>
        public bool AddWaypoint(SeatedHandSide side, double feDeg,
            double ruDeg, double psDeg)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            if (!s.Calibrated)
            {
                s.LastRefusal = "not-calibrated";
                return false;
            }
            if (double.IsNaN(feDeg) || double.IsInfinity(feDeg) ||
                double.IsNaN(ruDeg) || double.IsInfinity(ruDeg) ||
                double.IsNaN(psDeg) || double.IsInfinity(psDeg))
            {
                s.LastRefusal = "nonfinite-waypoint";
                return false;
            }
            if (!ComposeActualLocal(side, feDeg, ruDeg, psDeg,
                    out var local))
            {
                s.LastRefusal = "rom-violation";
                return false;
            }
            s.Waypoints.Add(new PathWaypoint
            {
                FeDeg = feDeg,
                RuDeg = ruDeg,
                PsDeg = psDeg,
            });
            s.WaypointLocals.Add(local);
            s.LastRefusal = "waypoint-added";
            return true;
        }

        public int WaypointCount(SeatedHandSide side)
        {
            var s = Side(side);
            return s != null ? s.Waypoints.Count : -1;
        }

        /// <summary>Clears the side's editor path (playback stops).</summary>
        public bool ClearPath(SeatedHandSide side)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            s.Waypoints.Clear();
            s.WaypointLocals.Clear();
            s.Playing = false;
            s.Finished = false;
            s.Failed = false;
            s.RecentErrors.Clear();
            s.LastRefusal = "path-cleared";
            return true;
        }

        /// <summary>Saves the side's current editor path under a name.</summary>
        public bool SavePath(SeatedHandSide side, string name)
        {
            var s = Side(side);
            if (s == null || string.IsNullOrEmpty(name))
            {
                if (s != null) s.LastRefusal = "invalid-path-name";
                return false;
            }
            s.Saved[name] = s.Waypoints.ToArray();
            s.LastRefusal = "path-saved";
            return true;
        }

        /// <summary>Restores a saved path onto the side (playback stops;
        /// the editor path is REPLACED).</summary>
        public bool LoadPath(SeatedHandSide side, string name)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            if (string.IsNullOrEmpty(name) || !s.Saved.ContainsKey(name))
            {
                s.LastRefusal = "unknown-path-name";
                return false;
            }
            var saved = s.Saved[name];
            s.Waypoints.Clear();
            s.WaypointLocals.Clear();
            s.Playing = false;
            s.Finished = false;
            foreach (var w in saved)
                if (!AddWaypoint(side, w.FeDeg, w.RuDeg, w.PsDeg))
                    return false; // refusal already set
            s.LastRefusal = "path-loaded";
            return true;
        }

        // ---- playback and scoring --------------------------------------

        /// <summary>Starts wall-clock playback of the side's edited path
        /// (typed refusals: not-calibrated, invalid-side, path-too-short,
        /// nonfinite-duration).</summary>
        public bool BeginPlayback(SeatedHandSide side, double durationSeconds)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            if (!s.Calibrated)
            {
                s.LastRefusal = "not-calibrated";
                return false;
            }
            if (s.Waypoints.Count < 2)
            {
                s.LastRefusal = "path-too-short";
                return false;
            }
            if (double.IsNaN(durationSeconds) ||
                double.IsInfinity(durationSeconds) || durationSeconds <= 0)
            {
                s.LastRefusal = "nonfinite-duration";
                return false;
            }
            s.DurationS = durationSeconds;
            s.StartTimestamp = Now();
            s.Playing = true;
            s.Finished = false;
            s.Failed = false;
            s.RecentErrors.Clear();
            s.LastErrorDeg = -1;
            s.MaxErrorDeg = -1;
            s.ScoredSamples = 0;
            s.FingerDriftDeg = -1;
            s.LastSampleFrame = -1;
            s.LastRefusal = "none";
            return true;
        }

        /// <summary>Stops playback and clears the scoring state (the
        /// edited path is KEPT — reset-during-path returns to a clean
        /// non-playing state without losing the editor work).</summary>
        public bool ResetPlayback(SeatedHandSide side)
        {
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return false;
            }
            s.Playing = false;
            s.Finished = false;
            s.Failed = false;
            s.RecentErrors.Clear();
            s.LastErrorDeg = -1;
            s.MaxErrorDeg = -1;
            s.ScoredSamples = 0;
            s.LastRefusal = "playback-reset";
            return true;
        }

        /// <summary>The interpolated TARGET local rotation at the side's
        /// current playback parameter (unit test seam; ReadableStatus
        /// shows the same decomposition labels).</summary>
        public bool TargetLocalAt(SeatedHandSide side,
            out Quaternion targetLocal)
        {
            targetLocal = Quaternion.identity;
            var s = Side(side);
            if (s == null || !s.Playing || s.WaypointLocals.Count < 2)
                return false;
            double t = PathParameter(s);
            targetLocal = SlerpAlong(s, t);
            return true;
        }

        static double PathParameter(SideState s)
        {
            double elapsed = Now() - s.StartTimestamp;
            // the parameter runs into the hard-timeout margin (1.3) so the
            // end-of-path completion window can be evaluated over several
            // fresh samples before the run is marked failed
            double t = elapsed / s.DurationS;
            return Math.Min(t, 1.3);
        }

        static Quaternion SlerpAlong(SideState s, double t)
        {
            // uniform-duration segments between consecutive waypoints;
            // the target CLAMPS at the last waypoint (t > 1 holds it)
            float f = (float)(Math.Min(t, 1.0) * (s.WaypointLocals.Count - 1));
            int seg = Mathf.Min((int)f, s.WaypointLocals.Count - 2);
            float frac = f - seg;
            return Quaternion.Slerp(s.WaypointLocals[seg],
                s.WaypointLocals[seg + 1], frac);
        }

        void Update()
        {
            if (autoTick && (_left.Calibrated || _right.Calibrated))
            {
                Evaluate(SeatedHandSide.Left);
                Evaluate(SeatedHandSide.Right);
            }
        }

        /// <summary>One scoring tick against the ACTUAL bones: geodesic
        /// error between the actual wrist-bone LOCAL rotation and the
        /// interpolated target, plus the independent finger-posture drift.
        /// Typed refusals: invalid-side, not-playing, not-calibrated,
        /// wrist-bone-missing, duplicate-sample-time, nonfinite-rotation,
        /// stale-sample.</summary>
        public PathOutcome Evaluate(SeatedHandSide side)
        {
            System.IO.File.AppendAllText(
                "C:/Users/Ait/AppData/Local/Temp/pathlab-debug.log",
                side + " enter playing=" + Side(side)?.Playing +
                " cal=" + Side(side)?.Calibrated + "|");
            var s = Side(side);
            if (s == null)
            {
                _left.LastRefusal = "invalid-side";
                _right.LastRefusal = "invalid-side";
                return PathOutcome.Refused;
            }
            if (!s.Calibrated)
            {
                s.LastRefusal = "not-calibrated";
                return PathOutcome.Refused;
            }
            if (!s.Playing)
            {
                // a finished/failed run keeps its terminal verdict; the
                // auto-tick would otherwise overwrite it every frame
                if (s.Finished || s.Failed)
                {
                    s.LastRefusal = s.Finished ? "finished" : "failed";
                    return s.Finished ? PathOutcome.Finished
                        : PathOutcome.Lagging;
                }
                s.LastRefusal = "not-playing";
                return PathOutcome.Refused;
            }
            if (s.WristBone == null)
            {
                s.LastRefusal = "wrist-bone-missing";
                return PathOutcome.Refused;
            }
            double now = Now();
            if (s.LastSampleTimestamp >= 0 &&
                now - s.LastSampleTimestamp > 5.0)
            {
                s.LastRefusal = "stale-sample";
                return PathOutcome.Refused;
            }
            if (Time.frameCount == s.LastSampleFrame)
            {
                s.LastRefusal = "duplicate-sample-time";
                return PathOutcome.Refused;
            }
            Quaternion actual = s.WristBone.localRotation;
            if (NonFinite(actual))
            {
                s.LastRefusal = "nonfinite-rotation";
                return PathOutcome.Refused;
            }
            double t = PathParameter(s);
            Quaternion target = SlerpAlong(s, t);
            s.LastErrorDeg = Deg(actual, target);
            s.MaxErrorDeg = s.MaxErrorDeg < 0
                ? s.LastErrorDeg
                : Math.Max(s.MaxErrorDeg, s.LastErrorDeg);
            // finger posture: independent of the wrist path
            s.FingerDriftDeg = FingerDrift(s);
            s.ScoredSamples++;
            s.LastSampleFrame = Time.frameCount;
            s.LastSampleTimestamp = now;
            // review 2026-12-08-0915: playback TIME ending is not path
            // SUCCESS. Completion requires the path parameter to be done
            // AND the last CompletionWindow fresh actual samples to be
            // inside the tolerance; a frozen or lagging rig keeps
            // reporting Lagging until a hard timeout marks the run
            // FAILED (never a false Finished).
            if (t >= 1.0)
                s.RecentErrors.Add(s.LastErrorDeg);
            if (t >= 1.0 && s.RecentErrors.Count >= CompletionWindow &&
                WindowInBand(s))
            {
                s.Playing = false;
                s.Finished = true;
                s.LastRefusal = "none";
                return PathOutcome.Finished;
            }
            if (t >= 1.3)
            {
                s.Playing = false;
                s.Finished = false;
                s.Failed = true;
                s.LastRefusal = "path-end-out-of-tolerance";
                return PathOutcome.Lagging;
            }
            s.LastRefusal = "none";
            return s.LastErrorDeg <= DefaultToleranceDeg
                ? PathOutcome.Following
                : PathOutcome.Lagging;
        }

        /// <summary>True when the last CompletionWindow recorded errors
        /// are all inside the tolerance (no LINQ TakeLast: the project's
        /// API level does not guarantee it on the Mono runtime).</summary>
        static bool WindowInBand(SideState s)
        {
            for (int i = s.RecentErrors.Count - CompletionWindow;
                 i < s.RecentErrors.Count; i++)
                if (s.RecentErrors[i] > DefaultToleranceDeg) return false;
            return true;
        }

        double FingerDrift(SideState s)
        {
            double worst = 0;
            for (int i = 0; i < s.FingerBones.Count; i++)
            {
                var bone = s.FingerBones[i];
                if (bone == null) continue; // destroyed mid-run: skip
                Quaternion current = bone.localRotation;
                if (NonFinite(current)) continue;
                worst = Math.Max(worst, Deg(current, s.FingerBaseline[i]));
            }
            return worst;
        }

        // ---- readouts ---------------------------------------------------

        public double LastErrorDeg(SeatedHandSide side) =>
            Side(side)?.LastErrorDeg ?? -1;

        public double MaxErrorDeg(SeatedHandSide side) =>
            Side(side)?.MaxErrorDeg ?? -1;

        public double FingerDriftDeg(SeatedHandSide side) =>
            Side(side)?.FingerDriftDeg ?? -1;

        public bool IsPlaying(SeatedHandSide side) =>
            Side(side)?.Playing == true;

        public bool IsFinished(SeatedHandSide side) =>
            Side(side)?.Finished == true;

        /// <summary>True when the playback TIME ended with the actual pose
        /// outside the tolerance (a failed run, never a success).</summary>
        public bool IsFailed(SeatedHandSide side) =>
            Side(side)?.Failed == true;

        public string LastRefusal(SeatedHandSide side)
        {
            var s = Side(side);
            return s != null ? s.LastRefusal : "invalid-side";
        }

        /// <summary>Machine-readable record with the axis labels and the
        /// software-only provenance banner.</summary>
        public string ExportTrace(SeatedHandSide side)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var s = Side(side);
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"side\": \"").Append(side).Append('"');
            sb.Append(", \"provenance\": \"").Append(Provenance).Append('"');
            sb.Append(", \"axes\": \"").Append(AxisLabels).Append('"');
            if (s != null && s.Calibrated)
            {
                sb.Append(", \"waypoints\": ").Append(s.Waypoints.Count);
                sb.Append(", \"scoredSamples\": ").Append(s.ScoredSamples);
                sb.Append(", \"maxErrorDeg\": ")
                    .Append(s.MaxErrorDeg.ToString("0.000", inv));
                sb.Append(", \"lastErrorDeg\": ")
                    .Append(s.LastErrorDeg.ToString("0.000", inv));
                sb.Append(", \"fingerDriftDeg\": ")
                    .Append(s.FingerDriftDeg.ToString("0.000", inv));
                sb.Append(", \"finished\": ")
                    .Append(s.Finished ? "true" : "false");
            }
            sb.Append(", \"refusal\": \"")
                .Append(s != null ? s.LastRefusal : "invalid-side")
                .Append('"');
            sb.Append('}');
            return sb.ToString();
        }

        // ---- display -----------------------------------------------------

        void LateUpdate()
        {
            if (_display == null)
            {
                var root = GameObject.Find(RootName);
                if (root == null) return;
                var t = root.transform.Find(DisplayRootName);
                if (t == null) return;
                _display = t.GetComponent<TextMesh>();
                if (_display == null) return;
                AnatomicalWristLabController.EnsureDisplayFacing(t);
            }
            _display.text = ReadableStatus();
        }

        static string ReadableSide(SeatedHandSide side, SideState s)
        {
            if (s == null || !s.Calibrated)
                return side + ": not calibrated (" +
                       (s != null ? s.LastRefusal : "invalid-side") + ")";
            string state = s.Playing ? "playing" : s.Finished ? "finished"
                : "idle";
            return string.Format(
                "{0}: {1} | waypoints {2} | err {3:F1} deg (max {4:F1}) | " +
                "fingerDrift {5:F1} deg | FE/RU/forearm-PS axes | " +
                "refusal: {6}",
                side, state, s.Waypoints.Count, s.LastErrorDeg,
                s.MaxErrorDeg, s.FingerDriftDeg, s.LastRefusal);
        }

        public string ReadableStatus()
        {
            return "anatomical wrist path lab (observer; source: actual " +
                   "rig bones via the accepted mapper)\n" +
                   ReadableSide(SeatedHandSide.Left, _left) + "\n" +
                   ReadableSide(SeatedHandSide.Right, _right);
        }
    }
}
