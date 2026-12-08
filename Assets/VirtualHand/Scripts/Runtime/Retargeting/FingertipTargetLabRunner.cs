// Neuralife A4: authorized-frame publisher and status runner for the
// fingertip-target lab. The runner submits one versioned MANUAL frame per
// active hand through VirtualHandHost. HandInputRouter remains the only
// component that writes the Elena rigs; the IK bridge is not registered as
// a polled IHandPoseProvider.
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Sits next to the FingertipTargetLabBridge, submits its proposals via
    /// the existing Host authorization seam, and refreshes the per-target
    /// status readout. It never writes a bone or calls Router.RouteInput.
    /// </summary>
    // Publish at -6 so HandInputRouter (-5) consumes this frame's proposal
    // before LateUpdate reads back the resulting Elena pose.
    [DefaultExecutionOrder(-6)]
    public class FingertipTargetLabRunner : MonoBehaviour
    {
        [Tooltip("Bridge whose status is shown. Auto-resolved from this object when empty.")]
        public FingertipTargetLabBridge Bridge;

        [Tooltip("Production router (reference only, status display). Auto-resolved when empty.")]
        public HandInputRouter Router;

        [Tooltip("The existing Host that authorizes IK frames. Auto-resolved when empty.")]
        public VirtualHandHost Host;

        [Tooltip("Status canvas text refreshed every frame. Auto-created when empty.")]
        public Canvas StatusCanvas;

        [Tooltip("Status text element inside the canvas. Auto-created when empty.")]
        public UnityEngine.UI.Text StatusText;

        const string CanvasName = "LabStatusCanvas";
        static readonly string[] ActualTipSegments =
        {
            "thumb_03.R_end", "index_03.R_end", "middle_03.R_end",
            "ring_03.R_end", "pinky_03.R_end",
        };
        public const string AuthorizedSourceId = "fingertip-target-lab";
        static long s_epochSequence = System.DateTime.UtcNow.Ticks;
        readonly long[] _sideEpochs = new long[2];
        readonly long[] _sideRevisions = new long[2];
        readonly double[] _lastTimestamps = { -1d, -1d };
        readonly bool[] _sideSubmitted = new bool[2];
        AuthorizedHandInputGrant _grant;
        double _nextAuthorizationAttemptS;
        double _nextLabBindAttemptS;
        string _routeStatus = "WAITING_FOR_HOST";
        string _labBindError = string.Empty;

        void Awake()
        {
            EnsureBridge();
            EnsureRouter();
            EnsureHost();
            EnsureLabs();
            RemoveLegacyBridgeProvider();
            EnsureCanvas();
        }

        void OnEnable()
        {
            // A reopened scene disables nothing, but re-running the
            // self-heal here is harmless and covers all re-entry orders.
            EnsureBridge();
            EnsureRouter();
            EnsureHost();
            EnsureLabs();
            RemoveLegacyBridgeProvider();
            EnsureCanvas();
        }

        void Update()
        {
            if (Bridge == null) EnsureBridge();
            if (Router == null) EnsureRouter();
            if (Host == null) EnsureHost();
            EnsureLabs();
            if (StatusCanvas == null || StatusText == null) EnsureCanvas();
            SubmitAuthorizedFrames();
        }

        void LateUpdate()
        {
            // Router and its sole Driver consume authorized input in Update.
            // Sample the actual Elena endpoints only after that route has run.
            double timestampS = Time.realtimeSinceStartupAsDouble;
            RefreshTargetLabels(Time.frameCount, timestampS);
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

        void EnsureHost()
        {
            if (Host != null) return;
            Host = GetComponent<VirtualHandHost>();
            if (Host == null)
                Host = GetComponentInChildren<VirtualHandHost>(true);
        }

        void RemoveLegacyBridgeProvider()
        {
            if (Router == null || Router.providers == null) return;
            var kept = new List<IHandPoseProvider>(Router.providers.Length);
            bool removed = false;
            foreach (var provider in Router.providers)
            {
                if (provider != null && string.Equals(provider.ProviderName,
                        "FingertipTargetLab", System.StringComparison.Ordinal))
                {
                    removed = true;
                    continue;
                }
                kept.Add(provider);
            }
            if (removed)
                Router.providers = kept.ToArray();
        }

        void EnsureLabs()
        {
            if (Bridge == null || Bridge.Left != null || Bridge.Right != null)
                return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextLabBindAttemptS) return;
            _nextLabBindAttemptS = now + 1d;
            try
            {
                // Labs/providers are non-serialized and rebuilt after a
                // scene reopen. A missing asset must not emit a bad frame.
                Bridge.RebuildLabs();
                _labBindError = string.Empty;
            }
            catch (System.Exception exception)
            {
                _labBindError = exception.Message;
            }
        }

        void SubmitAuthorizedFrames()
        {
            if (Bridge == null || Router == null || Host == null)
            {
                _routeStatus = "WAITING_FOR_EXISTING_HOST_ROUTER_BRIDGE";
                return;
            }
            if (!Host.isActiveAndEnabled || !Router.isActiveAndEnabled ||
                Host.inputRouter != Router)
            {
                ReleaseGrant();
                _routeStatus = "HOST_ROUTER_UNAVAILABLE_OR_MISMATCHED";
                return;
            }
            if (!string.IsNullOrEmpty(_labBindError) ||
                Bridge.Left == null || Bridge.Right == null)
            {
                _routeStatus = "IK_LABS_UNAVAILABLE: " + _labBindError;
                return;
            }

            // Optical tracking owns the Host while attached. The manual IK
            // lab relinquishes both sides instead of competing for a route.
            if (Host.AttachedTrackedSource != null)
            {
                ReleaseGrant();
                _routeStatus = "WAITING_FOR_TRACKED_SOURCE_RELEASE";
                return;
            }

            bool hasTargets = Bridge.Left.LastResult != null ||
                              Bridge.Right.LastResult != null;
            if (!hasTargets)
            {
                ReleaseGrant();
                _routeStatus = "NO_ACTIVE_TARGETS";
                return;
            }

            if (_grant == null)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now < _nextAuthorizationAttemptS)
                    return;
                _nextAuthorizationAttemptS = now + 1d;
                if (!Host.TryAuthorizeSoftwareInput(
                        AuthorizedHandInputSource.Manual, AuthorizedSourceId,
                        out var grant, out var decision))
                {
                    _routeStatus = "HOST_AUTHORIZATION_REFUSED: " +
                        decision.Refusal + " " + decision.Detail;
                    return;
                }
                _grant = grant;
                ResetSideState();
                _routeStatus = "HOST_AUTHORIZED_MANUAL_SOURCE";
            }

            SubmitSide(0, SeatedHandSide.Left, Bridge.Left);
            SubmitSide(1, SeatedHandSide.Right, Bridge.Right);
        }

        void SubmitSide(int sideIndex, SeatedHandSide side,
            FingertipTargetLab lab)
        {
            FingertipIkResult result = lab != null ? lab.LastResult : null;
            if (result == null)
            {
                if (_sideSubmitted[sideIndex])
                {
                    Host.EndAuthorizedInput(_grant, side);
                    _sideSubmitted[sideIndex] = false;
                    _sideEpochs[sideIndex] = 0;
                    _sideRevisions[sideIndex] = 0;
                    _lastTimestamps[sideIndex] = -1d;
                }
                return;
            }

            if (!_sideSubmitted[sideIndex])
            {
                _sideEpochs[sideIndex] = Interlocked.Increment(ref s_epochSequence);
                _sideRevisions[sideIndex] = 0;
                _lastTimestamps[sideIndex] = -1d;
            }

            long revision = ++_sideRevisions[sideIndex];
            double timestamp = Time.realtimeSinceStartupAsDouble;
            if (timestamp <= _lastTimestamps[sideIndex])
                timestamp = _lastTimestamps[sideIndex] + 0.000001d;

            // The router clones accepted controls synchronously; bypass the
            // result's defensive public getter to avoid an intermediate copy.
            var frame = new AuthorizedHandInputFrame(
                side, AuthorizedHandInputSource.Manual, AuthorizedSourceId,
                _sideEpochs[sideIndex], revision, timestamp, result._controls);
            if (!Host.TrySubmitAuthorizedInput(_grant, in frame, out var decision) ||
                !decision.Accepted)
            {
                _routeStatus = "HOST_FRAME_REFUSED_" + side + ": " +
                    decision.Refusal + " " + decision.Detail;
                if (decision.Refusal == AuthorizedHandInputRefusal.GrantRevoked ||
                    decision.Refusal == AuthorizedHandInputRefusal.Unauthorized)
                    ReleaseGrant();
                return;
            }

            _lastTimestamps[sideIndex] = timestamp;
            _sideSubmitted[sideIndex] = true;
            _routeStatus = "HOST_FRAME_ACCEPTED_" + side;
        }

        void ReleaseGrant()
        {
            if (Host != null && _grant != null)
            {
                if (_sideSubmitted[0])
                    Host.EndAuthorizedInput(_grant, SeatedHandSide.Left);
                if (_sideSubmitted[1])
                    Host.EndAuthorizedInput(_grant, SeatedHandSide.Right);
                Host.RevokeAuthorizedInput(_grant);
            }
            _grant = null;
            ResetSideState();
        }

        void ResetSideState()
        {
            for (int i = 0; i < _sideSubmitted.Length; i++)
            {
                _sideSubmitted[i] = false;
                _sideEpochs[i] = 0;
                _sideRevisions[i] = 0;
                _lastTimestamps[i] = -1d;
            }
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
            sb.Append("Host route: ").Append(_routeStatus).Append('\n');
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
        readonly HashSet<string> _seenLabels = new HashSet<string>();
        readonly List<string> _deadLabels = new List<string>();
        readonly Transform[,] _actualTips = new Transform[2, 5];
        readonly Transform[] _actualTipRoots = new Transform[2];

        void RefreshTargetLabels(int sampleFrame, double timestampS)
        {
            if (Bridge == null) return;
            _seenLabels.Clear();
            AppendLabels("L", Bridge.Left, sampleFrame, timestampS);
            AppendLabels("R", Bridge.Right, sampleFrame, timestampS);
            // retire labels for targets that no longer exist
            _deadLabels.Clear();
            foreach (var kv in _labels)
                if (!_seenLabels.Contains(kv.Key)) _deadLabels.Add(kv.Key);
            foreach (var key in _deadLabels)
            {
                if (_labels[key] != null)
                    Destroy(_labels[key].gameObject);
                _labels.Remove(key);
            }
        }

        void AppendLabels(string side, FingertipTargetLab lab,
            int sampleFrame, double timestampS)
        {
            if (lab == null) return;
            AuthorizedHandInputSnapshot inputSnapshot = default;
            AuthorizedHandInputSnapshot? authorizedInput = null;
            if (Host != null && Host.TryGetAuthorizedInputSnapshot(
                    side == "L" ? SeatedHandSide.Left : SeatedHandSide.Right,
                    out inputSnapshot))
                authorizedInput = inputSnapshot;

            foreach (var status in lab.LastStatuses)
            {
                string id = side + "_" + DigitName(status.Digit);
                _seenLabels.Add(id);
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
                Transform actualTip = FindActualTipTransform(side, status.Digit);
                lab.CaptureActualReadback(status.Digit, actualTip, sampleFrame,
                    timestampS, authorizedInput);
                string actualPosition = status.ActualAvailable
                    ? status.ActualPositionWorldM.ToString("F3") + "m" : "UNAVAILABLE";
                string actualResidual = status.ActualAvailable
                    ? status.ActualResidualM.ToString("F4") + "m" : "UNAVAILABLE";
                mesh.text = id
                    + "\nT_W(m)=" + status.TargetPositionWorldM.ToString("F3")
                    + "\nP_W(m)=" + status.PredictedPositionWorldM.ToString("F3")
                    + " predErr=" + status.PredictedResidualM.ToString("F4") + "m"
                    + (status.Reached ? " SOLVER_REACHED" : "")
                    + (string.IsNullOrEmpty(status.Refusal)
                        ? "" : " [" + status.Refusal + "]")
                    + "\nA_W(m)=" + actualPosition + " actualErr=" + actualResidual
                    + (status.ActualAvailable
                        ? " frame=" + status.ActualFrame
                            + " t=" + status.ActualTimestampS.ToString("F3") + "s"
                            + " src=" + status.ActualSource
                        : " frame=UNAVAILABLE src=UNAVAILABLE")
                    + (status.InputRouted
                        ? "\nroute=" + status.InputSource + "/" + status.InputSourceId
                            + " epoch=" + status.InputEpoch
                            + " rev=" + status.InputRevision
                            + " routed=" + status.RoutedEpoch + "/" + status.RoutedRevision
                        : "\nroute=UNAVAILABLE");
                mesh.color = status.ActualReached ? Color.green
                    : status.Reached ? Color.yellow : Color.white;
                // face the (main) camera; batchmode captures use one
                var cam = Camera.main;
                if (cam != null)
                {
                    mesh.transform.LookAt(cam.transform);
                    mesh.transform.Rotate(0f, 180f, 0f); // TextMesh faces -Z
                }
            }
        }

        Transform FindActualTipTransform(string side, int digit)
        {
            if (Bridge == null) return null;
            if (digit < 0 || digit >= ActualTipSegments.Length) return null;
            int sideIndex = side == "L" ? 0 : 1;
            string rootName = side == "L"
                ? Bridge.LeftHandRootName : Bridge.RightHandRootName;
            Transform handRoot = Bridge.transform.name == rootName
                ? Bridge.transform : Bridge.transform.Find(rootName);
            if (handRoot == null) return null;
            if (_actualTipRoots[sideIndex] != handRoot)
            {
                _actualTipRoots[sideIndex] = handRoot;
                for (int i = 0; i < ActualTipSegments.Length; i++)
                    _actualTips[sideIndex, i] = null;

                Transform[] transforms = handRoot.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < transforms.Length; i++)
                {
                    Transform candidate = transforms[i];
                    if (candidate == null) continue;
                    for (int tip = 0; tip < ActualTipSegments.Length; tip++)
                        if (_actualTips[sideIndex, tip] == null &&
                            ElenaNativeRigProfile.MatchesBone(candidate.name,
                                ActualTipSegments[tip]))
                            _actualTips[sideIndex, tip] = candidate;
                }
            }
            return _actualTips[sideIndex, digit];
        }

        static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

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
                    .Append(": solver=").Append(status.Reached ? "reached" : "unreached")
                    .Append(" predictedResidual=").Append(status.PredictedResidualM.ToString("F4")).Append("m");
                if (!string.IsNullOrEmpty(status.Refusal))
                    sb.Append(" refusal=").Append(status.Refusal);
                if (status.ActualAvailable)
                {
                    sb.Append(" actualPosition_W(m)=").Append(status.ActualPositionWorldM.ToString("F3"))
                        .Append(" actualResidual=").Append(status.ActualResidualM.ToString("F4"))
                        .Append("m actual=").Append(status.ActualReached ? "reached" : "unreached")
                        .Append(" sample=f").Append(status.ActualFrame)
                        .Append('@').Append(status.ActualTimestampS.ToString("F3")).Append('s')
                        .Append(" source=").Append(status.ActualSource);
                    if (status.InputRouted)
                        sb.Append(" route=").Append(status.InputSource).Append('/')
                            .Append(status.InputSourceId).Append(" epoch=")
                            .Append(status.InputEpoch).Append(" rev=")
                            .Append(status.InputRevision);
                }
                else
                {
                    sb.Append(" actual=unavailable");
                }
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
