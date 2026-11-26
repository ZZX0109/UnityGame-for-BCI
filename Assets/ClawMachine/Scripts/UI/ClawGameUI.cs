using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace ClawMachine
{
    /// <summary>Scene-owned responsive Canvas. No IMGUI or default/system font dependency.</summary>
    public sealed class ClawGameUI : MonoBehaviour
    {
        [SerializeField] private ClawGameManager game;
        [SerializeField] private Font uiFont;
        [SerializeField] private Shader bitmapShader;
        [SerializeField] private Shader bitmapCompatibilityShader;
        private GameObject canvasObject, ownedEventSystem;
        private RectTransform safeRoot, content, pipFrame, panel, modalBackdrop, statusCard;
        private Canvas canvas;
        private TMP_FontAsset font;
        private Material fontMaterial;
        private RawImage pipImage;
        private Sprite roundedSprite;
        private Texture2D roundedTexture;
        private TextMeshProUGUI statusLabel;
        private TextMeshProUGUI pipLabel;
        private RectTransform toolMarker, targetMarker, massMarker;
        private ScrollRect panelScroll;
        private readonly Dictionary<string, RectTransform> panelNodes = new Dictionary<string, RectTransform>();
        private readonly Dictionary<string, int> poolUses = new Dictionary<string, int>();
        private readonly Dictionary<string, float> scrollPositions = new Dictionary<string, float>();
        private struct FocusRecord { public GameObject Control; public string ActionKey; }
        private readonly Dictionary<string, FocusRecord> focusPositions = new Dictionary<string, FocusRecord>();
        private readonly Dictionary<GameObject, string> controlActions = new Dictionary<GameObject, string>();
        private Button vrPrimary;
        private bool poolingPanel;
        private string panelFamily;
        private readonly List<TextScaleRecord> textSizes = new List<TextScaleRecord>();
        private PanelStamp panelKey;
        private bool panelInvalid = true;
        private struct PanelStamp : IEquatable<PanelStamp>
        {
            public int Mode, Challenge, State, Remaining, Failure, Prize, Distance, Flags;
            public bool Equals(PanelStamp other) => Mode == other.Mode && Challenge == other.Challenge && State == other.State && Remaining == other.Remaining &&
                Failure == other.Failure && Prize == other.Prize && Distance == other.Distance && Flags == other.Flags;
        }
        private Rect previousSafeArea;
        private Vector2 previousScreen;
        private float previousTextScale = -1;
        private bool started;
        private static readonly Color Ink = new Color(0.25f, 0.16f, 0.10f);
        private static readonly Color Muted = new Color(0.43f, 0.31f, 0.23f);
        private static readonly Color Paper = new Color(1f, 0.975f, 0.94f, 0.97f);
        private static readonly Color Accent = new Color(0.72f, 0.27f, 0.045f);
        private static readonly Color SoftOrange = new Color(1f, 0.88f, 0.72f);
        private struct TextScaleRecord { public TMP_Text Text; public float Size; }
        public bool IsReady => canvas && font && fontMaterial;
        public Canvas OwnedCanvas => canvas;
        public TMP_FontAsset OwnedFont => font;
        public bool OwnsEventSystem => ownedEventSystem;
        public string BootstrapError { get; private set; } = "";
        public int PooledNodeCount => panelNodes.Count;
        public string FeedbackText => game && game.Task && !game.InMenu ? Hint(game.Task.Session) : "";
        public bool PositionMarkersVisible => toolMarker && toolMarker.gameObject.activeSelf;
        public bool MassMarkerVisible => massMarker && massMarker.gameObject.activeSelf;
        public bool CompactPlay => game && game.Task && !game.InMenu && !game.IsPaused && !game.SettingsOpen && !game.ResetConfirmation &&
            game.Task.Session.State != GraspState.Error && !game.ChallengeFinished;

        private void Start() { started = true; Build(); }
        private void OnEnable() { if (started) Build(); }
        private void OnDisable() { ReleaseRuntime(); }
        private void OnDestroy() { ReleaseRuntime(); }

        public void Build()
        {
            if (IsReady || !game || !game.Task) return;
            BootstrapError = "";
            if (!game.Cameras || !game.Cameras.IsConfigured || game.Challenges == null)
            { FailBootstrap("Claw UI camera or challenge references are incomplete."); return; }
            if (!uiFont) { FailBootstrap("Claw UI source font is not assigned."); return; }
            // The resources are original shared compatibility shaders, included in the
            // player before TMP creates a material internally. No Essential Resources import.
            if (!bitmapShader) bitmapShader = Resources.Load<Shader>("BCIShared/TMP/BCITMPBitmap");
            if (!bitmapCompatibilityShader) bitmapCompatibilityShader = Resources.Load<Shader>("BCIShared/TMP/BCITMPBitmapCompatibility");
            if (!bitmapShader || !bitmapCompatibilityShader || !bitmapShader.isSupported)
            { FailBootstrap("Shared TMP bitmap shaders are missing or unsupported."); return; }
            if (!TMP_Settings.instance) { FailBootstrap("PrepareForValidation must create the canonical TMP Settings resource before UI startup."); return; }
            font = TMP_FontAsset.CreateFontAsset(uiFont, 48, 4, GlyphRenderMode.RASTER_HINTED, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            if (!font || !font.material) { FailBootstrap("The licensed source font could not create a TMP bitmap atlas."); ReleaseRuntime(); return; }
            font.name = "Claw UI Sans - owned dynamic TMP bitmap";
            font.fallbackFontAssetTable = new List<TMP_FontAsset>();
            fontMaterial = font.material;
            fontMaterial.name = "Claw UI Sans - owned bitmap material";
            fontMaterial.shader = bitmapShader;
            fontMaterial.SetColor("_FaceColor", Color.white);
            // Prewarm ASCII without changing any global TMP default or another game's font.
            font.TryAddCharacters("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz /:-+.%()[]");
            canvasObject = new GameObject("Claw responsive Canvas", typeof(RectTransform));
            canvasObject.layer = 5;
            canvasObject.SetActive(false); // Assign every TMP font before its first OnEnable.
            canvasObject.transform.SetParent(transform, false);
            canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 20;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasObject.AddComponent<GraphicRaycaster>();
            safeRoot = CreateRect("Safe area", canvasObject.transform);
            Stretch(safeRoot);
            BuildRoundedSprite();
            BuildObserverOverlay();
            BuildSidePanel();
            if (!EventSystem.current)
            {
                ownedEventSystem = new GameObject("Claw owned EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                ownedEventSystem.transform.SetParent(transform, false);
            }
            if (game.Cameras) game.Cameras.Changed += RefreshPip;
            Neuralife.XR.PicoCanvas.Configure(canvas, new Vector2(1280, 720));
            UpdateSafeArea();
            RebuildPanel();
            RefreshPip();
            ApplyTextScale();
            canvasObject.SetActive(true);
            ApplyLayout();
            SetVRPage();
        }
        private void FailBootstrap(string error) { BootstrapError = error; Debug.LogError(error, this); }

        private void BuildObserverOverlay()
        {
            toolMarker = Marker("Claw floor projection", new Color(0.15f, 0.65f, 0.62f, 0.9f), 12);
            targetMarker = Marker("Target floor reference", new Color(0.9f, 0.65f, 0.20f, 0.85f), 8);
            massMarker = Marker("Read-only center of mass", new Color(1, 0.65f, 0.12f, 0.95f), 14);
            statusCard = CreateRect("Grab status", safeRoot);
            statusCard.anchorMin = statusCard.anchorMax = statusCard.pivot = new Vector2(0, 1);
            statusCard.anchoredPosition = new Vector2(16, -16);
            RoundedBackground(statusCard, Paper).raycastTarget = false;
            statusLabel = Text(statusCard, "", 19, Ink, 0);
            statusLabel.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(statusLabel.rectTransform, new Vector2(14, 8), new Vector2(-14, -8));
            pipFrame = CreateRect("Front and side PIP", safeRoot);
            pipFrame.anchorMin = new Vector2(0.025f, 0.15f); pipFrame.anchorMax = new Vector2(0.235f, 0.40f);
            pipFrame.offsetMin = pipFrame.offsetMax = Vector2.zero;
            var pipBorder = RoundedBackground(pipFrame, Paper); pipBorder.raycastTarget = false;
            var pictureArea = CreateRect("PIP image area", pipFrame); Stretch(pictureArea, new Vector2(8, 34), new Vector2(-8, -8));
            var picture = CreateRect("PIP picture", pictureArea); Stretch(picture);
            pipImage = picture.gameObject.AddComponent<RawImage>(); pipImage.raycastTarget = false;
            var aspect = picture.gameObject.AddComponent<AspectRatioFitter>(); aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent; aspect.aspectRatio = 4f / 3;
            pipLabel = Text(pipFrame, "", 14, Ink, 0);
            pipLabel.rectTransform.anchorMin = Vector2.zero; pipLabel.rectTransform.anchorMax = new Vector2(1, 0);
            pipLabel.rectTransform.pivot = new Vector2(0.5f, 0); pipLabel.rectTransform.sizeDelta = new Vector2(-16, 30); pipLabel.rectTransform.anchoredPosition = Vector2.zero;
        }
        private void BuildSidePanel()
        {
            modalBackdrop = CreateRect("Modal backdrop", safeRoot); Stretch(modalBackdrop);
            modalBackdrop.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.10f, 0.06f, 0.35f);
            panel = CreateRect("Ivory control panel", safeRoot);
            panel.anchorMin = new Vector2(0.745f, 0); panel.anchorMax = Vector2.one;
            panel.offsetMin = panel.offsetMax = Vector2.zero;
            RoundedBackground(panel, Paper);
            var viewport = CreateRect("Scrollable viewport", panel); Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = panel.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.horizontal = false; scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 32;
            content = CreateRect("Responsive vertical content", viewport);
            content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1); content.offsetMin = content.offsetMax = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(22, 22, 24, 24); layout.spacing = 12;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = content;
            panelScroll = scroll;
        }
        private void LateUpdate()
        {
            if (!IsReady || !game || !game.Task) return;
            if (previousSafeArea != Screen.safeArea || previousScreen != new Vector2(Screen.width, Screen.height)) UpdateSafeArea();
            PanelStamp wantedKey = MakePanelKey();
            if (panelInvalid || !wantedKey.Equals(panelKey)) RebuildPanel();
            if (!Mathf.Approximately(previousTextScale, game.TextScale)) { ApplyTextScale(); ApplyLayout(); }
            UpdateReadOnlyFeedback();
        }
        private PanelStamp MakePanelKey()
        {
            return new PanelStamp {
                Mode = game.ResetConfirmation ? 0 : game.SettingsOpen ? 1 : game.IsPaused ? 2 : game.InMenu ? 3 : 4,
                Challenge = game.SelectedChallengeIndex, State = (int)game.Task.Session.State, Remaining = game.Task.Session.Remaining,
                Failure = (int)game.Task.Session.Failure, Prize = game.Task.Prize ? game.Task.Prize.GetInstanceID() : 0,
                Distance = game.Cameras.ObservationDistance,
                Flags = (game.Task.Session.Awarded ? 1 : 0) | (game.Cameras.PipEnabled ? 4 : 0) |
                    (game.Cameras.PipLowQuality ? 8 : 0) | (game.Cameras.Smooth ? 16 : 0) | (game.PositionAssist ? 32 : 0) | (game.CenterOfMassAssist ? 64 : 0)
            };
        }
        private void RebuildPanel()
        {
            if (!content) return;
            SavePanelPosition();
            panelFamily = game.ResetConfirmation ? "reset" : game.SettingsOpen ? "settings" : game.IsPaused ? "pause" : game.InMenu ? "menu" : game.ChallengeFinished ? "result" : "play";
            foreach (RectTransform node in panelNodes.Values) if (node) node.gameObject.SetActive(false);
            poolUses.Clear(); poolingPanel = true; vrPrimary = null;
            if (CompactPlay)
            {
                var task = game.Task;
                statusLabel.text = "抓取目标：" + (task.Prize ? task.Prize.DisplayName : task.TargetId)
                    + "\n剩余机会：" + task.Session.Remaining + " 次";
                FinishPanel();
                return;
            }
            if (game.Task.Session.State == GraspState.Error) ErrorPanel();
            else if (game.ResetConfirmation) ResetPanel();
            else if (game.SettingsOpen) SettingsPanel();
            else if (game.IsPaused) PausePanel();
            else if (game.InMenu) MenuPanel();
            else
            {
                Text(content, game.Task.Session.Awarded ? "挑战成功" : "机会已用完", 26, Ink, 38);
                Text(content, Hint(game.Task.Session), 18, Muted, 56);
                ResultActions();
            }
            if (!game.InMenu && !game.ChallengeFinished)
            {
                Spacer(8);
                ActionButton(content, "画中画 " + (game.Cameras.PipEnabled ? "关闭" : "开启"), () => { game.Cameras.TogglePip(); InvalidatePanel(); }, false, "camera.pip");
            }
            FinishPanel();
        }
        private void FinishPanel()
        {
            poolingPanel = false;
            panelKey = MakePanelKey(); panelInvalid = false; ApplyTextScale(); ApplyLayout(); RefreshPip();
            Canvas.ForceUpdateCanvases();
            if (panelScroll) { panelScroll.StopMovement(); panelScroll.verticalNormalizedPosition = scrollPositions.TryGetValue(panelFamily, out float position) ? position : 1; }
            if (EventSystem.current)
            {
                FocusRecord saved = focusPositions.TryGetValue(panelFamily, out FocusRecord record) ? record : default(FocusRecord);
                GameObject selected = saved.Control;
                Selectable control = selected ? selected.GetComponent<Selectable>() : null;
                // Pool identity is not action identity: the same button can mean
                // different actions in consecutive menus. Only the same action
                // may inherit keyboard focus after rebinding its node.
                bool sameAction = selected && controlActions.TryGetValue(selected, out string actionKey) && actionKey == saved.ActionKey;
                EventSystem.current.SetSelectedGameObject(sameAction && selected.activeInHierarchy && control && control.IsInteractable() ? selected : null);
            }
            SetVRPage();
        }
        private void SetVRPage()
        {
            if (!Neuralife.XR.PicoXR.Requested) return;
            Selectable focus = EventSystem.current && EventSystem.current.currentSelectedGameObject
                ? EventSystem.current.currentSelectedGameObject.GetComponent<Selectable>() : null;
            if (game.ResetConfirmation)
                foreach (Button button in content.GetComponentsInChildren<Button>())
                    if (button.name == "保留当前进度") focus = button;
            Neuralife.XR.PicoMenuNavigation.SetPage(CompactPlay ? null : panel, focus ? focus : vrPrimary);
        }
        private void SavePanelPosition()
        {
            if (string.IsNullOrEmpty(panelFamily)) return;
            if (panelScroll) scrollPositions[panelFamily] = panelScroll.verticalNormalizedPosition;
            GameObject selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            if (selected && selected.transform.IsChildOf(content) && controlActions.TryGetValue(selected, out string actionKey))
                focusPositions[panelFamily] = new FocusRecord { Control = selected, ActionKey = actionKey };
            else focusPositions.Remove(panelFamily);
        }
        private void ResultActions()
        {
            if (!game.ChallengeFinished) return;
            string label = game.Task.Session.Awarded
                ? (game.HasNextChallenge ? "下一关 · Enter" : "完成闯关 · Enter")
                : "重新闯关 · Enter";
            if (Neuralife.XR.PicoXR.Requested) label = label.Replace("Enter", "A");
            ActionButton(content, label, game.ContinueChallenge);
            if (game.Task.Session.Awarded) ActionButton(content, "再玩本关", game.StartGame, false);
            ActionButton(content, "返回挑战选择", game.ReturnToMenu, false);
        }
        private void ApplyLayout()
        {
            if (!panel || !game || !game.Cameras) return;
            bool compact = CompactPlay;
            statusCard.gameObject.SetActive(compact);
            modalBackdrop.gameObject.SetActive(!compact);
            panel.gameObject.SetActive(!compact);
            if (compact)
            {
                float width = Mathf.Min(safeRoot.rect.width - 32, statusLabel.preferredWidth + 30);
                float height = statusLabel.GetPreferredValues(statusLabel.text, Mathf.Max(1, width - 28), Mathf.Infinity).y;
                statusCard.sizeDelta = new Vector2(width, height + 18);
            }
            else
            {
                panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one * 0.5f;
                panel.anchoredPosition = Vector2.zero;
                panel.sizeDelta = new Vector2(Mathf.Min(600, safeRoot.rect.width - 32), 0);
                Canvas.ForceUpdateCanvases();
                float height = LayoutUtility.GetPreferredHeight(content);
                panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Min(height + 2, safeRoot.rect.height - 48));
            }
            // A centered modal overlays the scene; it does not squeeze the camera to one side.
            game.Cameras.SetObservationViewport(new Rect(0, 0, 1, 1));
        }
        private void MenuPanel()
        {
            Text(content, "游戏介绍", 26, Ink, 38);
            Text(content, Neuralife.XR.PicoXR.Requested
                ? "左摇杆选择 · A 确认 · 左摇杆移动 · 右扳机抓取 · X 暂停"
                : "WASD 移动 · Enter / Space 抓取 · 右键环绕 · 滚轮缩放 · C 画中画 · Esc 暂停", 18, Muted, 52);
            RectTransform choices = null;
            for (int i = 0; i < game.Challenges.Count; i++)
            {
                if (i % 2 == 0) choices = Row(content, 64);
                int index = i; ClawChallengeDefinition challenge = game.Challenges[i];
                if (!challenge) continue;
                ActionButton(choices, (i == game.SelectedChallengeIndex ? "● " : "○ ") + challenge.title,
                    () => { game.SelectChallenge(index); InvalidatePanel(); }, i == game.SelectedChallengeIndex, "challenge:" + challenge.challengeId);
            }
            if (game.Task.Challenge)
            {
                Text(content, game.Task.Challenge.instructions, 17, Muted, 56);
            }
            vrPrimary = ActionButton(content, "开始挑战", game.StartGame);
            ActionButton(content, "设置与无障碍", game.OpenSettings, false);
        }
        private void PausePanel()
        {
            Text(content, "已暂停", 27, Ink, 42);
            Text(content, "机构、重力与本轮计时均已冻结。仍可按住右键环绕观察。", 19, Muted, 100);
            ActionButton(content, Neuralife.XR.PicoXR.Requested ? "继续 · A" : "继续 · Esc", () => game.Pause(false));
            ActionButton(content, "设置", game.OpenSettings, false);
            ActionButton(content, "重新挑战", game.RequestReset, false);
            ActionButton(content, "取消并返回挑战选择", game.ReturnToMenu, false);
        }
        private void ResetPanel()
        {
            Text(content, "重新挑战？", 26, Ink, 42);
            Text(content, "本轮连接与速度将清除，所有奖品恢复相同 seed 的初始布局，次数重新开始。", 19, Muted, 124);
            ActionButton(content, "确认重新挑战", game.ConfirmReset);
            ActionButton(content, "保留当前进度", game.DeclineReset, false);
        }
        private void SettingsPanel()
        {
            Text(content, "设置与无障碍", 25, Ink, 40);
            AddSlider("机械提示音", 0, 1, game.Volume, game.SetVolume, "%", 100);
            AddSlider("文字大小", 0.9f, 1.2f, game.TextScale, game.SetTextScale, "%", 100);
            if (!Neuralife.XR.PicoXR.Requested)
            {
                ActionButton(content, "镜头距离：" + game.Cameras.DistanceName, () => { game.Cameras.CycleDistance(); InvalidatePanel(); }, false, "camera.distance");
                ActionButton(content, "镜头平滑：" + (game.Cameras.Smooth ? "开" : "关"), () => { game.SetCameraSmooth(!game.Cameras.Smooth); InvalidatePanel(); }, false, "camera.smooth");
                ActionButton(content, "还原观察角度", () => game.Cameras.ResetOrbit(), false);
            }
            else Text(content, "头显负责观察，按下右摇杆可回正。", 16, Muted, 54);
            ActionButton(content, "画中画质量：" + (game.Cameras.PipLowQuality ? "省电 320×240" : "清晰 480×360"),
                () => { game.SetPipQuality(!game.Cameras.PipLowQuality); InvalidatePanel(); }, false, "camera.pipQuality");
            ActionButton(content, "C01 定位辅助：" + (game.PositionAssist ? "开" : "关"), () => { game.SetPositionAssist(!game.PositionAssist); InvalidatePanel(); }, false, "assist.position");
            ActionButton(content, "狐狸重心提示：" + (game.CenterOfMassAssist ? "开" : "关"), () => { game.SetCenterOfMassAssist(!game.CenterOfMassAssist); InvalidatePanel(); }, false, "assist.mass");
            Text(content, "画中画会增加一次相机渲染。低性能设备可关闭或使用省电质量。", 15, Muted, 70);
            ActionButton(content, "返回", game.CloseSettings);
        }
        private void ErrorPanel()
        {
            Text(content, "场景尚未就绪", 25, Ink, 42);
            Text(content, game.Task.Diagnostic, 18, Muted, 130);
            ActionButton(content, "返回菜单", game.ReturnToMenu);
        }
        private void AddSlider(string title, float min, float max, float value, Action<float> changed, string suffix, float multiplier)
        {
            TextMeshProUGUI label = Text(content, title + " " + Mathf.RoundToInt(value * multiplier) + suffix, 18, Ink, 30);
            RectTransform root = CreateRect(title + " slider", content); Layout(root, 44);
            var slider = Ensure<Slider>(root); slider.onValueChanged.RemoveAllListeners(); slider.minValue = min; slider.maxValue = max; slider.direction = Slider.Direction.LeftToRight;
            controlActions[root.gameObject] = "slider:" + title;
            RectTransform track = CreateRect("Track", root); track.anchorMin = new Vector2(0, 0.38f); track.anchorMax = new Vector2(1, 0.62f); track.offsetMin = track.offsetMax = Vector2.zero;
            Ensure<Image>(track).color = SoftOrange;
            RectTransform fill = CreateRect("Fill", track); Stretch(fill); Ensure<Image>(fill).color = Accent;
            RectTransform handle = CreateRect("Handle", root); handle.anchorMin = handle.anchorMax = new Vector2(0, 0.5f); handle.sizeDelta = new Vector2(24, 30);
            var handleImage = Ensure<Image>(handle); handleImage.color = Accent;
            slider.fillRect = fill; slider.handleRect = handle; slider.targetGraphic = handleImage;
            slider.SetValueWithoutNotify(value);
            slider.onValueChanged.AddListener(amount => { label.text = title + " " + Mathf.RoundToInt(amount * multiplier) + suffix; changed(amount); });
        }
        private Button ActionButton(Transform parent, string caption, UnityAction action, bool primary = true, string actionKey = null)
        {
            RectTransform root = CreateRect("Action button", parent); root.name = caption; Layout(root, 48);
            var image = RoundedBackground(root, primary ? Accent : SoftOrange);
            var button = Ensure<Button>(root); button.targetGraphic = image; button.interactable = true; button.onClick.RemoveAllListeners();
            if (primary && !vrPrimary) vrPrimary = button;
            controlActions[root.gameObject] = "button:" + (actionKey ?? caption);
            ColorBlock colors = button.colors; colors.highlightedColor = new Color(1.12f, 1.08f, 1.04f); colors.selectedColor = new Color(1.12f, 1.08f, 1.04f); colors.pressedColor = new Color(0.85f, 0.80f, 0.76f); colors.disabledColor = new Color(0.72f, 0.70f, 0.68f); button.colors = colors;
            var label = Text(root, caption, 17, primary ? Color.white : Ink, 0);
            label.alignment = TextAlignmentOptions.Center; Stretch(label.rectTransform, new Vector2(8, 5), new Vector2(-8, -5));
            if (action != null) button.onClick.AddListener(action);
            return button;
        }
        private TextMeshProUGUI Text(Transform parent, string value, float size, Color color, float minimumHeight)
        {
            RectTransform root = CreateRect("Text", parent);
            // RebuildPanel also runs after the Canvas is active. Suppress Awake/
            // OnEnable until this particular text has its independently owned font.
            root.gameObject.SetActive(false);
            var text = Ensure<TextMeshProUGUI>(root);
            text.font = font; text.fontSharedMaterial = fontMaterial; text.text = value ?? "";
            text.fontSize = size; text.color = color; text.richText = false;
            text.enableWordWrapping = true; text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false; text.alignment = TextAlignmentOptions.TopLeft;
            if (minimumHeight > 0 || root.GetComponent<LayoutElement>()) { var element = Ensure<LayoutElement>(root); element.minHeight = minimumHeight; element.preferredHeight = -1; element.flexibleHeight = 0; }
            int record = textSizes.FindIndex(item => item.Text == text);
            var entry = new TextScaleRecord { Text = text, Size = size };
            if (record < 0) textSizes.Add(entry); else textSizes[record] = entry;
            root.gameObject.SetActive(true);
            return text;
        }
        private RectTransform CreateRect(string name, Transform parent)
        {
            string key = null;
            if (poolingPanel)
            {
                string group = parent.GetInstanceID() + ":" + name;
                int index = poolUses.TryGetValue(group, out int used) ? used : 0;
                poolUses[group] = index + 1; key = group + ":" + index;
                if (panelNodes.TryGetValue(key, out RectTransform existing) && existing)
                { existing.gameObject.SetActive(true); existing.SetAsLastSibling(); return existing; }
            }
            var go = new GameObject(name, typeof(RectTransform)); go.layer = 5;
            var rect = (RectTransform)go.transform; rect.SetParent(parent, false);
            if (key != null) panelNodes.Add(key, rect);
            return rect;
        }
        private static T Ensure<T>(RectTransform root) where T : Component => root.GetComponent<T>() ?? root.gameObject.AddComponent<T>();
        private void BuildRoundedSprite()
        {
            roundedTexture = new Texture2D(64, 64, TextureFormat.RGBA32, false) { name = "Claw owned rounded UI", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[64 * 64];
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float dx = Mathf.Max(16 - (x + 0.5f), (x + 0.5f) - 48);
                    float dy = Mathf.Max(16 - (y + 0.5f), (y + 0.5f) - 48);
                    float distance = new Vector2(Mathf.Max(0, dx), Mathf.Max(0, dy)).magnitude;
                    pixels[y * 64 + x] = new Color(1, 1, 1, Mathf.Clamp01(16.5f - distance));
                }
            roundedTexture.SetPixels32(pixels); roundedTexture.Apply(false, true);
            roundedSprite = Sprite.Create(roundedTexture, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(16, 16, 16, 16));
        }
        private Image RoundedBackground(RectTransform root, Color color)
        {
            var image = Ensure<Image>(root); image.sprite = roundedSprite; image.type = Image.Type.Sliced; image.color = color;
            return image;
        }
        private static void Stretch(RectTransform root) { Stretch(root, Vector2.zero, Vector2.zero); }
        private static void Stretch(RectTransform root, Vector2 min, Vector2 max) { root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.offsetMin = min; root.offsetMax = max; }
        private static void Layout(RectTransform root, float height) { var element = Ensure<LayoutElement>(root); element.minHeight = height; element.preferredHeight = height; element.flexibleHeight = 0; }
        private RectTransform Row(Transform parent, float height)
        {
            RectTransform root = CreateRect("Responsive button row", parent); Layout(root, height);
            var row = Ensure<HorizontalLayoutGroup>(root); row.spacing = 5; row.childControlWidth = row.childControlHeight = true; row.childForceExpandWidth = true; row.childForceExpandHeight = true; return root;
        }
        private void Spacer(float height) { Layout(CreateRect("Space", content), height); }
        private void InvalidatePanel() { panelInvalid = true; }
        private void ApplyTextScale()
        {
            if (!game) return; previousTextScale = game.TextScale;
            textSizes.RemoveAll(item => !item.Text);
            foreach (TextScaleRecord item in textSizes) item.Text.fontSize = item.Size * game.TextScale;
        }
        private void RefreshPip()
        {
            if (!pipFrame || !game || !game.Cameras) return;
            pipFrame.gameObject.SetActive(game.Cameras.PipEnabled && game.Cameras.PipTexture);
            pipImage.texture = game.Cameras.PipTexture;
            pipLabel.text = game.Cameras.PipViewName + " · 补充观察";
        }
        public bool AllowsObservationPointer(Vector2 point)
        {
            if (!IsReady || !isActiveAndEnabled) return true;
            if (!CompactPlay) return false;
            return !ContainsScreenPoint(pipFrame, point);
        }
        private static bool ContainsScreenPoint(RectTransform rect, Vector2 point)
            => rect && rect.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rect, point, null);
        private RectTransform Marker(string label, Color color, float size)
        {
            RectTransform root = CreateRect(label, safeRoot);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.sizeDelta = Vector2.one * size;
            var graphic = root.gameObject.AddComponent<Image>(); graphic.color = color; graphic.raycastTarget = false;
            root.gameObject.SetActive(false); return root;
        }
        private void PlaceMarker(RectTransform marker, Vector3 world, bool visible)
        {
            UnityEngine.Camera view = game.Cameras.CurrentCamera;
            Vector3 screen = view ? view.WorldToScreenPoint(world) : Vector3.zero;
            bool show = visible && view && screen.z > view.nearClipPlane && view.pixelRect.Contains(screen);
            marker.gameObject.SetActive(show);
            if (show && RectTransformUtility.ScreenPointToLocalPointInRectangle(safeRoot, screen, null, out Vector2 local)) marker.anchoredPosition = local;
        }
        private void UpdateReadOnlyFeedback()
        {
            var task = game.Task;
            bool playing = !game.InMenu;
            PrizePhysics target = task.Prize;
            bool aiming = playing && !game.IsPaused && task.Session.State == GraspState.Aiming && target && task.Challenge;
            bool position = aiming && task.Challenge.challengeId == "C01" && game.PositionAssist;
            bool mass = aiming && task.TargetId == "amber-fox" && game.CenterOfMassAssist;
            if (target)
            {
                Vector3 origin = task.Driver.CurrentToolPose.position;
                Vector3 reference = target.Body.worldCenterOfMass;
                float floor = target.AllBounds.min.y + 0.006f;
                PlaceMarker(toolMarker, new Vector3(origin.x, floor, origin.z), position);
                PlaceMarker(targetMarker, new Vector3(reference.x, floor, reference.z), position);
                PlaceMarker(massMarker, reference, mass);
            }
            else
            {
                toolMarker.gameObject.SetActive(false); targetMarker.gameObject.SetActive(false); massMarker.gameObject.SetActive(false);
            }
        }
        private void UpdateSafeArea()
        {
            previousSafeArea = Screen.safeArea; previousScreen = new Vector2(Screen.width, Screen.height);
            Rect normalized = NormalizeSafeArea(previousSafeArea, previousScreen);
            safeRoot.anchorMin = normalized.min; safeRoot.anchorMax = normalized.max;
            safeRoot.offsetMin = safeRoot.offsetMax = Vector2.zero;
            ApplyLayout();
        }
        public static Rect NormalizeSafeArea(Rect area, Vector2 screen)
        {
            if (!Finite(screen.x) || !Finite(screen.y) || !Finite(area.x) || !Finite(area.y) || !Finite(area.width) || !Finite(area.height) ||
                screen.x <= 0 || screen.y <= 0 || area.width <= 0 || area.height <= 0) return new Rect(0, 0, 1, 1);
            float x0 = Mathf.Clamp01(area.xMin / screen.x), y0 = Mathf.Clamp01(area.yMin / screen.y);
            float x1 = Mathf.Clamp01(area.xMax / screen.x), y1 = Mathf.Clamp01(area.yMax / screen.y);
            return Rect.MinMaxRect(x0, y0, Mathf.Max(x0, x1), Mathf.Max(y0, y1));
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        public void ReleaseRuntime()
        {
            if (game && game.Cameras) game.Cameras.Changed -= RefreshPip;
            if (canvasObject) { canvasObject.SetActive(false); Destroy(canvasObject); }
            if (ownedEventSystem) Destroy(ownedEventSystem);
            if (roundedSprite) Destroy(roundedSprite);
            if (roundedTexture) Destroy(roundedTexture);
            roundedSprite = null; roundedTexture = null;
            if (font)
            {
                Texture2D[] atlases = font.atlasTextures;
                if (atlases != null) foreach (Texture2D atlas in atlases) if (atlas) Destroy(atlas);
                if (fontMaterial) Destroy(fontMaterial);
                Destroy(font);
            }
            canvasObject = ownedEventSystem = null; canvas = null; font = null; fontMaterial = null;
            if (game && game.Cameras) game.Cameras.SetObservationViewport(new Rect(0, 0, 1, 1));
            safeRoot = content = pipFrame = panel = modalBackdrop = statusCard = null; statusLabel = null; pipImage = null; panelInvalid = true;
            textSizes.Clear(); panelNodes.Clear(); poolUses.Clear(); scrollPositions.Clear(); focusPositions.Clear(); controlActions.Clear();
            panelFamily = null; panelScroll = null; poolingPanel = false; previousTextScale = -1;
        }
        private static string Hint(ClawSession session)
        {
            if (session.State == GraspState.Returning) return "爪子正在安全回位，请稍候。还有机会时会自动准备下一次抓取。";
            if ((session.State == GraspState.Result || session.State == GraspState.End) && !session.Awarded && session.Remaining == 0)
                return "本关机会已用完。选择重新闯关即可补满次数，再挑战一次。";
            if (session.State == GraspState.Aiming) return "按住右键环绕，确认左右与深度。对准对象上方后按 Enter，机构会安全接近并低速寻找抓点。";
            if (session.Failure == GraspFailure.None && session.State != GraspState.Result && session.State != GraspState.End) return "请观察接近、接触和抓持过程。只有目标释放后完整进入出口并稳定下来才获奖。";
            if (session.Awarded) return "目标已稳定进入出口！耐心观察和合适的抓点让这次移送成功了。";
            switch (session.Failure)
            {
                case GraspFailure.Misaligned: return "抓点偏离可抓区域。下次用侧面检查深度，偏心对象要靠近标记抓点。";
                case GraspFailure.NoContact: return "有效表面接触不足。请对准可包围的部位，避免只碰到边缘。";
                case GraspFailure.Penetrating: case GraspFailure.Obstructed: return "检测到穿透或障碍，已拒绝建立抓持。请换一个无遮挡的抓点。";
                case GraspFailure.UnstableGrip: return "接触无法稳定支撑重量或重心。请抓更靠近重心的部位。";
                case GraspFailure.Slipped: return "礼物在提升或移送时滑落。请更靠近推荐抓点，减少偏心力矩。";
                case GraspFailure.WrongTarget: return "投放的是其他对象。请先确认任务目标，再选择要抓取的物体。";
                case GraspFailure.Timeout: return "机构或稳定检测超时。可重置当前挑战，再检查接近路径。";
                default: return "目标没有稳定进入出口。爪子回位后会自动准备下一次抓取，已用次数保留。";
            }
        }
    }
}
