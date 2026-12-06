// Task-owned H05-104 r8: status runner for the fingertip-target lab.
// The production HandInputRouter drives the route ITSELF in its own
// Update (once per frame, frame-guarded smoothing); this runner only
// keeps the lab's per-target status canvas honest. Calling RouteInput
// here as well applied the same proposal twice per frame (the provider
// branch has no frame guard) — r8 removes that second drive.
using System.Collections.Generic;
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
        FingertipTargetHandle[] _sceneHandles;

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

        void Start()
        {
            EnsureBridge();
            if (Bridge != null && Bridge.Left == null && Bridge.Right == null)
            {
                try { Bridge.RebuildLabs(); }
                catch (System.Exception e)
                {
                    Debug.LogWarning("[FingertipTargetLabRunner] lab initialization failed: " + e.Message);
                }
            }
            RefreshHandleMarkers();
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
            RefreshHandleMarkers();
            Bridge?.RefreshObservedStatus();
            // r8: NO RouteInput here — the router's own Update is the
            // single per-frame drive; a second call applied the same
            // proposal twice per frame (no frame guard in the provider
            // branch). This component only keeps the display honest.
            RefreshStatus();
            // r12 (review): the SCENE's own per-target labels — target
            // identity + numeric residual + source/refusal on task-owned
            // world-space TextMeshes, NOT an acceptance-test overlay.
            RefreshTargetLabels();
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

        // ---- r12: task-owned per-target world-space labels ------------
        // The review's finding on r11 was that the readable labels lived
        // only in the acceptance test's temporary overlay. These labels
        // belong to the SCENE: the runner creates/updates/retires them
        // every frame from the labs' own status, so any capture of the
        // unaugmented scene shows identity + residual + refusal per target.
        readonly Dictionary<string, TextMesh> _labels =
            new Dictionary<string, TextMesh>();

        void RefreshTargetLabels()
        {
            if (Bridge == null) return;
            var seen = new HashSet<string>();
            AppendLabels("L", Bridge.Left, seen);
            AppendLabels("R", Bridge.Right, seen);
            // retire labels for targets that no longer exist
            var dead = new List<string>();
            foreach (var kv in _labels)
                if (!seen.Contains(kv.Key)) dead.Add(kv.Key);
            foreach (var key in dead)
            {
                if (_labels[key] != null)
                    Destroy(_labels[key].gameObject);
                _labels.Remove(key);
            }
        }

        void RefreshHandleMarkers()
        {
            if (Bridge == null) return;
            if (_sceneHandles == null)
            {
                var found = new List<FingertipTargetHandle>();
                foreach (var handle in Resources.FindObjectsOfTypeAll<FingertipTargetHandle>())
                    if (handle != null && handle.gameObject.scene.IsValid() &&
                        handle.gameObject.scene == gameObject.scene)
                        found.Add(handle);
                _sceneHandles = found.ToArray();
            }
            foreach (var handle in _sceneHandles)
            {
                FingertipTargetLab lab = Bridge.GetLab(handle.Side);
                if (lab != null && lab.Targets.TryGetValue(handle.Digit, out var target))
                    handle.SetMarkerPosition(target);
                else
                {
                    if (lab != null)
                        handle.InitializeHomePosition(
                            lab.CurlPlaneTargetWorld(handle.Digit, 0f));
                    handle.ResetMarkerPosition();
                }
            }
        }

        /// <summary>
        /// Clears one hand's target epoch and returns its handles to their
        /// saved-scene positions. The other hand and its proposal are untouched.
        /// </summary>
        public bool ResetHand(string side)
        {
            if (Bridge == null) EnsureBridge();
            var lab = Bridge != null ? Bridge.GetLab(side) : null;
            if (lab == null) return false;
            lab.ClearAll();
            RefreshHandleMarkers();
            RefreshTargetLabels();
            RefreshStatus();
            return true;
        }

        void AppendLabels(string side, FingertipTargetLab lab, HashSet<string> seen)
        {
            if (lab == null) return;
            foreach (var status in lab.LastStatuses)
            {
                string id = side + "_" + DigitName(status.Digit);
                seen.Add(id);
                TextMesh mesh;
                if (!_labels.TryGetValue(id, out mesh) || mesh == null)
                {
                    var go = new GameObject("TargetLabel_" + id);
                    // world-space TextMesh: Camera.Render captures it into
                    // a RenderTexture where ScreenSpaceOverlay is omitted.
                    mesh = go.AddComponent<TextMesh>();
                    mesh.fontSize = 48;
                    mesh.characterSize = 0.004f;   // readable at ~1 m
                    mesh.anchor = TextAnchor.LowerCenter;
                    Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                    mesh.font = font;
                    mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                    go.transform.localScale = Vector3.one;
                    _labels[id] = mesh;
                }
                mesh.gameObject.transform.position = status.TargetPosition
                    + new Vector3(0f, 0.07f, 0f);
                mesh.text = id + " MANUAL->INFERRED"
                    + " target=" + FormatPosition(status.TargetPosition)
                    + " actual=" + FormatPosition(status.AchievedPosition)
                    + " err=" + status.ResidualM.ToString("F4") + "m"
                    + " solver=" + status.SolverResidualM.ToString("F4") + "m"
                    + (status.Reached ? " REACHED" : "")
                    + (string.IsNullOrEmpty(status.Refusal)
                        ? "" : " [" + status.Refusal + "]");
                mesh.color = status.Reached ? Color.green : Color.white;
                // face the (main) camera; batchmode captures use one
                var cam = Camera.main;
                if (cam != null)
                {
                    mesh.transform.LookAt(cam.transform);
                    mesh.transform.Rotate(0f, 180f, 0f); // TextMesh faces -Z
                }
            }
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
                    .Append(" target=").Append(FormatPosition(status.TargetPosition))
                    .Append(" actual=").Append(FormatPosition(status.AchievedPosition))
                    .Append(" error=").Append(status.ResidualM.ToString("F4")).Append("m")
                    .Append(" solver=").Append(status.SolverResidualM.ToString("F4")).Append("m");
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

        static string FormatPosition(Vector3 p) =>
            "(" + p.x.ToString("F3") + "," + p.y.ToString("F3") + "," +
            p.z.ToString("F3") + ")m";
    }
}
