// Task-owned H05-104 r7: per-frame runner for the fingertip-target lab.
// Drives the PRODUCTION HandInputRouter every frame (RouteInput with a
// positive dt) so the bridge's latest IK proposal reaches the sole
// HandRigDriver endpoint through the authorized route, and refreshes the
// status canvas. The runner owns the status canvas lifecycle so a
// reopened scene regains its display.
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Sits next to the FingertipTargetLabBridge and, every frame, drives
    /// the production HandInputRouter (the ONLY control writer) and
    /// refreshes the per-target status readout (residual, reached,
    /// refusal). The router polls the bridge's IHandPoseProvider; this
    /// component never writes controls itself.
    /// </summary>
    public class FingertipTargetLabRunner : MonoBehaviour
    {
        [Tooltip("Bridge driven every frame. Auto-resolved from this object when empty.")]
        public FingertipTargetLabBridge Bridge;

        [Tooltip("Production router driven every frame. Auto-resolved from this object when empty.")]
        public HandInputRouter Router;

        [Tooltip("Status canvas text refreshed every frame. Auto-created when empty.")]
        public Canvas StatusCanvas;

        [Tooltip("Status text element inside the canvas. Auto-created when empty.")]
        public UnityEngine.UI.Text StatusText;

        const string CanvasName = "LabStatusCanvas";

        void Awake()
        {
            EnsureBridge();
            EnsureRouter();
            EnsureCanvas();
        }

        void OnEnable()
        {
            // A reopened scene disables nothing, but re-running the
            // self-heal here is harmless and covers all re-entry orders.
            EnsureBridge();
            EnsureRouter();
            EnsureCanvas();
        }

        void Update()
        {
            if (Bridge == null) EnsureBridge();
            if (Router == null) EnsureRouter();
            if (StatusCanvas == null || StatusText == null) EnsureCanvas();
            // r7: the authorized control route runs EVERY frame through
            // the production router with the real frame delta.
            if (Router != null) Router.RouteInput(Time.deltaTime);
            RefreshStatus();
        }

        void EnsureBridge()
        {
            if (Bridge != null) return;
            Bridge = GetComponent<FingertipTargetLabBridge>();
            if (Bridge == null)
                Bridge = GetComponentInChildren<FingertipTargetLabBridge>(true);
        }

        void EnsureRouter()
        {
            if (Router != null) return;
            Router = GetComponent<HandInputRouter>();
            if (Router == null)
                Router = GetComponentInChildren<HandInputRouter>(true);
        }

        void EnsureCanvas()
        {
            if (StatusCanvas != null && StatusText != null) return;

            var existing = transform.Find(CanvasName);
            if (existing != null)
            {
                if (StatusCanvas == null)
                    StatusCanvas = existing.GetComponent<Canvas>();
                if (StatusText == null)
                    StatusText = existing.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (StatusCanvas != null && StatusText != null) return;
            }

            // Build a minimal world-space canvas.
            var canvasGo = new GameObject(CanvasName);
            canvasGo.transform.SetParent(transform, false);
            canvasGo.transform.localPosition = new Vector3(0f, 0.6f, 0f);
            StatusCanvas = canvasGo.AddComponent<Canvas>();
            StatusCanvas.renderMode = RenderMode.WorldSpace;
            StatusCanvas.worldCamera = Camera.main;
            var scaler = canvasGo.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 10f;
            canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

            var textGo = new GameObject("StatusText");
            textGo.transform.SetParent(canvasGo.transform, false);
            StatusText = textGo.AddComponent<UnityEngine.UI.Text>();
            StatusText.alignment = TextAnchor.UpperLeft;
            StatusText.fontSize = 24;
            StatusText.color = Color.white;
            StatusText.rectTransform.sizeDelta = new Vector2(600f, 240f);
            StatusText.rectTransform.localPosition = Vector3.zero;
        }

        void RefreshStatus()
        {
            if (Bridge == null || StatusText == null) return;
            StatusText.text = BuildStatusText();
        }

        string BuildStatusText()
        {
            var sb = new System.Text.StringBuilder();
            AppendSide(sb, "L", Bridge.Left);
            AppendSide(sb, "R", Bridge.Right);
            if (sb.Length == 0) sb.Append("no targets set");
            return sb.ToString();
        }

        static void AppendSide(System.Text.StringBuilder sb, string side,
            FingertipTargetLab lab)
        {
            if (lab == null) return;
            var statuses = lab.LastStatuses;
            if (statuses == null || statuses.Count == 0)
            {
                sb.Append(side).Append(": no targets\n");
                return;
            }
            foreach (var status in statuses)
            {
                sb.Append(side).Append(' ').Append(DigitName(status.Digit))
                    .Append(": ").Append(status.Reached ? "reached" : "unreached")
                    .Append(" residual=").Append(status.ResidualM.ToString("F4")).Append("m");
                if (!string.IsNullOrEmpty(status.Refusal))
                    sb.Append(" refusal=").Append(status.Refusal);
                sb.Append('\n');
            }
        }

        static string DigitName(int digit)
        {
            switch (digit)
            {
                case 0: return "thumb";
                case 1: return "index";
                case 2: return "middle";
                case 3: return "ring";
                case 4: return "little";
                default: return digit.ToString();
            }
        }
    }
}
