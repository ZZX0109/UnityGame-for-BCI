// Task-owned H05-104 r8: status runner for the fingertip-target lab.
// The production HandInputRouter drives the route ITSELF in its own
// Update (once per frame, frame-guarded smoothing); this runner only
// keeps the lab's per-target status canvas honest. Calling RouteInput
// here as well applied the same proposal twice per frame (the provider
// branch has no frame guard) — r8 removes that second drive.
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Sits next to the FingertipTargetLabBridge and refreshes the
    /// per-target status readout (residual, reached, refusal) every frame.
    /// The control route belongs to the production HandInputRouter alone.
    /// </summary>
    public class FingertipTargetLabRunner : MonoBehaviour
    {
        [Tooltip("Bridge whose status is shown. Auto-resolved from this object when empty.")]
        public FingertipTargetLabBridge Bridge;

        [Tooltip("Production router (reference only, status display). Auto-resolved when empty.")]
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
            EnsureProviderRegistration();
            EnsureCanvas();
        }

        void OnEnable()
        {
            // A reopened scene disables nothing, but re-running the
            // self-heal here is harmless and covers all re-entry orders.
            EnsureBridge();
            EnsureRouter();
            EnsureProviderRegistration();
            EnsureCanvas();
        }

        /// <summary>
        /// r10: HandInputRouter.providers is an IHandPoseProvider[] — Unity
        /// does not serialize interface arrays, so the registration made by
        /// the builder does NOT survive a scene reload. Re-register the
        /// bridge here so the SAVED scene routes after a fresh load (the
        /// router keeps polling in its own Update; this only fixes the
        /// provider list, never a second drive).
        /// </summary>
        void EnsureProviderRegistration()
        {
            if (Router == null || Bridge == null) return;
            var list = Router.providers != null
                ? new System.Collections.Generic.List<IHandPoseProvider>(Router.providers)
                : new System.Collections.Generic.List<IHandPoseProvider>();
            if (list.Contains((IHandPoseProvider)Bridge)) return;
            list.Add(Bridge);
            Router.providers = list.ToArray();
        }

        void Update()
        {
            if (Bridge == null) EnsureBridge();
            if (Router == null) EnsureRouter();
            if (StatusCanvas == null || StatusText == null) EnsureCanvas();
            // r8: NO RouteInput here — the router's own Update is the
            // single per-frame drive; a second call applied the same
            // proposal twice per frame (no frame guard in the provider
            // branch). This component only keeps the display honest.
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
