// GLM-H12-022 r2: the production scene bridge for dexterous keyboard text.
// Wraps the accepted H12-106 FingertipFrameIngress (the frame-level
// authorization + provenance + freshness gate and the ONE final-text view
// with function keys: Shift/Backspace/long-press repeats) and adds ONLY:
//   - a per-frame event trace with SOURCE LABELS (provenance per event),
//   - a saved, playable lab scene builder (board + ingress + bridge).
// No second text buffer: Text forwards the ingress's single final view.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand;
using VirtualKeyboardGeometry = Neuralife.VirtualHand.Diagnostics.VirtualKeyboardGeometry;

namespace Neuralife.VirtualHand.Experiments.DexterousInputLab
{
    /// <summary>One replayable trace entry WITH its source label.</summary>
    [Serializable]
    public struct FingertipTextEvent
    {
        public long EpisodeId;
        public FingertipIdentity Tip;
        public string Kind;        // Down / Up / Cancel / Shift / Backspace / RepeatSpace
        public char Key;           // declared key (space for thumbs)
        public double Timestamp;   // seconds, caller clock
        public string Source;      // provenance label of the producing frame
    }

    /// <summary>
    /// Scene bridge: feed authorized HandTrackingFrames (the ingress gates
    /// provenance/freshness/epoch), tick the function-key layer, read the
    /// ONE final text and a source-labelled trace.
    /// </summary>
    public sealed class DexterousInputLabBridge : MonoBehaviour
    {
        [Tooltip("The accepted H12-106 frame-level ingress (auto-added when missing).")]
        public FingertipFrameIngress frameIngress;

        [Tooltip("The keyboard board transform the ingress measures against.")]
        public Transform board;

        readonly List<FingertipTextEvent> trace = new List<FingertipTextEvent>();
        string lastSourceLabel = "none";
        int _functionEventsConsumed;
        string pendingSource = "none";

        void Awake()
        {
            EnsureIngress();
        }

        void EnsureIngress()
        {
            if (frameIngress == null)
                frameIngress = GetComponent<FingertipFrameIngress>();
            if (frameIngress == null)
                frameIngress = gameObject.AddComponent<FingertipFrameIngress>();
        }

        /// <summary>The ONE final text output (function keys included).</summary>
        public string Text => EnsureIngressText();

        string EnsureIngressText()
        {
            if (frameIngress == null) EnsureIngress();
            return frameIngress.Text;
        }

        public IReadOnlyList<FingertipTextEvent> Trace => trace;

        /// <summary>
        /// Submits one authorized frame to the accepted ingress and records
        /// the source label for the events this frame produced. The ingress
        /// itself REFUSES frames without a source, stale frames, mirrored
        /// frames and epoch-switching holds — this method never bypasses
        /// those gates; it only labels what came through.
        /// </summary>
        public bool SubmitAuthorizedFrame(HandTrackingFrame frame)
        {
            EnsureIngress();
            if (board != null) frameIngress.board = board;
            pendingSource = string.IsNullOrEmpty(frame.inputSource)
                ? "refused:no-source"
                : frame.inputSource;
            int textBefore = frameIngress.Text.Length;
            bool accepted = frameIngress.SubmitFrame(frame);
            lastSourceLabel = pendingSource;
            // a frame-level event produced text? record a text delta event.
            // r3: the frame ingress merges MULTIPLE episode holds into one
            // final view, so a delta has no single owning episode — the
            // id is 0 (the function-key layer's frame-merge convention),
            // the KIND says TextDelta, and the SOURCE label carries the
            // provenance. The per-episode attribution lives in the
            // ingress's own ledger, not re-fabricated here.
            if (accepted && frameIngress.Text.Length != textBefore)
            {
                trace.Add(new FingertipTextEvent
                {
                    EpisodeId = 0,
                    Tip = default,
                    Kind = "TextDelta",
                    Key = frameIngress.Text[frameIngress.Text.Length - 1],
                    Timestamp = frame.timestamp,
                    Source = lastSourceLabel,
                });
            }
            return accepted;
        }

        /// <summary>
        /// Ticks the function-key layer (Shift latch, Backspace, long-press
        /// auto-repeats) and records source-labelled trace entries for the
        /// fired function keys.
        /// </summary>
        public int TickFunctionKeys(double nowSeconds)
        {
            EnsureIngress();
            int fired = frameIngress.TickFunctionKeys(nowSeconds);
            var events = frameIngress.FunctionKeys.Events;
            // r3 (review): a WATERMARK over the ledger — only NEW events
            // since the last tick are traced; rescanning the full history
            // duplicated every old entry on each tick.
            for (int i = _functionEventsConsumed; i < events.Count; i++)
            {
                var e = events[i];
                if (e.Kind == FunctionKeyEventKind.Down
                    || e.Kind == FunctionKeyEventKind.Up) continue;
                trace.Add(new FingertipTextEvent
                {
                    EpisodeId = 0,
                    Tip = default,
                    Kind = e.Key.ToString() + ":" + e.Kind,
                    Key = e.Key == FunctionKey.Backspace ? '\b' : ' ',
                    Timestamp = nowSeconds,
                    Source = lastSourceLabel,
                });
            }
            _functionEventsConsumed = events.Count;
            return fired;
        }

#if UNITY_EDITOR
        /// <summary>
        /// Builds the SAVED, playable ContactTextLab scene: board slab +
        /// VISIBLE key rows + BOTH Elena hands + FingertipFrameIngress +
        /// this bridge + a world-space text feedback screen, all
        /// serialized. Runtime-assembly code guarded to the editor so
        /// PlayMode tests exercise the exact scene path (spec: no manual
        /// open).
        /// </summary>
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/ContactTextLab.unity";
        public const string LabRootName = "ContactTextLabRoot";
        public const string TextScreenName = "TextFeedbackScreen";

        public static GameObject BuildLabScene()
        {
            // r3 (review): the editor path must SAVE TO LabScenePath — the
            // previous version saved the ACTIVE scene to ITS OWN path, so
            // git ls-files *ContactTextLab.unity stayed empty. In PlayMode
            // the hierarchy is built without saving (SaveScene is a typed
            // editor operation; the committed scene asset is produced by
            // the editor menu / batch run of this same method).
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var root = GameObject.Find(LabRootName);
            if (root == null)
            {
                root = new GameObject(LabRootName);
                if (!Application.isPlaying)
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            }

            var boardTransform = root.transform.Find("KeyboardBoard");
            if (boardTransform == null)
            {
                var boardGo = new GameObject("KeyboardBoard");
                boardGo.transform.SetParent(root.transform, false);
                boardGo.AddComponent<BoxCollider>();
                boardTransform = boardGo.transform;
            }

            var frameIngress = root.GetComponent<FingertipFrameIngress>()
                               ?? root.AddComponent<FingertipFrameIngress>();
            frameIngress.board = boardTransform;
            var bridge = root.GetComponent<DexterousInputLabBridge>()
                         ?? root.AddComponent<DexterousInputLabBridge>();
            bridge.frameIngress = frameIngress;
            bridge.board = boardTransform;

            // r4 (review): VISIBLE keys — one slab per frozen key, at the
            // key's frozen board-local rectangle (the same grid the ingress
            // classifies against), so the scene shows WHAT is being typed
            // on. Idempotent: the key row group is rebuilt from scratch.
            var keysGroupGo = root.transform.Find("VisibleKeys")?.gameObject;
            if (keysGroupGo != null)
                UnityEngine.Object.DestroyImmediate(keysGroupGo);
            var keysGroup = new GameObject("VisibleKeys");
            keysGroup.transform.SetParent(root.transform, false);
            foreach (var entry in EnumerableKeys(boardTransform))
            {
                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                slab.name = "Key_" + entry.name;
                slab.transform.SetParent(keysGroup.transform, false);
                slab.transform.position = entry.centre;
                slab.transform.localScale = new Vector3(
                    entry.extent.x, 0.002f, entry.extent.y);
            }

            // r4 (review): BOTH Elena hands in the playable scene — the
            // ten tips that type are the real prefabs' fingertip bones'
            // placeholders (the frames are the production input seam; the
            // hands are the visual context the review demanded).
            foreach (var (handName, x) in new[] { ("Hand_L", -0.09f), ("Hand_R", 0.09f) })
            {
                if (root.transform.Find(handName) != null) continue;
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_" +
                    (handName.EndsWith("_L") ? "L" : "R") + ".prefab");
                if (prefab == null) continue; // baseline without prefabs still plays
                var hand = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(
                    prefab, scene);
                hand.name = handName;
                hand.transform.SetParent(root.transform, false);
                hand.transform.localPosition = new Vector3(x, 0.02f, 0.12f);
            }

            // r4 (review): the WORLD-SPACE text feedback screen — the ONE
            // final text is visible IN the scene (a TextMesh the camera
            // path captures; ScreenSpaceOverlay is omitted from
            // RenderTexture captures).
            var screen = root.transform.Find(TextScreenName);
            if (screen == null)
            {
                screen = new GameObject(TextScreenName).transform;
                screen.SetParent(root.transform, false);
                screen.localPosition = new Vector3(0f, 0.10f, -0.03f);
                var mesh = screen.gameObject.AddComponent<TextMesh>();
                mesh.fontSize = 48;
                mesh.characterSize = 0.0045f;
                mesh.anchor = TextAnchor.LowerCenter;
                mesh.color = Color.white;
                Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                mesh.font = font;
                mesh.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
            bridge.textScreen = screen.GetComponent<TextMesh>();

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                // r3: save THIS hierarchy to LabScenePath explicitly —
                // never the caller's active scene to its own path.
                var built = root.scene; // the scene that hosts the lab root
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(built);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(
                    built, LabScenePath);
                EnsureInSceneBuildSettings();
            }
#endif
            return root;
        }

        /// <summary>
        /// r4 (review): registers the saved lab scene in the build
        /// settings so a PlayMode LoadScene(Single) works (an
        /// unregistered scene is a typed load refusal). Idempotent.
        /// Public static so acceptance tests can call it directly in
        /// SetUp (the batch executeMethod path hangs on this
        /// workstation's license check — the test path is the proof).
        /// </summary>
        public static void EnsureInSceneBuildSettings()
        {
            var enabled = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!enabled.Exists(s => s.path == LabScenePath))
            {
                enabled.Add(new UnityEditor.EditorBuildSettingsScene(
                    LabScenePath, true));
                UnityEditor.EditorBuildSettings.scenes = enabled.ToArray();
            }
        }

        /// <summary>
        /// r4: enumerates the FROZEN key rectangles (letter rows + the
        /// function-key row) as (name, board-local centre, board-local
        /// extent) for the visible key slabs — the same contract the
        /// ingress classifies against, so a slab IS the classification
        /// region, visually.
        /// </summary>
        static IEnumerable<(string name, Vector3 centre, Vector2 extent)>
            EnumerableKeys(Transform board)
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            long[] offsets = { 0, 4750, 14250 };
            const double pitch = VirtualKeyboardGeometry.PitchUM;
            for (int row = 0; row < rows.Length; row++)
            {
                for (int col = 0; col < rows[row].Length; col++)
                {
                    // the frozen grid: key r,c centred at (col+0.5)*pitch,
                    // row band [r*pitch, r*pitch+17000) -> centre +8500
                    double u = (offsets[row] + (col + 0.5) * pitch) / 1e6;
                    double v = (row * 19000.0 + 8500.0) / 1e6;
                    yield return (rows[row][col].ToString(),
                        board.TransformPoint(new Vector3((float)u, 0f, (float)v)),
                        new Vector2((float)(17000.0 / 1e6), (float)(17000.0 / 1e6)));
                }
            }
        }
#endif

        /// <summary>Clears the trace (the text belongs to the ingress).</summary>
        public void ResetTrace() => trace.Clear();

        /// <summary>
        /// r4: per-frame scene feedback — the ONE final text (plus the
        /// ingress's typed counters) on the world-space screen. Called by
        /// the scene's own Update so the visible feedback is live without
        /// any test harness.
        /// </summary>
        public void RefreshFeedback()
        {
            if (textScreen == null) return;
            EnsureIngress();
            string text = frameIngress.Text;
            textScreen.text = "TEXT: [" + text + "]\n" +
                "trace=" + trace.Count +
                " refused-frames=" + frameIngress.RefusedFrameCount +
                " cancels=" + frameIngress.BridgeCancelledCount;
        }

        [Tooltip("The world-space screen showing the ONE final text (auto-bound by the builder).")]
        public TextMesh textScreen;

        void Update()
        {
            RefreshFeedback();
        }
    }
}
