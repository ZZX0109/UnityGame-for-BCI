// GLM-H15-103: the operable low-dimensional synergy lab. A saved scene
// where a person (or test) changes a SMALL intent vector and watches the
// actual twenty-channel hand result. The lab owns NO new arbitration:
//   - the frozen, versioned basis is loaded explicitly (never trained);
//   - user intent, an independent assistance command and the authority
//     in [0,1] are submitted through the EXISTING authorized route
//     (VirtualHandHost.TrySubmitIntent -> HandSynergyInputProvider);
//   - the display separates user_only, assistance_command, final_output
//     and the no-assistance counterfactual, plus source and authority;
//   - invalid input (nonfinite, wrong rank, stale sequence, missing
//     basis) is REJECTED without touching any previous state.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Control.Synergy;

namespace Neuralife.VirtualHand.Experiments.Synergy
{
    public sealed class HandSynergyLabController : MonoBehaviour
    {
        [Tooltip("The scene's own host (sole route to the rig driver).")]
        public VirtualHandHost host;
        [Tooltip("The frozen, versioned basis asset (never trained here).")]
        public TextAsset frozenBasis;

        // ---- the saved lab scene identity (runtime-visible so PlayMode
        // tests can load and self-heal without an editor dependency) ----
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandSynergyLab.unity";
        public const string RootName = "HandSynergyLabRoot";
        public const string IntentDisplayName = "IntentDisplay";

        /// <summary>
        /// r2: the saved scene may predate the yaw-180 display pose —
        /// heal it idempotently (the TextMesh readable face is local -Z,
        /// the capture camera sits at +Z).
        /// </summary>
        public static void EnsureDisplayFacing(Transform display)
        {
            if (display != null)
                display.rotation = Quaternion.Euler(0f, 180f, 0f);
        }

        /// <summary>
        /// Idempotent build-settings registration for the lab scene (a
        /// typed operation; the editor menu path calls the same logic).
        /// </summary>
        public static void EnsureInSceneBuildSettings()
        {
#if UNITY_EDITOR
            var enabled = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!enabled.Exists(s => s.path == LabScenePath))
            {
                enabled.Add(new UnityEditor.EditorBuildSettingsScene(
                    LabScenePath, true));
                UnityEditor.EditorBuildSettings.scenes = enabled.ToArray();
            }
#endif
        }

        // ---- the three operable controls --------------------------------
        [Range(0f, 1f)] public float userIntentAxis = 0.5f;
        [Range(0f, 1f)] public float assistanceAxis = 0f;
        [Range(0f, 1f)] public float authority = 1f;

        long _sequence;
        public long Sequence => _sequence;
        HandSynergyDecodeResult _last;
        string _lastRefusal = "none";

        // r2 (review hour08): a FULL session history — every accepted
        // submission on BOTH sides is kept (the r1 trace only showed the
        // last row) and exported machine-readably.
        sealed class HistoryRow
        {
            public long Seq;
            public string Side;
            public float UserAxis, AssistAxis, Authority;
            public float UserOnly0, Assistance0, Final0;
        }
        readonly List<HistoryRow> _history = new List<HistoryRow>();

        /// <summary>The router's decoded lanes after the latest accepted
        /// submission (read through the provider's own decode result).</summary>
        public HandSynergyDecodeResult Last => _last;

        public string LastRefusal => _lastRefusal;

        /// <summary>Loads the frozen basis onto the host's intent route
        /// (idempotent; call once after scene load). Returns false when
        /// the asset or the host is missing.</summary>
        public bool LoadFrozenBasis()
        {
            if (host == null || frozenBasis == null) return false;
            // r2: keep a LOCAL decoder over the same frozen basis for the
            // side-effect-free counterfactual read
            _decoder = new HandSynergyDecoder(
                HandSynergyBasis.Load(frozenBasis));
            // the saved scene may carry a not-yet-Awaked host: bind the
            // router the same way the host's own Awake would, so the
            // authorized intent route exists before the first submission
            if (host.inputRouter == null)
            {
                var router = host.GetComponent<HandInputRouter>();
                if (router == null)
                    router = host.gameObject.AddComponent<HandInputRouter>();
                host.inputRouter = router;
            }
            host.ConfigureIntent(frozenBasis);
            _sequence = 0;
            _last = null;
            _lastRefusal = "none";
            _basisLoaded = true;
            return true;
        }

        /// <summary>
        /// Submits ONE lab intent through the authorized path. The latent
        /// intent is the single axis mapped onto the basis's first latent;
        /// assistance and authority pass through unchanged. Returns false
        /// (with LastRefusal set) on any invalid input — the previous
        /// accepted pose stays untouched.
        /// </summary>
        public bool SetUserIntent(float axis01)
        {
            if (float.IsNaN(axis01) || float.IsInfinity(axis01) ||
                axis01 < 0f || axis01 > 1f)
            {
                _lastRefusal = "nonfinite-or-out-of-range-axis";
                return false;
            }
            userIntentAxis = axis01;
            return Submit();
        }

        /// <summary>Sets the independent assistance command axis.</summary>
        public bool SetAssistanceIntent(float axis01)
        {
            if (float.IsNaN(axis01) || float.IsInfinity(axis01) ||
                axis01 < 0f || axis01 > 1f)
            {
                _lastRefusal = "nonfinite-or-out-of-range-assistance";
                return false;
            }
            assistanceAxis = axis01;
            return Submit();
        }

        /// <summary>Sets the assistance authority in [0,1].</summary>
        public bool SetAuthority(float value01)
        {
            if (float.IsNaN(value01) || float.IsInfinity(value01) ||
                value01 < 0f || value01 > 1f)
            {
                _lastRefusal = "nonfinite-or-out-of-range-authority";
                return false;
            }
            authority = value01;
            return Submit();
        }

        bool _basisLoaded;

        /// <summary>Whether the frozen basis is configured on the route.</summary>
        public bool Loaded => _basisLoaded;

        bool Submit()
        {
            if (host == null || frozenBasis == null)
            {
                _lastRefusal = "basis-or-host-missing";
                return false;
            }
            if (!_basisLoaded) LoadFrozenBasis();
            // ONE latent of the frozen basis drives the lab surface (the
            // decoder zero-pads/truncates to the basis rank internally)
            var user = new float[] { userIntentAxis };
            var assist = new float[] { assistanceAxis };
            _sequence++;
            var side = _nextSide;
            if (host.TrySubmitIntent(side, _sequence,
                    user, assist, authority, out var result))
            {
                _last = result;
                _lastRefusal = "none";
                _history.Add(new HistoryRow
                {
                    Seq = _sequence,
                    Side = side.ToString(),
                    UserAxis = userIntentAxis,
                    AssistAxis = assistanceAxis,
                    Authority = authority,
                    UserOnly0 = SafeAt0(result.UserOnly),
                    Assistance0 = SafeAt0(result.AssistanceCommand),
                    Final0 = SafeAt0(result.FinalOutput),
                });
                return true;
            }
            _sequence--;
            _lastRefusal = "provider-refused-sequence-" + _sequence;
            return false;
        }

        SeatedHandSide _nextSide = SeatedHandSide.Right;

        /// <summary>r2: which hand the NEXT submission drives (bilateral
        /// lab — the review rejected right-hand-only operation).</summary>
        public void SetNextSide(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left || side == SeatedHandSide.Right)
                _nextSide = side;
        }

        static float SafeAt0(float[] v) =>
            v != null && v.Length > 0 ? v[0] : 0f;

        /// <summary>
        /// r2 (review hour08): one READABLE status block showing the
        /// four-way contribution split (user_only, assistance_command,
        /// final_output, no-assistance counterfactual) plus source and
        /// current authority — the operator sees WHAT is driving the hand.
        /// </summary>
        public string ReadableStatus()
        {
            var cf = PeekNoAssistanceCounterfactual();
            string fmt = "user_only ch0:    {0:F3}\n" +
                         "assistance ch0:   {1:F3}\n" +
                         "final_output ch0: {2:F3}\n" +
                         "counterfactual:   {3:F3}\n" +
                         "authority: {4:F2}  seq: {5}  side: {6}";
            return string.Format(fmt,
                SafeAt0(_last != null ? _last.UserOnly : null),
                SafeAt0(_last != null ? _last.AssistanceCommand : null),
                SafeAt0(_last != null ? _last.FinalOutput : null),
                SafeAt0(cf != null ? cf.FinalOutput : null),
                authority, _sequence, _nextSide);
        }

        /// <summary>
        /// r7-style Reset: clears the lab's entitlement state (sequence
        /// restarts; the router's own pose ownership is revoked through
        /// the host's ClearIntent).
        /// </summary>
        public void Reset()
        {
            _sequence = 0;
            _last = null;
            _lastRefusal = "reset";
            _history.Clear();
            if (host != null)
            {
                host.ClearIntent(SeatedHandSide.Right);
                host.ClearIntent(SeatedHandSide.Left);
            }
            _basisLoaded = false;
        }

        /// <summary>
        /// r2 (review hour08): the no-assistance counterfactual is decoded
        /// DIRECTLY through the frozen basis's decoder — NO host submission,
        /// NO sequence bump, ZERO effect on the production route (the r1
        /// version really re-routed the live hand when read).
        /// </summary>
        public HandSynergyDecodeResult PeekNoAssistanceCounterfactual()
        {
            if (_decoder == null) return null;
            var user = new float[] { userIntentAxis };
            var assist = new float[] { assistanceAxis };
            return _decoder.Decode(user, assist, 0f);
        }

        HandSynergyDecoder _decoder;

        /// <summary>
        /// r2: the FULL session history in channel order (every accepted
        /// submission on BOTH sides; the current refusal rides the last
        /// row as a comment column). One line per submission.
        /// </summary>
        public List<string> ExportTrace()
        {
            var rows = new List<string>();
            rows.Add("seq,side,user_axis,assist_axis,authority," +
                     "user_only_0,assistance_0,final_0,refusal");
            foreach (var h in _history)
                rows.Add(string.Format(
                    "{0},{1},{2:F3},{3:F3},{4:F3},{5:F4},{6:F4},{7:F4},",
                    h.Seq, h.Side, h.UserAxis, h.AssistAxis, h.Authority,
                    h.UserOnly0, h.Assistance0, h.Final0));
            if (_lastRefusal != "none")
                rows.Add("# last refusal: " + _lastRefusal);
            return rows;
        }

        // ------------------------------------------------------------------
        // r3 (review hour09): RUNTIME user-operable input. The saved scene
        // previously only offered public setters called from tests — a
        // person in the scene could not change intent, assistance or
        // authority at all. OnGUI gives every runtime (Player, batchmode
        // capture) an operable surface: sliders for the three axes, a hand
        // toggle, and a reset button. No second Host: everything still
        // flows through host.TrySubmitIntent.
        // ------------------------------------------------------------------

        /// <summary>Last frame's GUI state, mirrored for tests so they can
        /// drive the RUNTIME input path instead of the public setters.</summary>
        public float GuiIntentAxis => _guiIntent;
        public float GuiAssistAxis => _guiAssist;
        public float GuiAuthority => _guiAuthority;
        public SeatedHandSide GuiSide => _guiSide;
        public int GuiSubmitCount => _guiSubmits;

        float _guiIntent = 0.5f;
        float _guiAssist = 0f;
        float _guiAuthority = 1f;
        SeatedHandSide _guiSide = SeatedHandSide.Right;
        int _guiSubmits;
        bool _guiResetRequested;

        /// <summary>
        /// Drives the lab from the CURRENT GUI values — the same call the
        /// sliders' change handlers make. Tests invoke this to prove the
        /// runtime input path (GUI state -> authorized submission) works.
        /// </summary>
        public bool ApplyRuntimeInput()
        {
            userIntentAxis = _guiIntent;
            assistanceAxis = _guiAssist;
            authority = _guiAuthority;
            SetNextSide(_guiSide);
            bool ok = Submit();
            if (ok) _guiSubmits++;
            return ok;
        }

        /// <summary>GUI clear request consumed by OnGUI (test-visible).</summary>
        public bool GuiResetRequested => _guiResetRequested;

        // ---- r4: the SAME handlers the OnGUI controls invoke, public so
        // tests drive the real runtime control path (the OnGUI body only
        // reads its widgets and forwards here) ---------------------------

        /// <summary>The intent slider's change handler.</summary>
        public bool OnGuiIntentChanged(float value01)
        {
            if (value01 < 0f || value01 > 1f) return false;
            _guiIntent = value01;
            return ApplyRuntimeInput();
        }

        /// <summary>The assistance slider's change handler.</summary>
        public bool OnGuiAssistChanged(float value01)
        {
            if (value01 < 0f || value01 > 1f) return false;
            _guiAssist = value01;
            return true;
        }

        /// <summary>The authority slider's change handler.</summary>
        public bool OnGuiAuthorityChanged(float value01)
        {
            if (value01 < 0f || value01 > 1f) return false;
            _guiAuthority = value01;
            return true;
        }

        /// <summary>The hand toggle's change handler.</summary>
        public bool OnGuiSideSelected(SeatedHandSide side)
        {
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right)
                return false;
            _guiSide = side;
            return true;
        }

        /// <summary>The apply button's click handler.</summary>
        public bool OnGuiApplyClicked() => ApplyRuntimeInput();

        /// <summary>The reset button's click handler.</summary>
        public void OnGuiResetClicked() => ResetRuntimeInput();

        /// <summary>Test seam for the GUI intent slider: identical to the
        /// OnGUI change handler (writes the SAME _gui state field).</summary>
        public void SetGuiIntentForTest(float axis01)
        {
            if (axis01 >= 0f && axis01 <= 1f) _guiIntent = axis01;
        }

        /// <summary>Test seam for the GUI hand toggle (same field OnGUI
        /// writes).</summary>
        public void SetGuiSideForTest(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left || side == SeatedHandSide.Right)
                _guiSide = side;
        }

        /// <summary>Test seam for the GUI assistance slider.</summary>
        public void SetGuiAssistForTest(float axis01)
        {
            if (axis01 >= 0f && axis01 <= 1f) _guiAssist = axis01;
        }

        /// <summary>Test seam for the GUI authority slider.</summary>
        public void SetGuiAuthorityForTest(float value01)
        {
            if (value01 >= 0f && value01 <= 1f) _guiAuthority = value01;
        }

        /// <summary>Resets the GUI knobs to the session defaults.</summary>
        public void ResetRuntimeInput()
        {
            _guiIntent = 0.5f;
            _guiAssist = 0f;
            _guiAuthority = 1f;
            _guiSide = SeatedHandSide.Right;
            _guiSubmits = 0;
            _guiResetRequested = true;
            Reset();
        }

        Rect _guiRect = new Rect(8f, 8f, 260f, 190f);

        /// <summary>r4 (review hour10/11): the GUI panel is a REAL on-screen
        /// region. Exposed so tests can prove the operable surface
        /// is inside the camera frame.</summary>
        public Rect GuiPanelRect => _guiRect;

        // ------------------------------------------------------------------
        // r9 (review hour11): the operable panel is a WORLD-SPACE CANVAS.
        // r3..r8 carried it as IMGUI (OnGUI), but IMGUI renders only during
        // a real presentation pass — a batchmode capture can never include
        // it (the r8 PNG's empty green box, and r9d's "You can only call
        // GUI functions from inside OnGUI" proved it to the limit). A
        // world-space Canvas is SCENE GEOMETRY: the capture camera renders
        // its widgets in every environment, and a person clicks the very
        // same sliders in the editor Game View. The widgets call the SAME
        // OnGui* handlers as before, so the tested control path is
        // unchanged.
        // ------------------------------------------------------------------

        /// <summary>The world-space panel canvas (built once at Awake).</summary>
        public Canvas PanelCanvas => _panelCanvas;
        Canvas _panelCanvas;

        const float PanelX = 0.72f, PanelY = 0.62f;

        /// <summary>
        /// Builds the operable world-space panel: three sliders (intent,
        /// assistance, authority), left/right toggles, apply/reset buttons
        /// and a live status label — all wired to the SAME OnGui* handlers
        /// the tests drive. The interactive widgets carry real uGUI
        /// Graphics (Image boxes), so they render through any camera and
        /// are draggable/clickable in the editor Game View. Idempotent.
        /// </summary>
        public void EnsurePanelCanvas()
        {
            if (_panelCanvas != null) return;
            var rootGo = new GameObject("SynergyPanelCanvas");
            rootGo.transform.SetParent(transform, false);
            _panelCanvas = rootGo.AddComponent<Canvas>();
            _panelCanvas.renderMode = RenderMode.WorldSpace;
            rootGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();
            var rt = rootGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(0.52f, 0.50f);
            // top-left of the lab root, facing the capture camera (+Z);
            // the TextMesh display face is yawed 180 (readable at -Z), so
            // the panel mirrors that orientation
            rootGo.transform.position =
                transform.TransformPoint(PanelX, PanelY, 0f);
            rootGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            // an EventSystem makes the panel genuinely operable in the
            // editor Game View (drag a slider, click apply)
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                var es = new GameObject("SynergyPanelEventSystem");
                es.transform.SetParent(transform, false);
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems
                    .StandaloneInputModule>();
            }

            // panel backdrop — the visible operable-surface region
            PanelBox(rt, "panelBackdrop",
                new Vector2(0.52f, 0.50f),
                new Color(0.10f, 0.11f, 0.16f, 0.95f), Vector2.zero);

            // r11 (review hour13): READABLE typography at capture
            // resolution - every slider row carries its OWN caption line
            // above the track (no caption/track overlap), sizes doubled
            BuildLabel(rt, "statusHeader", "Hand Synergy Lab (operable)",
                0.014f, 0.022f, 0.085f);
            BuildLabelledSlider(rt, "intentSlider", "user intent axis",
                0.105f, 0.5f, v => OnGuiIntentChanged(v));
            BuildLabelledSlider(rt, "assistSlider", "assistance axis",
                0.195f, 0f, v => OnGuiAssistChanged(v));
            BuildLabelledSlider(rt, "authoritySlider", "authority",
                0.285f, 1f, v => OnGuiAuthorityChanged(v));
            // r10 (review 20261207-hour12): the two side toggles form a
            // single MUTUAL-EXCLUSIVE ToggleGroup — ticking one unticks
            // the other, and unticking the current side does NOT change
            // the side (a side stays selected while a session runs)
            _sideGroup = rootGo.AddComponent<UnityEngine.UI.ToggleGroup>();
            BuildToggle(rt, "leftToggle", "left hand", 0.335f,
                isOn => { if (isOn) OnGuiSideSelected(SeatedHandSide.Left); });
            BuildToggle(rt, "rightToggle", "right hand", 0.335f,
                isOn => { if (isOn) OnGuiSideSelected(SeatedHandSide.Right); });
            BuildButton(rt, "applyButton", "apply", 0.395f,
                () => OnGuiApplyClicked());
            BuildButton(rt, "resetButton", "reset", 0.395f,
                OnGuiResetClicked);
            _statusLabel = BuildLabel(rt, "statusLabel", "last submit: —",
                0.014f, 0.445f, 0.070f);
            // r10: the GUI side state starts on the default side, so the
            // matching toggle is checked (the group stays consistent)
            SyncTogglesToGuiSide();
        }

        UnityEngine.UI.ToggleGroup _sideGroup;

        /// <summary>r10: the two side toggles, for tests to click them
        /// through the REAL uGUI event path (SetIsOn with the group's
        /// mutual exclusion) instead of calling handlers directly.</summary>
        public UnityEngine.UI.Toggle LeftToggle { get; private set; }
        public UnityEngine.UI.Toggle RightToggle { get; private set; }

        /// <summary>r10: reflects the GUI side onto the toggle pair
        /// (checked/unchecked) without re-firing the handlers.</summary>
        public void SyncTogglesToGuiSide()
        {
            if (LeftToggle == null || RightToggle == null) return;
            LeftToggle.SetIsOnWithoutNotify(_guiSide == SeatedHandSide.Left);
            RightToggle.SetIsOnWithoutNotify(_guiSide == SeatedHandSide.Right);
        }

        TextMesh _statusLabel;

        /// <summary>r9: mirrors the last submit state onto the panel's
        /// status TextMesh every frame.</summary>
        void RefreshPanelStatus()
        {
            if (_statusLabel == null) return;
            _statusLabel.text = _lastRefusal == "none"
                ? "last submit: accepted"
                : "last submit: " + _lastRefusal;
        }

        /// <summary>One solid uGUI box (the panel backdrop, track or
        /// handle) — an Image with no sprite renders a plain rectangle
        /// through the Canvas in every environment.</summary>
        static RectTransform PanelBox(RectTransform parent, string name,
            Vector2 size, Color color, Vector2 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = size;
            rt.localPosition = new Vector3(localPos.x, localPos.y, 0f);
            var img = go.AddComponent<UnityEngine.UI.Image>();
            img.color = color;
            return rt;
        }

        static TextMesh BuildLabel(
            RectTransform parent, string name, string text,
            float x, float y, float size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(x, -y, -0.001f);
            var mesh = go.AddComponent<TextMesh>();
            mesh.text = text;
            mesh.fontSize = 40;
            mesh.characterSize = size * 0.08f;
            mesh.anchor = TextAnchor.UpperLeft;
            mesh.color = Color.white;
            Font font = Resources.GetBuiltinResource<Font>(
                "LegacyRuntime.ttf");
            mesh.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            return mesh;
        }

        /// <summary>r11: a slider row with its OWN caption line above the
        /// track — captions and tracks never overlap.</summary>
        static void BuildLabelledSlider(RectTransform parent, string name,
            string caption, float y, float value,
            UnityEngine.Events.UnityAction<float> onChange)
        {
            BuildLabel(parent, name + "Caption", caption,
                0.030f, y - 0.048f, 0.062f);
            BuildSlider(parent, name, y, value, onChange);
        }

        static void BuildSlider(RectTransform parent, string name,
            float y, float value, UnityEngine.Events.UnityAction<float> onChange)
        {
            // track row: backdrop box + handle only (the r9h capture showed
            // a full-width fill visually spilling past the backdrop; the
            // handle position alone reads the value cleanly)
            var row = PanelBox(parent, name,
                new Vector2(0.396f, 0.024f),
                new Color(0.25f, 0.27f, 0.33f), new Vector2(0f, -y));
            var slider = row.gameObject.AddComponent<UnityEngine.UI.Slider>();
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = value;
            slider.interactable = true;

            var handle = PanelBox(row, "handle",
                new Vector2(0.02f, 0.034f), Color.white,
                new Vector2(0.396f * (0.5f - value), 0f));
            slider.handleRect = handle;
            slider.targetGraphic = handle.gameObject
                .GetComponent<UnityEngine.UI.Image>();
            slider.onValueChanged.AddListener(onChange);
        }

        void BuildToggle(RectTransform parent, string name,
            string label, float y, UnityEngine.Events.UnityAction<bool> onChange)
        {
            // the checkbox box (uGUI Image) + a TextMesh caption; the pair
            // sits symmetric around the canvas center (yaw-180 mirrors
            // local X, but a symmetric pair is mirror-stable)
            float x = name == "leftToggle" ? -0.09f : 0.09f;
            var box = PanelBox(parent, name,
                new Vector2(0.022f, 0.022f), new Color(0.85f, 0.9f, 1f),
                new Vector2(x, -y));
            var toggle = box.gameObject.AddComponent<UnityEngine.UI.Toggle>();
            toggle.interactable = true;
            toggle.targetGraphic =
                box.gameObject.GetComponent<UnityEngine.UI.Image>();
            toggle.onValueChanged.AddListener(onChange);
            // r10: both side toggles join the SAME ToggleGroup — ticking
            // one unticks the other (mutual exclusion, review hour12)
            toggle.group = _sideGroup;
            if (name == "leftToggle") LeftToggle = toggle;
            else RightToggle = toggle;
            BuildLabel(parent, name + "Caption", label,
                x + 0.035f, y - 0.020f, 0.062f);
        }

        static void BuildButton(RectTransform parent, string name,
            string label, float y, UnityEngine.Events.UnityAction onClick)
        {
            float x = name == "applyButton" ? -0.115f : 0.115f;
            var box = PanelBox(parent, name,
                new Vector2(0.19f, 0.052f), new Color(0.3f, 0.32f, 0.4f),
                new Vector2(x, -y));
            var button = box.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.interactable = true;
            button.targetGraphic =
                box.gameObject.GetComponent<UnityEngine.UI.Image>();
            button.onClick.AddListener(onClick);
            var caption = BuildLabel(box, name + "Caption", label,
                0f, 0f, 0.055f);
            caption.anchor = TextAnchor.MiddleCenter;
            caption.transform.localPosition = new Vector3(
                -0.050f, 0.018f, -0.001f);
        }

        /// <summary>The scene's own display TextMesh (auto-found once).</summary>
        TextMesh _display;

        /// <summary>
        /// r3 (review hour09): the saved scene REFRESHES ITS OWN display
        /// every frame from the full readable state — no test has to push
        /// text into the TextMesh, a person watching the scene sees their
        /// GUI input land immediately.
        /// </summary>
        void Update()
        {
            RefreshPanelStatus();
            if (_display == null)
            {
                var found = GameObject.Find(RootName);
                if (found == null) return;
                var t = found.transform.Find(IntentDisplayName);
                if (t == null) return;
                _display = t.GetComponent<TextMesh>();
                if (_display == null) return;
                // r3: a committed r2 scene keeps the on-the-hand display
                // pose — heal it (the builder does the same for rebuilt
                // scenes; this covers the loaded saved scene as-is).
                // r9: the display rides HIGH (y 0.58) so its 20-row block
                // never covers the LEFT rig or the L/R tag below it.
                if (t.localPosition.x > -0.05f || t.localPosition.y < 0.75f)
                    t.localPosition = new Vector3(-0.12f, 0.85f, 0f);
            }
            var rows = ReadableDisplay();
            _display.text = string.Join("\n", rows.ToArray());
        }

        /// <summary>r9: the panel is the world-space Canvas (built at
        /// Awake); the widgets forward through the SAME OnGui* handlers
        /// the tests drive — the IMGUI body this once drew is gone.</summary>
        void Awake() => EnsurePanelCanvas();

        /// <summary>
        /// r3 (review hour09): the FULL readable display — all 20 rig
        /// channels x the four-way contribution split, each row labelled
        /// with its channel name, plus the session header. Rendered by the
        /// scene's TextMesh through <see cref="ReadableDisplay"/>; nothing
        /// overlaps the hand (the display lives in its own screen space
        /// above the rig, the capture camera frames it separately).
        /// </summary>
        static readonly string[] ChannelNames =
        {
            "thumb_curl", "thumb_spread", "index_curl", "index_spread",
            "middle_curl", "middle_spread", "ring_curl", "ring_spread",
            "little_curl", "little_spread", "thumb_abd", "index_abd",
            "middle_abd", "ring_abd", "little_abd", "wrist_flex",
            "wrist_dev", "palm_arch", "cup", "opposition",
        };

        public List<string> ReadableDisplay()
        {
            var cf = PeekNoAssistanceCounterfactual();
            float[] userOnly = _last != null ? _last.UserOnly : null;
            float[] assistance = _last != null
                ? _last.AssistanceCommand : null;
            float[] final = _last != null ? _last.FinalOutput : null;
            float[] counterfactual = cf != null ? cf.FinalOutput : null;
            var rows = new List<string>(24);
            rows.Add("synergy lab  seq " + _sequence + "  side " +
                     _nextSide + "  authority " + authority.ToString("F2"));
            rows.Add("ch | user_only assistance final  counterfactual");
            for (int i = 0; i < 20; i++)
            {
                rows.Add(string.Format("{0,-13} {1:F3} {2:F3} {3:F3} {4:F3}",
                    ChannelNames[i],
                    At(userOnly, i),
                    At(assistance, i),
                    At(final, i),
                    At(counterfactual, i)));
            }
            if (_lastRefusal != "none")
                rows.Add("last refusal: " + _lastRefusal);
            return rows;
        }

        static float At(float[] v, int i) =>
            v != null && i < v.Length ? v[i] : 0f;

    }
}
