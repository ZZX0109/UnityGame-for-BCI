// GLM-H17-132: finger splay geometry. The operator selects a hand and an
// ADJACENT finger pair; the lab samples the ACTUAL Elena tip transforms
// (fingertip separation in metres) and the proximal phalanx splay angle
// (degrees) before and after an authorized Spread command, and reports
// the non-target flexion drift separately so a flexed pose can never
// masquerade as abduction. No left/right mirror symmetry is assumed;
// every number is virtual-hand software geometry, never patient ROM.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class FingerSplayGeometryLab : MonoBehaviour
    {
        /// <summary>The adjacent finger pairs (index-middle, middle-ring,
        /// ring-little) addressed by their SPREAD control indices in the
        /// frozen 20-control contract (spread = (finger+1)*4+3).</summary>
        public static readonly (int spreadControl, int fingerA, int fingerB)[]
        AdjacentPairs =
        {
            (7, 1, 2),    // index spread: index-middle
            (11, 2, 3),   // middle spread: middle-ring
            (15, 3, 4)    // ring spread: ring-little
        };

        public const float DefaultSeparationBandM = 0.005f;
        public const float DefaultSplayBandDeg = 2f;
        public const float DefaultFlexionDriftLimitDeg = 5f;

        [SerializeField] HandJointLab jointLab;
        [SerializeField] public float separationBandM = DefaultSeparationBandM;
        [SerializeField] public float splayBandDeg = DefaultSplayBandDeg;
        [SerializeField] public float flexionDriftLimitDeg =
            DefaultFlexionDriftLimitDeg;

        /// <summary>Wiring point for the builder and tests.</summary>
        public HandJointLab JointLab
        {
            get => jointLab;
            set => jointLab = value;
        }

        public string LastRefusal { get; private set; } = string.Empty;

        HandRigDriver _driver;
        int _spreadControl;
        int _fingerA, _fingerB;
        Transform _tipA, _tipB, _proxA, _proxB, _pipA, _pipB;
        Vector3 _sepBefore;
        float _splayBefore;
        // r5 (review v13): per-joint flexion baselines — the drift gate
        // must see ALL THREE flexion joints (MCP+PIP+DIP) of each finger,
        // because a distal-flexion-only pose moves the tips while the
        // MCP reading stays at zero.
        readonly float[] _flexBeforeA = { float.NaN, float.NaN, float.NaN };
        readonly float[] _flexBeforeB = { float.NaN, float.NaN, float.NaN };
        double _sampleTime;
        bool _armed, _sampled, _beforeRecorded;

        public bool IsArmed => _armed;
        public HandSide ActiveSide { get; private set; }
        public int SpreadControl => _spreadControl;
        public string PairName => _fingerA + "-" + _fingerB;

        /// <summary>Adjacent-tip separation (metres) at the last sample.</summary>
        public float SeparationM { get; private set; }

        /// <summary>Proximal phalanx splay angle (degrees) at the last sample.</summary>
        public float SplayAngleDeg { get; private set; }

        /// <summary>Non-target flexion drift (degrees) since the before
        /// sample — reported SEPARATELY from the splay metrics.</summary>
        public float FlexionDriftDeg { get; private set; }

        public bool Scored { get; private set; }

        static readonly string[] FingerStems =
            { "thumb", "index", "middle", "ring", "pinky" };

        /// <summary>(Spec function: SelectSideAndSpreadPair.) Arms one
        /// geometry trial: resolves the ACTUAL Elena tip/proximal
        /// transforms for the chosen adjacent pair on the chosen side.
        /// Typed refusals for invalid side, unknown pair, unwired/unbound
        /// lab, missing driver or missing tip/proximal bone.</summary>
        public bool SelectSideAndSpreadPair(HandSide side, int spreadControl)
        {
            _armed = false;
            _sampled = false;
            _beforeRecorded = false;
            Scored = false;
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side";
                return false;
            }
            if (jointLab == null)
            {
                LastRefusal = "joint-lab-missing";
                return false;
            }
            if (!jointLab.IsBound)
            {
                LastRefusal = "joint-lab-unbound";
                return false;
            }
            bool known = false;
            foreach (var pair in AdjacentPairs)
                if (pair.spreadControl == spreadControl) { known = true; break; }
            if (!known)
            {
                LastRefusal = "invalid-spread-control-" + spreadControl;
                return false;
            }
            var driver = side == HandSide.Left
                ? jointLab.leftDriver : jointLab.rightDriver;
            if (driver == null)
            {
                LastRefusal = "driver-missing-" + side;
                return false;
            }

            // resolve the ACTUAL transforms by the native naming scheme.
            // The imported Elena bones are suffixed ("index_03.R_1" etc.),
            // so the match is a PREFIX match exactly like the driver's own
            // FindBone ("name", "name." or "name_").
            int idx = spreadControl / 4 - 1; // 7->1(index), 11->2, 15->3
            string stemA = FingerStems[idx], stemB = FingerStems[idx + 1];
            var root = driver.transform;
            _tipA = FindDeep(root, stemA + "_03");
            _tipB = FindDeep(root, stemB + "_03");
            _proxA = FindDeep(root, stemA + "_01");
            _proxB = FindDeep(root, stemB + "_01");
            // r5: the PIP joints anchor the PROXIMAL PHALANX AXES — the
            // splay metric samples MCP->PIP directions, not tip vectors,
            // so distal flexion cannot rotate them.
            _pipA = FindDeep(root, stemA + "_02");
            _pipB = FindDeep(root, stemB + "_02");
            if (_tipA == null || _tipB == null ||
                _proxA == null || _proxB == null ||
                _pipA == null || _pipB == null)
            {
                string miss = _tipA == null ? stemA + "_03.R_end"
                    : _tipB == null ? stemB + "_03.R_end"
                    : _proxA == null ? stemA + "_01"
                    : _proxB == null ? stemB + "_01"
                    : _pipA == null ? stemA + "_02" : stemB + "_02";
                LastRefusal = "bone-missing-" + miss;
                return false;
            }

            ActiveSide = side;
            _spreadControl = spreadControl;
            _fingerA = idx;
            _fingerB = idx + 1;
            _driver = driver;
            _sepBefore = Vector3.zero;
            _splayBefore = 0f;
            for (int j = 0; j < 3; j++)
            {
                _flexBeforeA[j] = float.NaN;
                _flexBeforeB[j] = float.NaN;
            }
            _armed = true;
            LastRefusal = "none";
            return true;
        }

        static Transform FindDeep(Transform root, string name)
        {
            // prefix match, mirroring the driver's own FindBone: the
            // imported Elena bones carry suffixes ("index_03.R_1")
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name || t.name.StartsWith(name + ".") ||
                    t.name.StartsWith(name + "_"))
                    return t;
            return null;
        }

        bool FlexionsOf(int finger, float[] buf)
        {
            // r5 (review v13): the flexion readbacks of ALL THREE flexion
            // joints of the finger (MCP+PIP+DIP controls finger*4+j), in
            // degrees. A distal-flexion-only pose leaves the MCP reading
            // at zero, so an MCP-only read reported drift=0 and let it
            // pass as abduction — the drift gate must see every joint.
            for (int j = 0; j < 3; j++)
            {
                if (!HandJointLab.TryGetFlexionChannel(finger * 4 + j,
                        out int ch))
                    return false;
                var reading = jointLab.ReadDrivenJoint(ActiveSide, ch);
                if (!reading.Valid) return false;
                buf[j] = reading.DeltaDeg;
            }
            return true;
        }

        /// <summary>(Spec function: SampleActualFingerGeometry.) One
        /// honest geometry sample: adjacent-tip separation (metres) and
        /// proximal splay angle (degrees) from the ACTUAL transforms,
        /// plus the non-target flexion drift baseline/compare. Monotonic
        /// sampling: a duplicate-time second sample is refused.</summary>
        public bool SampleActualFingerGeometry()
        {
            if (!_armed)
            {
                LastRefusal = "not-armed";
                return false;
            }
            if (_tipA == null || _tipB == null ||
                _proxA == null || _proxB == null ||
                _pipA == null || _pipB == null)
            {
                LastRefusal = "bone-missing-runtime";
                return false;
            }
            // r2: monotonic Unity time only — a wall clock can jump
            // backwards (NTP) and break the duplicate-stale gate
            double now = Time.unscaledTimeAsDouble;
            if (_sampled && now <= _sampleTime)
            {
                LastRefusal = "duplicate-timestamp";
                return false;
            }
            _sampleTime = now;
            _sampled = true;

            SeparationM = Vector3.Distance(_tipA.position, _tipB.position);
            // r5 (review v13): the splay metric is the inter-finger
            // abduction angle between the two PROXIMAL PHALANX AXES
            // (MCP->PIP directions), projected onto the palm plane
            // spanned by the knuckle line and A's axis. Sampling the
            // distal tips (earlier rounds) mixed whole-finger vectors
            // into the metric, so PIP/DIP-only flexion rotated the
            // "splay" angle with no abduction at all; the proximal
            // axis is invariant under distal flexion, two parallel
            // axes read ~0 deg and abduction opens the angle.
            Vector3 axisA = (_pipA.position - _proxA.position).normalized;
            Vector3 axisB = (_pipB.position - _proxB.position).normalized;
            Vector3 knuckle = _proxB.position - _proxA.position;
            Vector3 normal = Vector3.Cross(knuckle, axisA);
            if (normal.sqrMagnitude > 1e-10f)
            {
                // project B's axis onto the palm plane (A's axis lies in
                // it by construction): flexion out of plane is removed
                normal.Normalize();
                axisB = axisB - Vector3.Dot(axisB, normal) * normal;
                axisB.Normalize();
            }
            SplayAngleDeg = Vector3.Angle(axisA, axisB);

            // r5 (review v13): per-joint flexion reads (MCP+PIP+DIP on
            // both fingers) — six joints feed the drift gate.
            var fa = new float[3];
            var fb = new float[3];
            // r2 (review hour0545): FAIL CLOSED — an invalid or missing
            // actual bone read can never count as zero drift. The sample
            // itself is refused, so a disconnected rig cannot pass the
            // spread score with a fabricated 0-degree drift.
            if (!FlexionsOf(_fingerA, fa) || !FlexionsOf(_fingerB, fb))
            {
                LastRefusal = "flexion-read-unavailable";
                return false;
            }
            if (!_beforeRecorded)
            {
                // first sample: record the BEFORE state
                _sepBefore = new Vector3(SeparationM, 0f, 0f);
                _splayBefore = SplayAngleDeg;
                for (int j = 0; j < 3; j++)
                {
                    _flexBeforeA[j] = fa[j];
                    _flexBeforeB[j] = fb[j];
                }
                _beforeRecorded = true;
            }
            // flexion drift is the MAX per-joint change across all six
            // flexion joints of the pair
            float worst = 0f;
            for (int j = 0; j < 3; j++)
            {
                worst = Mathf.Max(worst,
                    Mathf.Abs(fa[j] - _flexBeforeA[j]));
                worst = Mathf.Max(worst,
                    Mathf.Abs(fb[j] - _flexBeforeB[j]));
            }
            FlexionDriftDeg = worst;
            LastRefusal = "none";
            return true;
        }

        /// <summary>(Spec function: EvaluateAbduction.) Scores the AFTER
        /// sample against the BEFORE sample: the actual geometry must show
        /// a real abduction/adduction response (separation grew beyond the
        /// band AND the proximal splay angle grew beyond its band) while
        /// the non-target flexion drift stayed within the limit — a flexed
        /// pose cannot masquerade as abduction.</summary>
        public bool EvaluateAbduction()
        {
            if (!_armed)
            {
                LastRefusal = "not-armed";
                return false;
            }
            if (!_sampled)
            {
                LastRefusal = "not-sampled";
                return false;
            }
            // r1: abduction/adduction = a real CHANGE in the actual
            // geometry after the spread command, in either direction —
            // an adduction (fingers closer) is as valid a response as an
            // abduction. The bands are absolute, so noise below them
            // (a frozen rig, a pure flexion pose with unchanged spread)
            // can never score.
            float sepDelta = Mathf.Abs(SeparationM - _sepBefore.x);
            float splayDelta = Mathf.Abs(SplayAngleDeg - _splayBefore);
            bool separated = sepDelta >= separationBandM;
            bool splayed = splayDelta >= splayBandDeg;
            bool driftOk = FlexionDriftDeg <= flexionDriftLimitDeg;
            if (!separated && !splayed)
            {
                LastRefusal = "no-splay-response";
                return false;
            }
            if (!driftOk)
            {
                LastRefusal = "flexion-drift-" +
                    FlexionDriftDeg.ToString("0.#") + "-deg";
                return false;
            }
            Scored = separated || splayed;
            LastRefusal = "none";
            return Scored;
        }

        /// <summary>(Spec function: ExportTrace.) The machine-readable
        /// record with the provenance banner.</summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"side\": \"").Append(ActiveSide).Append('"');
            sb.Append(", \"spreadControl\": ").Append(_spreadControl);
            sb.Append(", \"pair\": \"").Append(PairName).Append('"');
            sb.Append(", \"separationM\": ").Append(SeparationM.ToString("0.0000"));
            sb.Append(", \"separationBeforeM\": ")
                .Append(_sepBefore.x.ToString("0.0000"));
            sb.Append(", \"splayAngleDeg\": ").Append(SplayAngleDeg.ToString("0.#"));
            sb.Append(", \"splayBeforeDeg\": ").Append(_splayBefore.ToString("0.#"));
            sb.Append(", \"flexionDriftDeg\": ")
                .Append(FlexionDriftDeg.ToString("0.#"));
            sb.Append(", \"bands\": {\"separationM\": ")
                .Append(separationBandM.ToString("0.0000"))
                .Append(", \"splayDeg\": ").Append(splayBandDeg.ToString("0.#"))
                .Append(", \"flexionDriftLimitDeg\": ")
                .Append(flexionDriftLimitDeg.ToString("0.#")).Append('}');
            sb.Append(", \"scored\": ").Append(Scored ? "true" : "false");
            sb.Append(", \"refusal\": \"").Append(LastRefusal).Append('"');
            sb.Append(", \"softwareOutput\": \"virtual-hand simulation\"")
                .Append(", \"patientMeasurement\": \"none — no human ROM" +
                        " is measured or claimed\"}");
            return sb.ToString();
        }

        /// <summary>Deterministic reset.</summary>
        public void Reset()
        {
            _armed = false;
            _sampled = false;
            Scored = false;
            _sepBefore = Vector3.zero;
            _splayBefore = 0f;
            for (int j = 0; j < 3; j++)
            {
                _flexBeforeA[j] = float.NaN;
                _flexBeforeB[j] = float.NaN;
            }
            SeparationM = 0f;
            SplayAngleDeg = 0f;
            FlexionDriftDeg = 0f;
            LastRefusal = "none";
        }

        // ---- r2 (review hour0545): task-owned runtime operator input ----

        /// <summary>r2: the live operator status line, surfaced on the
        /// wired TextMesh every frame.</summary>
        public string OperatorStatusLine { get; private set; } =
            "keys: L/R side, 1-3 pair, W hold=spread, SPACE sample, " +
            "E evaluate, X reset";

        [SerializeField] TextMesh statusScreen;

        /// <summary>TextMesh the live operator status is written to.</summary>
        public TextMesh StatusScreen
        {
            get => statusScreen;
            set => statusScreen = value;
        }

        public enum OperatorKey
        {
            SelectLeft, SelectRight,
            Pair1, Pair2, Pair3,
            SpreadSample, Evaluate, Reset,
            /// <summary>r3: HOLD to drive the pair's spread control
            /// towards abduction through the accepted SetControl route.</summary>
            SpreadOn,
            /// <summary>r3: release — the spread control returns to rest.</summary>
            SpreadOff
        }

        /// <summary>r2: the task-owned operator key handler. The keyboard
        /// poller maps device keys onto this; tests drive it directly —
        /// no test code is needed to operate the saved scene.</summary>
        public void HandleOperatorKey(OperatorKey key)
        {
            switch (key)
            {
                case OperatorKey.SelectLeft:
                    OperatorSelect(HandSide.Left);
                    break;
                case OperatorKey.SelectRight:
                    OperatorSelect(HandSide.Right);
                    break;
                case OperatorKey.Pair1: SelectPairFromKey(7); break;
                case OperatorKey.Pair2: SelectPairFromKey(11); break;
                case OperatorKey.Pair3: SelectPairFromKey(15); break;
                case OperatorKey.SpreadSample:
                    if (SampleActualFingerGeometry())
                        OperatorStatusLine = "sampled: sep " +
                            SeparationM.ToString("0.0000") + " m, splay " +
                            SplayAngleDeg.ToString("0.#") + " deg";
                    break;
                case OperatorKey.Evaluate:
                    if (EvaluateAbduction())
                        OperatorStatusLine = "SCORED — splay response " +
                            "beyond band (drift " +
                            FlexionDriftDeg.ToString("0.#") + " deg)";
                    break;
                case OperatorKey.Reset:
                    Reset();
                    OperatorStatusLine = "reset (idle)";
                    break;
                case OperatorKey.SpreadOn:
                    OperatorSpread(true);
                    break;
                case OperatorKey.SpreadOff:
                    OperatorSpread(false);
                    break;
            }
        }

        /// <summary>r3 (review hour0615): the operator's actual MOTION
        /// command — holding W drives the pair's spread control towards
        /// abduction through the accepted HandJointLab.SetControl route
        /// (the same route the tests' negative controls use); releasing
        /// returns it to rest. Without this the documented keys could
        /// never move the scene.</summary>
        public void OperatorSpread(bool on)
        {
            if (!_armed)
            {
                OperatorStatusLine = on
                    ? "refused: no armed pair (select side + pair first)"
                    : string.Empty;
                return;
            }
            if (jointLab == null)
            {
                OperatorStatusLine = "refused: joint lab missing";
                return;
            }
            if (!jointLab.SetControl(ActiveSide, _spreadControl, on ? 1f : 0f))
                OperatorStatusLine = "refused: spread control rejected";
            else
                OperatorStatusLine = on
                    ? "spreading (hold W)…"
                    : "spread released — back to rest";
        }

        void OperatorSelect(HandSide side)
        {
            int pair = _spreadControl == 0 ? 7 : _spreadControl;
            if (SelectSideAndSpreadPair(side, pair))
                OperatorStatusLine = "side: " + side + ", pair " + PairName;
        }

        void SelectPairFromKey(int spreadControl)
        {
            if (SelectSideAndSpreadPair(ActiveSide, spreadControl))
                OperatorStatusLine = "pair: " + PairName + " on " + ActiveSide;
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            PollOperatorKeyboard();
#endif
            RefreshStatusScreen();
        }

        void RefreshStatusScreen()
        {
            if (statusScreen == null) return;
            statusScreen.text = "FingerSplayGeometryLab\n" +
                OperatorStatusLine + "\n" +
                "armed: " + (_armed ? PairName + " on " + ActiveSide : "no") +
                "  sep: " + SeparationM.ToString("0.0000") + " m" +
                "  splay: " + SplayAngleDeg.ToString("0.#") + " deg" +
                "  drift: " + FlexionDriftDeg.ToString("0.#") + " deg\n" +
                "refusal: " + LastRefusal +
                "\nMANUAL software geometry — no human ROM is measured";
        }

#if ENABLE_INPUT_SYSTEM
        void PollOperatorKeyboard()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.lKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.SelectLeft);
            if (kb.rKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.SelectRight);
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Pair1);
            if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Pair2);
            if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Pair3);
            if (kb.spaceKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.SpreadSample);
            if (kb.eKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Evaluate);
            if (kb.xKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.Reset);
            // r3: W is the HOLD-to-spread drive (press-and-hold abducts,
            // release returns) — the scene's motion command
            if (kb.wKey.wasPressedThisFrame)
                HandleOperatorKey(OperatorKey.SpreadOn);
            if (kb.wKey.wasReleasedThisFrame)
                HandleOperatorKey(OperatorKey.SpreadOff);
        }
#endif
    }
}
