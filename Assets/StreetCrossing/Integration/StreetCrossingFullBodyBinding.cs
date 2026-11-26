using System;
using Neuralife.XR;
using StreetCrossing.Player;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace StreetCrossing.Integration
{
    /// <summary>
    /// Glues the VirtualHand full-body prefab (Game04 source of truth) onto the Game03
    /// StreetCrossing player without touching any host script.
    ///
    /// Responsibilities:
    ///  - instantiate <see cref="BodyPrefabPath"/> at runtime, parented under the
    ///    PedestrianPlayerController root so ObservationTracker's raycast filter
    ///    (hit.IsChildOf(playerRoot)) still treats the body as "self" and lets gaze through;
    ///  - add <see cref="GameIntegrationAdapter"/> at runtime (the prefab intentionally
    ///    ships without it — FirstPersonFullBodyBuilder.cs:33 "belongs to Game02/Game03");
    ///  - feed root-motion-derived locomotion (m/s in body space + yaw deg/s) into
    ///    <see cref="GameIntegrationAdapter.FeedLocomotion"/> every LateUpdate;
    ///  - keep the first-person body visible by default and expose its ten hand actions
    ///    on desktop number keys. Appearance is handled by FullBodyAppearanceController
    ///    (B/V on desktop, Y in VR); VR hand poses remain tracking-driven.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StreetCrossingFullBodyBinding : MonoBehaviour
    {
        /// <summary>
        /// Project-relative path of the full-body prefab. The prefab lives under a Resources
        /// folder so player builds resolve it via <c>Resources.Load("FirstPersonFullBody")</c>
        /// (see <see cref="LoadBodyPrefab"/>); in the editor it is also loadable via AssetDatabase.
        /// </summary>
        public const string BodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";

        /// <summary>
        /// Resources-relative name of the prefab, used only by the player-build fallback in
        /// <see cref="LoadBodyPrefab"/> (Resources.Load paths are project-Resources-relative,
        /// without the .prefab extension).
        /// </summary>
        const string BodyPrefabResourceName = "FirstPersonFullBody";

        /// <summary>
        /// Per-frame planar displacement gate (metres). Below this the avatar is considered
        /// standing still and a zero-velocity feed is issued instead, so the WalkCycleDriver
        /// (blend threshold 0.01 m/s) settles back to idle.
        /// </summary>
        public const float MinDisplacementPerFrameMeters = 0.001f;

        /// <summary>
        /// Largest deltaTime accepted for a velocity feed (seconds). Larger deltas mean a
        /// hitch, scene load or teleport: the frame is dropped and the baseline re-primed so
        /// the differential never turns a discontinuity into a fake sprint.
        /// </summary>
        public const float MaxDeltaTimeSeconds = 0.5f;

        /// <summary>Minimum yaw change per frame (degrees) treated as an actual turn.</summary>
        public const float MinYawDeltaPerFrameDegrees = 0.01f;

        /// <summary>The instance created by <see cref="EnsureWiring"/>; null until wiring succeeds.</summary>
        public GameObject BodyInstance { get; private set; }

        /// <summary>Adapter added to <see cref="BodyInstance"/> at runtime (never stored on the prefab).</summary>
        public GameIntegrationAdapter Adapter { get; private set; }

        /// <summary>Desktop-only numbered hand actions; absent when PICO tracking is requested.</summary>
        public VirtualHandShowcase DesktopShowcase { get; private set; }

        /// <summary>Transform the body is parented under (PedestrianPlayerController root).</summary>
        public Transform PlayerRoot { get; private set; }

        /// <summary>True once the body was instantiated and the adapter wired.</summary>
        public bool IsWired => Adapter != null && BodyInstance != null && PlayerRoot != null;

        HandGestureRecognizer gestures;
        StreetTrackedHands trackedHands;
        PedestrianPlayerController boundPlayer;
        bool openHandSeen;

        PedestrianPlayerController _player;
        Camera _configuredView;
        bool _primed;              // baseline pose stored, differential feeds allowed
        bool _firstPerson = true;  // binding owns the toggle state; starts hidden-head (standing)
        Vector3 _prevPosition;
        Vector3 _prevForward;
        bool _warnedPrefabMissing;

        /// <summary>
        /// Runtime bootstrap. AfterSceneLoad guarantees scene objects (the player controller)
        /// already exist; <see cref="EnsureWiring"/> keeps retrying otherwise.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void Bootstrap()
        {
            var host = new GameObject("StreetCrossingFullBodyBinding");
            DontDestroyOnLoad(host);
            host.AddComponent<StreetCrossingFullBodyBinding>();
        }

        void Update()
        {
            EnsureWiring();

            PollKeyboard();

            // Re-bind after a scene reload destroyed the player or the body instance.
            if (!IsWired)
                _primed = false;
        }

        void LateUpdate()
        {
            TickLocomotion(Time.deltaTime);
            if (!gestures || !boundPlayer || !PicoXR.Requested || !trackedHands ||
                !trackedHands.RightGestureTracked)
            {
                openHandSeen = false;
                return;
            }
            var gesture = gestures.RightGesture.type;
            if (gesture == HandGestureType.Open) openHandSeen = true;
            if (openHandSeen && gesture == HandGestureType.Pinch)
            {
                openHandSeen = false;
                boundPlayer.InspectFacingSign();
            }
        }

        /// <summary>
        /// Idempotently instantiates + wires the full-body prefab under the player root.
        /// Public so EditMode tests (and hosts with unusual bootstrap orders) can drive it.
        /// </summary>
        public bool EnsureWiring()
        {
            if (IsWired)
            {
                ConfigureEyeCamera();
                return true;
            }

            var player = FindObjectOfType<PedestrianPlayerController>();
            if (player == null)
                return false;

            _player = player;
            boundPlayer = player;
            PlayerRoot = player.transform;

            if (BodyInstance == null)
            {
                var prefab = LoadBodyPrefab();
                if (prefab == null)
                {
                    if (!_warnedPrefabMissing)
                    {
                        _warnedPrefabMissing = true;
                        Debug.LogWarning($"[StreetCrossingFullBodyBinding] Full-body prefab not found at '{BodyPrefabPath}'. " +
                                         "In player builds the prefab must live under a Resources folder as 'FirstPersonFullBody'; retrying every frame.");
                    }

                    PlayerRoot = null; // retry next frame
                    return false;
                }

                BodyInstance = Instantiate(prefab);
                _configuredView = null;
                gestures = BodyInstance.GetComponentInChildren<HandGestureRecognizer>(true);
                if (!gestures) gestures = BodyInstance.AddComponent<HandGestureRecognizer>();
                openHandSeen = false;
                BodyInstance.name = "FirstPersonFullBody(StreetCrossing)";
                BodyInstance.transform.SetParent(PlayerRoot, false);
                BodyInstance.transform.localPosition = Vector3.zero;
                BodyInstance.transform.localRotation = Quaternion.identity;

                // Verify the baked palm fits and calibrate instances from older prefabs.
                int wristAligned = ElenaWristAligner.HealBody(BodyInstance.transform);
                Debug.Log($"[StreetCrossingFullBodyBinding] Elena wrist landmark alignment {wristAligned}/2 hands (target <2 cm residual).");

                // Pin avatar SMRs to explicit Bone4 before any posing: the platform
                // default quality level can resolve to OneBone on Android, which renders
                // the avatar segmented/torn. Logs the once-per-session evidence line.
                BodyInstance.AddComponent<Neuralife.VirtualHand.Body.AvatarSkinQuality>().Apply();

                // Measure with the same four-influence skinning used for rendering.
                BodyInstance.AddComponent<Neuralife.VirtualHand.Body.AvatarWristCuffFit>().Apply();

                BodyInstance.AddComponent<BodySkinTintApplier>().Apply();
            }

            if (Adapter == null)
            {
                // The prefab deliberately ships without the adapter (Game02/Game03 hosts add
                // it themselves). AddComponent fires Awake() => Wire(), which auto-populates
                // the four public fields; the null-guard fallback below only fills any field
                // Wire() could not find, using the same lookup Wire() uses.
                Adapter = BodyInstance.GetComponent<GameIntegrationAdapter>();
                if (Adapter == null)
                    Adapter = BodyInstance.AddComponent<GameIntegrationAdapter>();

                if (Adapter.poseController == null)
                    Adapter.poseController = BodyInstance.GetComponentInChildren<FullBodyPoseController>(true);
                if (Adapter.locomotion == null)
                    Adapter.locomotion = BodyInstance.GetComponentInChildren<LowerBodyPoseController>(true);
                if (Adapter.visibility == null)
                    Adapter.visibility = BodyInstance.GetComponentInChildren<FirstPersonVisibility>(true);
                if (Adapter.appearance == null)
                    Adapter.appearance = BodyInstance.GetComponentInChildren<FullBodyAppearanceController>(true);
            }

            // Standing pose + first-person (head meshes hidden via FirstPersonVisibility's
            // pre-wired HiddenRenderers list; no extra hide logic added here).
            Adapter.SetSeated(false);
            Adapter.SetFirstPerson(true);
            ConfigureEyeCamera();
            if (!PicoXR.Requested)
            {
                Adapter.poseController.ApplyPose(FullBodyPoseController.PoseDesktopHandsVisible);
                ConfigureDesktopShowcase();
            }
            _firstPerson = true;

            PrimeBaseline(PlayerRoot.position, PlayerRoot.forward);
            return true;
        }

        void ConfigureDesktopShowcase()
        {
            if (DesktopShowcase) return;

            // The shared showcase owns the calibrated finger poses. Disable its
            // standalone navigation keys so E/Space and the game's other controls
            // retain their gameplay meanings. The body's appearance controller owns B.
            DesktopShowcase = BodyInstance.AddComponent<VirtualHandShowcase>();
            DesktopShowcase.ResumeHandControl();
            foreach (var driver in BodyInstance.GetComponentsInChildren<HandRigDriver>(true))
            {
                if (driver.IsMirrored && !DesktopShowcase.leftHand)
                    DesktopShowcase.leftHand = driver;
                else if (!driver.IsMirrored && !DesktopShowcase.rightHand)
                    DesktopShowcase.rightHand = driver;
            }
            if (DesktopShowcase.leftHand) DesktopShowcase.leftHand.CacheBones();
            if (DesktopShowcase.rightHand) DesktopShowcase.rightHand.CacheBones();
            DesktopShowcase.suspendOtherHandDrivers = false;
            DesktopShowcase.nextActionKey = KeyCode.None;
            DesktopShowcase.previousActionKey = KeyCode.None;
            DesktopShowcase.toggleBlueKey = KeyCode.None;
            DesktopShowcase.playPauseKey = KeyCode.None;
            DesktopShowcase.helpKey = KeyCode.None;
            DesktopShowcase.slowerKey = KeyCode.None;
            DesktopShowcase.fasterKey = KeyCode.None;
            DesktopShowcase.showOnScreenLegend = false;
            DesktopShowcase.enabled = true;
            DesktopShowcase.RefreshPoses();
        }

        void ConfigureEyeCamera()
        {
            Camera view = _player ? _player.View : null;
            if (!view || _configuredView == view || !Adapter.visibility) return;
            if (PicoXR.Requested)
            {
                var rig = view.GetComponentInParent<PicoRig>();
                if (!rig || !rig.TrackingSpace) return;

                Transform eyes = BodyInstance.transform.Find("BodyRoot/EyeCenter");
                if (eyes)
                {
                    var bodyAligner = BodyInstance.GetComponent<TrackedAvatarBodyAligner>();
                    if (!bodyAligner) bodyAligner = BodyInstance.AddComponent<TrackedAvatarBodyAligner>();
                    bodyAligner.Bind(view.transform, eyes);
                }

                trackedHands = BodyInstance.GetComponent<StreetTrackedHands>();
                if (!trackedHands) trackedHands = BodyInstance.AddComponent<StreetTrackedHands>();
                trackedHands.Bind(Adapter.poseController, rig.TrackingSpace);
            }
            Adapter.visibility.FirstPersonCamera = view;
            int headLayer = LayerMask.NameToLayer("LocalAvatarHead");
            foreach (var head in Adapter.visibility.HiddenRenderers)
                if (head) head.gameObject.layer = headLayer;
            // Keep the local face out of the eye camera even when B restores it for spectators.
            view.cullingMask &= ~(1 << headLayer);
            if (!PicoXR.Requested)
            {
                Transform eyes = BodyInstance.transform.Find("BodyRoot/EyeCenter");
                if (eyes) view.transform.position = eyes.position + PlayerRoot.forward * 0.05f;
            }
            _configuredView = view;
        }

        /// <summary>
        /// One differential locomotion cycle: diffs the player root's planar pose against the
        /// previous frame, converts to body-space velocity + yaw rate and feeds the adapter.
        /// LateUpdate calls this with <see cref="Time"/>.deltaTime; tests call it explicitly.
        /// </summary>
        public void TickLocomotion(float deltaTime)
        {
            if (!IsWired)
                return;

            Vector3 position = PlayerRoot.position;
            Vector3 forward = PlayerRoot.forward;

            if (!_primed)
            {
                PrimeBaseline(position, forward);
                return;
            }

            Vector3 delta = position - _prevPosition;
            float planarDisplacement = new Vector2(delta.x, delta.z).magnitude;

            // Yaw derives from the forward vector alone, so rotation-in-place frames
            // (zero planar displacement) must still feed the turn rate (30° / 0.1 s = 300°/s).
            float yawDelta = SignedYawDeltaDegrees(_prevForward, forward);
            float yawRate = Mathf.Abs(yawDelta) < MinYawDeltaPerFrameDegrees ? 0f : yawDelta / deltaTime;

            if (deltaTime <= 0f || deltaTime > MaxDeltaTimeSeconds)
            {
                // No usable dt (hitch/teleport): report "standing still" so the walk cycle
                // decays instead of freezing at the last stride, then re-prime.
                Adapter.FeedLocomotion(Vector2.zero, 0f);
                PrimeBaseline(position, forward);
                return;
            }

            if (planarDisplacement <= MinDisplacementPerFrameMeters)
            {
                // Pivot turn in place: translation is zero but the yaw rate is real.
                Adapter.FeedLocomotion(Vector2.zero, yawRate);
                PrimeBaseline(position, forward);
                return;
            }

            // Body space: +X = wearer's right, +Y = forward (FullBodyPoseController header).
            Vector3 right = PlayerRoot.right;
            Vector2 planarVelocity = new Vector2(
                Vector3.Dot(delta, Flatten(right)) / deltaTime,
                Vector3.Dot(delta, Flatten(forward)) / deltaTime);

            Adapter.FeedLocomotion(planarVelocity, yawRate);
            PrimeBaseline(position, forward);
        }

        /// <summary>Optional visibility control for diagnostics; normal play keeps the head hidden.</summary>
        public void ToggleFirstPerson()
        {
            _firstPerson = !_firstPerson;
            if (Adapter != null)
                Adapter.SetFirstPerson(_firstPerson);
        }

        /// <summary>Cycles the shared appearance controller; input is owned by that controller.</summary>
        public void CycleAppearance()
        {
            if (Adapter != null && Adapter.appearance != null)
                Adapter.appearance.ToggleMode();
        }

        void PollKeyboard()
        {
#if ENABLE_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null)
                return;

            if (keyboard.f6Key.wasPressedThisFrame)
                ToggleFirstPerson();
#endif
        }

        void PrimeBaseline(Vector3 position, Vector3 forward)
        {
            _prevPosition = position;
            _prevForward = Flatten(forward);
            _primed = true;
        }

        static Vector3 Flatten(Vector3 v)
        {
            v.y = 0f;
            return v.normalized;
        }

        /// <summary>Signed planar yaw change in degrees (positive = turning left, CCW around +Y).</summary>
        static float SignedYawDeltaDegrees(Vector3 fromForward, Vector3 toForward)
        {
            float fromYaw = Mathf.Atan2(fromForward.x, fromForward.z) * Mathf.Rad2Deg;
            float toYaw = Mathf.Atan2(toForward.x, toForward.z) * Mathf.Rad2Deg;
            return Mathf.DeltaAngle(fromYaw, toYaw);
        }

        static GameObject LoadBodyPrefab()
        {
#if UNITY_EDITOR
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(BodyPrefabPath);
            if (asset != null)
                return asset;
#endif
            // Player-build fallback: resolves because the prefab lives under
            // Assets/StreetCrossing/Resources (see BodyPrefabPath). Also reached in the
            // editor when the AssetDatabase load above misses.
            return Resources.Load<GameObject>(BodyPrefabResourceName);
        }
    }
}
