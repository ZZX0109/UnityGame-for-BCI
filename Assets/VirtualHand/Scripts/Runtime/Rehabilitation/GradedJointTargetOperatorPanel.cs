using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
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

        void Update()
        {
            if (liveText != null) liveText.text = BuildReadout();
        }
    }
}
