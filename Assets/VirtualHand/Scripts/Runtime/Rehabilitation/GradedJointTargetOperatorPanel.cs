using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-140 (review R4): task-owned operator surface for the saved
    /// GradedJointTargetLab.unity scene. Selectable side/finger, three
    /// bounded MCP/PIP/DIP degree goals, tolerance/dwell, apply + reset,
    /// and a LIVE both-hands readout (target/actual/error per joint,
    /// dwell, source, refusal). The graded algorithm itself is NOT
    /// touched — every scoring path stays inside the lab's gated
    /// ObserveActual. No shared Host/Router/Driver edits.
    /// </summary>
    public class GradedJointTargetOperatorPanel : MonoBehaviour
    {
        [Tooltip("The graded per-joint target lab (task-owned).")]
        public GradedJointTargetLab lab;

        [Header("Runtime bootstrap (saved scene; review R8)")]
        [Tooltip("The saved scene ships the authorized router DISABLED " +
                 "(its Awake claims both drivers exclusively, which " +
                 "would break the JointLab bind). The panel activates it " +
                 "at runtime AFTER the bind, then issues the MANUAL " +
                 "grant — no test reflection needed.")]
        public GameObject routerObject;
        [Tooltip("The saved scene's authorized ingress host.")]
        public VirtualHandHost authorizationHost;

        AuthorizedHandInputGrant _runtimeGrant;
        long _frameRevision;
        float[] _heldControls;
        int _holdChannel = -1;

        /// <summary>True once the runtime bootstrap issued the MANUAL
        /// grant (UI-driven holds can be submitted).</summary>
        public bool RuntimeGrantActive => _runtimeGrant != null;

        [Header("UI bindings (saved scene)")]
        public Dropdown sideDropdown;
        public Dropdown fingerDropdown;
        public InputField mcpField;
        public InputField pipField;
        public InputField dipField;
        public InputField toleranceField;
        public InputField dwellField;
        public Button applyButton;
        public Button resetButton;
        public Text liveText;

        [Tooltip("Bounded operator input: max |tolerance| deg.")]
        public float maxToleranceDeg = 45f;
        [Tooltip("Bounded operator input: max dwell seconds.")]
        public float maxDwellSeconds = 30f;

        [Header("r12: held-H cadence (documented operator action)")]
        [Tooltip("Seconds between two re-submissions while H is " +
                 "held down (a fresh revision each time, so the " +
                 "runtime sampling loop consumes fresh routed " +
                 "frames).")]
        public float holdCadence = 0.1f;
        double _lastHoldResubmit;

        static readonly string[] SideNames = { "left", "right" };

        /// <summary>Side labels for the operator readout (left/right).</summary>
        public static IReadOnlyList<string> SideNamesAvailable => SideNames;

        /// <summary>Result of the last Apply attempt, surfaced for UI and
        /// tests alike (the lab refusal is echoed in the live readout).</summary>
        public string LastOperatorRefusal { get; private set; } =
            string.Empty;

        /// <summary>Bounded, typed operator apply. Returns false with a
        /// typed refusal echo when anything is out of bounds; the lab's
        /// own ConfigureJointTargets stays the single source of truth for
        /// the graded configuration.</summary>
        public bool ApplyOperatorSelection(int sideIndex, int fingerIndex,
            float[] targetsDeg, float toleranceDeg, float dwellSeconds)
        {
            LastOperatorRefusal = string.Empty;
            if (lab == null)
            {
                LastOperatorRefusal = "operator-lab-missing";
                return false;
            }
            if (sideIndex < 0 || sideIndex > 1)
            {
                LastOperatorRefusal = "operator-side-out-of-range";
                return false;
            }
            var names = lab.FingerNamesAvailable;
            if (fingerIndex < 0 || fingerIndex >= names.Count)
            {
                LastOperatorRefusal = "operator-finger-out-of-range";
                return false;
            }
            if (targetsDeg == null || targetsDeg.Length != 3)
            {
                LastOperatorRefusal = "operator-targets-must-be-3";
                return false;
            }
            foreach (var t in targetsDeg)
            {
                if (float.IsNaN(t) || float.IsInfinity(t) ||
                    Mathf.Abs(t) > lab.maxTargetDeg)
                {
                    LastOperatorRefusal = "operator-target-out-of-range-deg " +
                        t.ToString("0.###", CultureInfo.InvariantCulture) +
                        " (bounded ±" + lab.maxTargetDeg.ToString("0",
                            CultureInfo.InvariantCulture) + ")";
                    return false;
                }
            }
            if (float.IsNaN(toleranceDeg) || toleranceDeg <= 0f ||
                toleranceDeg > maxToleranceDeg)
            {
                LastOperatorRefusal = "operator-tolerance-out-of-range-deg " +
                    toleranceDeg.ToString("0.###",
                        CultureInfo.InvariantCulture) + " (bounded (0," +
                    maxToleranceDeg.ToString("0",
                        CultureInfo.InvariantCulture) + "))";
                return false;
            }
            if (float.IsNaN(dwellSeconds) || dwellSeconds < 0f ||
                dwellSeconds > maxDwellSeconds)
            {
                LastOperatorRefusal = "operator-dwell-out-of-range-s " +
                    dwellSeconds.ToString("0.###",
                        CultureInfo.InvariantCulture) + " (bounded [0," +
                    maxDwellSeconds.ToString("0",
                        CultureInfo.InvariantCulture) + "))";
                return false;
            }
            var side = sideIndex == 0 ? HandSide.Left : HandSide.Right;
            bool ok = lab.ConfigureJointTargets(side, names[fingerIndex],
                targetsDeg, toleranceDeg, dwellSeconds);
            if (!ok) LastOperatorRefusal = "lab-refusal " + lab.LastRefusal;
            return ok;
        }

        /// <summary>Bounded reset of the graded configuration.</summary>
        public void ResetOperator()
        {
            LastOperatorRefusal = string.Empty;
            _operatorHold = false;
            if (lab != null) lab.Reset();
        }

        /// <summary>Reads the saved-scene UI controls and applies them
        /// (wired to the Apply button). Tests call the typed overload
        /// above directly; this is the operator path.</summary>
        public void ApplyFromUi()
        {
            var targets = new[]
            {
                ParseDeg(mcpField), ParseDeg(pipField), ParseDeg(dipField)
            };
            float tol = ParseField(toleranceField);
            float dwell = ParseField(dwellField);
            if (targets[0] != targets[0])
            {
                LastOperatorRefusal = "operator-mcp-not-a-number";
                return;
            }
            if (targets[1] != targets[1])
            {
                LastOperatorRefusal = "operator-pip-not-a-number";
                return;
            }
            if (targets[2] != targets[2])
            {
                LastOperatorRefusal = "operator-dip-not-a-number";
                return;
            }
            if (tol != tol)
            {
                LastOperatorRefusal = "operator-tolerance-not-a-number";
                return;
            }
            if (dwell != dwell)
            {
                LastOperatorRefusal = "operator-dwell-not-a-number";
                return;
            }
            ApplyOperatorSelection(
                sideDropdown != null ? sideDropdown.value : 1,
                fingerDropdown != null ? fingerDropdown.value : 1,
                targets, tol, dwell);
        }

        static float ParseDeg(InputField f)
        {
            if (f == null) return float.NaN;
            return float.TryParse(f.text, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var v)
                ? v : float.NaN;
        }

        static float ParseField(InputField f) => ParseDeg(f);

        /// <summary>Live BOTH-HANDS readout: per-joint target/actual/
        /// error, dwell, source and the typed refusals.</summary>
        public string BuildReadout()
        {
            var sb = new StringBuilder();
            sb.AppendLine("GRADED JOINT TARGET - operator panel");
            var report = lab != null ? lab.Evaluate() : null;
            bool configured = lab != null && lab.Configured;
            for (int s = 0; s < 2; s++)
            {
                var sideName = s == 0 ? "left" : "right";
                sb.Append("[").Append(sideName).Append("]");
                if (!configured ||
                    (lab.ConfiguredSide == HandSide.Left) != (s == 0))
                {
                    sb.AppendLine(" not configured -");
                    continue;
                }
                if (report == null)
                {
                    sb.AppendLine(" configuring...");
                    continue;
                }
                sb.Append(" target=[");
                sb.Append(Fmt(report.TargetDeg));
                sb.Append("] actual=[");
                sb.Append(Fmt(report.ActualDeg));
                sb.Append("] error=[");
                sb.Append(Fmt(report.ErrorDeg));
                sb.AppendLine("]");
                sb.Append("  dwell=");
                sb.Append(report.ValidDwellSeconds.ToString("0.00",
                    CultureInfo.InvariantCulture));
                sb.Append("s achieved=");
                sb.Append(report.Achieved);
                sb.Append(" source=");
                sb.Append(report.Source);
                sb.Append(" refusal=");
                sb.AppendLine(string.IsNullOrEmpty(lab.LastRefusal)
                    ? "-"
                    : lab.LastRefusal);
            }
            if (!string.IsNullOrEmpty(LastOperatorRefusal))
                sb.AppendLine("operator: " + LastOperatorRefusal);
            return sb.ToString().TrimEnd();
        }

        static string Fmt(float[] v)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < v.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(v[i].ToString("0.##",
                    CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>r8 (review R8): runtime bootstrap of the accepted
        /// authorized MANUAL path — bind the JointLab FIRST (the router
        /// claim would break CacheBones), then activate the shipped-
        /// disabled router and issue the grant. Called from Start on the
        /// saved scene, no test reflection involved.</summary>
        public void BootstrapAuthorizedInput()
        {
            if (lab == null || authorizationHost == null ||
                routerObject == null)
                return;
            if (!lab.lab.IsBound) lab.lab.Bind();
            // r13 (review v37): NORMAL router activation only - the
            // router's own Update tick routes every admitted frame, so
            // the operator path never touches the test-only
            // RouteInputForTesting entry.
            if (!routerObject.activeSelf) routerObject.SetActive(true);

            if (_runtimeGrant == null &&
                authorizationHost.TryAuthorizeSoftwareInput(
                    AuthorizedHandInputSource.Manual, "operator-panel",
                    out _runtimeGrant, out _))
            {
                lab.inputRouter = authorizationHost.inputRouter;
            }
        }

        void Start() => BootstrapAuthorizedInput();

        /// <summary>r8 (review R8): bounded finger-control input through
        /// the authorized lane. The three flexion channels of the
        /// configured finger are commanded directly from the UI; the
        /// router's own Update tick routes the frame and drives the REAL
        /// Elena bones — no second bone writer, no direct Transform
        /// writes. Returns false with a typed refusal outside [0,1].</summary>
        public bool HoldFinger(int firstChannel, float[] flexions)
        {
            LastOperatorRefusal = string.Empty;
            if (_runtimeGrant == null || authorizationHost == null)
            {
                LastOperatorRefusal = "operator-lane-not-bootstrapped";
                return false;
            }
            if (flexions == null || flexions.Length != 3)
            {
                LastOperatorRefusal = "operator-hold-needs-3-values";
                return false;
            }
            foreach (var f in flexions)
            {
                if (float.IsNaN(f) || f < 0f || f > 1f)
                {
                    LastOperatorRefusal =
                        "operator-hold-out-of-range " +
                        f.ToString("0.###",
                            CultureInfo.InvariantCulture) +
                        " (bounded 0..1)";
                    return false;
                }
            }
            var controls = new float[20];
            controls[3] = 0.5f; controls[7] = 0.5f;
            controls[11] = 0.5f; controls[15] = 0.5f;
            controls[19] = 0.5f;
            for (int i = 0; i < 3; i++)
                controls[HandJointLab.FlexionControlIndices[
                    firstChannel + i]] = flexions[i];
            _heldControls = controls;
            _holdChannel = firstChannel;
            // r10 (review R9): submit ONCE — the router's own Update tick
            // then routes the lane every frame and the composer slews
            // naturally to the commanded pose (no per-frame
            // resubmission, no foreign tick domain, no overshoot)
            return SubmitHeldFrame();
        }

        bool SubmitHeldFrame()
        {
            _frameRevision++;
            var seat = lab != null && lab.Configured &&
                       lab.ConfiguredSide == HandSide.Left
                ? SeatedHandSide.Left : SeatedHandSide.Right;
            var frame = new AuthorizedHandInputFrame(
                seat, AuthorizedHandInputSource.Manual,
                "operator-panel", 1, _frameRevision,
                Time.realtimeSinceStartupAsDouble, _heldControls);
            bool ok = authorizationHost.TrySubmitAuthorizedInput(
                _runtimeGrant, frame, out var decision);
            if (!ok)
                LastOperatorRefusal = "operator-frame-refused " +
                    decision.Refusal + " " + decision.Detail;
            return ok;
        }

        void Update()
        {
            if (liveText != null) liveText.text = BuildReadout();
            // the held pose STAYS as the last submitted lane frame; the
            // router's own Update tick keeps routing it to the rig every
            // frame — no per-frame resubmission (a fresh revision each
            // tick would keep the composer identity flapping)

            // r11 (review 2026-12-08-2018): a REAL operator key path —
            // H holds the CONFIGURED partial-angle target through the
            // authorized lane (bounded 0..1 flexions derived from the
            // configured target scaled into the command domain), so the
            // saved scene is operable from normal input alone.
            if (Input.GetKeyDown(KeyCode.H)) BeginOperatorHold();
            if (Input.GetKeyUp(KeyCode.H)) EndOperatorHold();

            // r12 (review 2026-12-08-2215): the hold cadence runs in
            // the OperatorHoldRoutine coroutine (started by the H
            // key-down / BeginOperatorHold) — a fresh authorized
            // revision every documented 0.1 s, so the lab's runtime
            // sampling loop always has a newly routed frame to consume.
        }

        /// <summary>r12: whether the documented CONTINUOUS operator
        /// hold is active (H held down, or the explicit action taken).
        /// </summary>
        public bool OperatorHoldActive => _operatorHold;
        bool _operatorHold;

        /// <summary>r12 (review 2026-12-08-2215): the EXPLICIT
        /// continuous operator action — runs the documented cadence (a
        /// fresh authorized revision every holdCadence seconds until
        /// EndOperatorHold/Reset). This is what the H key-down maps
        /// onto. The first hold of a configuration starts with the
        /// documented calibration phase (a half-curl, converged and
        /// recorded by the lab, then back to open) so the
        /// degree-to-command conversion stays task-owned and MEASURED.
        /// </summary>
        public bool BeginOperatorHold()
        {
            if (lab == null || !lab.Configured)
            {
                LastOperatorRefusal = "no-target-configured";
                return false;
            }
            if (!_operatorHold)
            {
                _operatorHold = true;
                _lastHoldResubmit = 0;
                StartCoroutine(OperatorHoldRoutine());
            }
            return true;
        }

        /// <summary>r12: ends the continuous hold (the H key-up maps
        /// here; the last submitted lane frame keeps routing).</summary>
        public void EndOperatorHold() => _operatorHold = false;

        System.Collections.IEnumerator OperatorHoldRoutine()
        {
            // documented calibration phase: half-curl -> converge ->
            // RECORD AT THE HALF-CURL POSE -> open -> converge (the
            // recorded deltas are the half-curl response, so the
            // degree-to-command conversion is task-owned and measured)
            lab.RecordHalfCurl(null);
            for (int phase = 0; phase < 2 && _operatorHold; phase++)
            {
                var flex = phase == 0 ? 0.5f : 0f;
                HoldFinger(lab.ConfiguredFirstChannel(),
                    new[] { flex, flex, flex });
                // converge: wait until three consecutive bone polls
                // agree within 0.5 degrees (the composer slew is done)
                var last = float.NaN;
                int stable = 0;
                for (int i = 0; i < 600 && stable < 3 && _operatorHold; i++)
                {
                    yield return new WaitForSecondsRealtime(0.05f);
                    var r = lab.lab.ReadDrivenJoint(
                        lab.ConfiguredSide, lab.ConfiguredFirstChannel());
                    if (!r.Valid) continue;
                    stable = Mathf.Abs(r.DeltaDeg - last) < 0.5f
                        ? stable + 1 : 0;
                    last = r.DeltaDeg;
                }
                if (phase == 0)
                {
                    // AT the settled half-curl pose: the actual-bone
                    // deltas ARE the measured response
                    var reading = new float[3];
                    bool allValid = true;
                    for (int j = 0; j < 3; j++)
                    {
                        var r = lab.lab.ReadDrivenJoint(
                            lab.ConfiguredSide,
                            lab.ConfiguredFirstChannel() + j);
                        if (!r.Valid) { allValid = false; break; }
                        reading[j] = r.DeltaDeg;
                    }
                    lab.RecordHalfCurl(allValid ? reading : null);
                }
            }
            // the measured half-curl makes the conversion exact;
            // until then the runtime keeps submitting the conservative
            // estimate every cadence tick (documented: 0.1 s)
            _lastHoldResubmit = 0;
            while (_operatorHold)
            {
                if (Time.realtimeSinceStartupAsDouble -
                    _lastHoldResubmit > holdCadence)
                {
                    _lastHoldResubmit =
                        Time.realtimeSinceStartupAsDouble;
                    HoldConfiguredTargetFromUi();
                }
                yield return null;
            }
        }

        /// <summary>The keyboard route: derive the bounded flexions from
        /// the configured partial-angle target and submit them through
        /// the authorized HoldFinger lane (same seam the UI button uses).
        /// Returns false with the typed refusal when nothing is
        /// configured.</summary>
        public bool HoldConfiguredTargetFromUi()
        {
            if (lab == null || !lab.Configured)
            {
                LastOperatorRefusal = "no-target-configured";
                return false;
            }
            // the configured target in bone degrees, scaled by the
            // lab's own degree->command proportionality (measured at
            // configure); bounded 0..1 by construction
            var flexions = lab.ConfiguredTargetCommandFractions();
            return HoldFinger(lab.ConfiguredFirstChannel(), flexions);
        }

    }
}
