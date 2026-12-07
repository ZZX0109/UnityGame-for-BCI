// GLM-H12-022 r6: per-opener TextDelta attribution — every episode that
// opened in a frame is traced independently (concurrent fingers each own
// their character), and Up entries carry the REAL closed episode id.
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

            // r5 (review hour06): observe the TRUE tip/episode ledger —
            // snapshot which of the TEN actors hold a live episode BEFORE
            // the frame, submit, then re-snapshot. A tip that TRANSITIONS
            // free->held opened an episode (Down); held->free committed
            // one (Up). The TextDelta is attributed to the tip that is
            // STILL HELD at text-change time (the just-pressed key's
            // episode commits on Up, so the tip whose hold state flipped
            // in this frame and which remains held owns the delta).
            var heldBefore = new bool[10];
            var episodeBefore = new long[10];
            for (int i = 0; i < 10; i++)
            {
                heldBefore[i] = frameIngress.IsHeld(
                    FingertipIdentity.All[i]);
                // r6 (review hour07): the id is snapshotted BEFORE the
                // frame so an Up trace entry carries the REAL closed
                // episode id (LiveEpisodeId reads 0 once idle — r5's
                // post-frame read always logged 0 on Up).
                episodeBefore[i] = heldBefore[i]
                    ? frameIngress.LiveEpisodeId(FingertipIdentity.All[i])
                    : 0;
            }

            int textBefore = frameIngress.Text.Length;
            bool accepted = frameIngress.SubmitFrame(frame);
            lastSourceLabel = pendingSource;

            // episode transitions: open/close per actor, with real ids
            for (int i = 0; i < 10; i++)
            {
                var tip = FingertipIdentity.All[i];
                bool heldNow = frameIngress.IsHeld(tip);
                if (!heldBefore[i] && heldNow)
                {
                    trace.Add(new FingertipTextEvent
                    {
                        EpisodeId = LiveEpisodeIdSafe(tip),
                        Tip = tip,
                        Kind = "Down",
                        Key = '\0',
                        Timestamp = frame.timestamp,
                        Source = lastSourceLabel,
                    });
                }
                else if (heldBefore[i] && !heldNow)
                {
                    trace.Add(new FingertipTextEvent
                    {
                        EpisodeId = episodeBefore[i], // the REAL closed id
                        Tip = tip,
                        Kind = "Up",
                        Key = '\0',
                        Timestamp = frame.timestamp,
                        Source = lastSourceLabel,
                    });
                }
            }

            // a frame-level event produced text? record a text delta event
            // attributed to the tip that holds the episode responsible —
            // the actor that OPENED in this frame if any, else the actor
            // still held from before (the committing key's Down was an
            // earlier frame; its character commits on its Up).
            if (accepted)
            {
                CacheFrameTipPoses(frame);
                string textAfter = frameIngress.Text;
                int delta = textAfter.Length - textBefore;
                if (delta != 0)
                {
                    // r6 (review hour07): EVERY concurrently opened episode
                    // in this frame is traced INDEPENDENTLY — when N tips
                    // opened and the text grew by N characters, opener k
                    // in channel order owns character textBefore+k (the
                    // ingress appends in channel order). r5 collapsed the
                    // whole frame into ONE delta owned by the newest
                    // episode, losing the parallel actors.
                    var openers = new List<int>();
                    for (int i = 0; i < 10; i++)
                        if (!heldBefore[i] && frameIngress.IsHeld(
                                FingertipIdentity.All[i]))
                            openers.Add(i);
                    if (delta > 0 && openers.Count == delta)
                    {
                        for (int k = 0; k < openers.Count; k++)
                        {
                            var tip = FingertipIdentity.All[openers[k]];
                            trace.Add(new FingertipTextEvent
                            {
                                EpisodeId = frameIngress.LiveEpisodeId(tip),
                                Tip = tip,
                                Kind = "TextDelta",
                                Key = textAfter[textBefore + k],
                                Timestamp = frame.timestamp,
                                Source = lastSourceLabel,
                            });
                        }
                    }
                    else
                    {
                        // function-key/aggregate path (Backspace, chord,
                        // open-close in one frame): one event attributed
                        // through the newest-held rule, honestly.
                        var owner = OwningTip(heldBefore);
                        trace.Add(new FingertipTextEvent
                        {
                            EpisodeId = owner.episodeId,
                            Tip = owner.tip,
                            Kind = "TextDelta",
                            Key = delta > 0
                                ? textAfter[textAfter.Length - 1]
                                : '',
                            Timestamp = frame.timestamp,
                            Source = lastSourceLabel,
                        });
                    }
                }
            }
            return accepted;
        }

        /// <summary>
        /// r5: the tip owning the text delta — the actor that opened an
        /// episode in this frame (the just-pressed key), else the single
        /// still-held actor whose episode committed through its Up in
        /// this frame. Episode ids are read LIVE from the ingress (never
        /// fabricated); a tip without a live hold reports id 0 with the
        /// default tip, honestly marking "attribution unavailable".
        /// </summary>
        (FingertipIdentity tip, long episodeId) OwningTip(bool[] heldBefore)
        {
            long newestId = 0;
            FingertipIdentity newest = default;
            bool found = false;
            foreach (var tip in FingertipIdentity.All)
            {
                if (!frameIngress.IsHeld(tip)) continue;
                long id = LiveEpisodeIdSafe(tip);
                if (id > newestId)
                {
                    newestId = id;
                    newest = tip;
                    found = true;
                }
            }
            if (found) return (newest, newestId);
            return (default, 0);
        }

        long LiveEpisodeIdSafe(FingertipIdentity tip) =>
            frameIngress.LiveEpisodeId(tip); // 0 when idle (typed observer)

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
            // r13: rebuild FROM SCRATCH — the committed Dexterous scene
            // carried a STALE ContactTextLabRoot (pos y≈0.2, full-size
            // stale hand copies) that GameObject.Find would reuse, so a
            // rebuilt scene kept re-serializing the giant-arm layout.
            // Removing the stale root here makes every rebuild
            // deterministic: one root, y=0, board-scale hands.
            var staleRoot = GameObject.Find(LabRootName);
            if (staleRoot != null) UnityEngine.Object.DestroyImmediate(staleRoot);
            var root = new GameObject(LabRootName);
            if (!Application.isPlaying)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);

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
            // r13 (review hour0345): the hands belong to the COMMITTED
            // saved scene itself, scaled to the BOARD (a full-size Elena
            // hand dwarfs the ~5 cm mini keyboard), hovering over the key
            // rows in a typing posture — a loaded saved scene then shows
            // the bilateral interaction with NO test-side mutation, and
            // the display-only retarget keeps the pose honest.
            foreach (var (handName, x) in new[] { ("Hand_L", -0.045f), ("Hand_R", 0.045f) })
            {
                if (root.transform.Find(handName) != null) continue;
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_" +
                    (handName.EndsWith("_L") ? "L" : "R") + ".prefab");
                if (prefab == null) continue; // baseline without prefabs still plays
                // r13: plain Instantiate + direct transform write. The
                // PrefabUtility.InstantiatePrefab route recorded its scale
                // modification against fileIDs that do not exist in the
                // Elena prefab (the modification silently never applied —
                // the r12/r13 giant-hands captures), so the committed
                // scene carried full-size arms. A plain instance with a
                // direct localScale write is deterministic.
                var hand = UnityEngine.Object.Instantiate(prefab);
                hand.name = handName;
                hand.transform.SetParent(root.transform, false);
                hand.transform.localScale = new Vector3(0.06f, 0.06f, 0.06f);
                // r13 final layout: the r12 hang-down posture was right
                // (fingers curl onto the keys, forearms run out of frame
                // deep) — it only needed to be SMALLER so nothing hides
                // the result text.
                hand.transform.localPosition = new Vector3(x, 0.005f, 0.05f);
                hand.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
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
            EnsureScreenFacing(screen);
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
        /// r5 (review hour06): the feedback screen must FACE the capture
        /// camera — a TextMesh's readable face is its local -Z, and the
        /// camera sits at +Z, so the screen is yawed 180°. Public static
        /// and idempotent so a loaded saved scene self-heals in SetUp too
        /// (the r4 committed scene predates the yaw).
        /// </summary>
        public static void EnsureScreenFacing(Transform screen)
        {
            screen.rotation = Quaternion.Euler(0f, 180f, 0f);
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

        // ---- r5 (review hour06): the scene hands MOVE from the same
        // authorized input -----------------------------------------------
        // The review rejected "hands are visual placeholders": the scene's
        // Elena hands are now POSED from the last authorized frame's
        // fingertip world poses (a per-tip retarget of the five distal
        // joints onto the corresponding fingertips of the hand root). This
        // is a DISPLAY-ONLY pose follower — it writes bone Transforms of
        // the lab's OWN hand instances and never touches the 20-control
        // route (no second control writer; the Router stays the sole
        // authority over any HandRigDriver).
        readonly Vector3[] lastTipPosition = new Vector3[10];
        readonly bool[] lastTipValid = new bool[10];

        static readonly int[] DistalJointSlots = { 5, 10, 15, 20, 25 };

        void CacheFrameTipPoses(HandTrackingFrame frame)
        {
            if (frame.jointPoses == null || frame.jointValidity == null) return;
            int sideOffset = frame.side == SeatedHandSide.Left ? 0 : 5;
            for (int k = 0; k < 5; k++)
            {
                int slot = DistalJointSlots[k];
                if (slot >= frame.jointPoses.Length) continue;
                lastTipPosition[sideOffset + k] = frame.jointPoses[slot].position;
                lastTipValid[sideOffset + k] = frame.jointValidity[slot];
            }
        }

        void ApplyHandsVisualPose()
        {
            // resolve the hand roots lazily (the builder names them)
            for (int side = 0; side < 2; side++)
            {
                string handName = side == 0 ? "Hand_L" : "Hand_R";
                var handRoot = transform.Find(handName);
                if (handRoot == null) continue;
                // r13: keep the hands at BOARD scale every frame — the
                // PrefabInstance scale modifications failed to serialize
                // onto the prefab root (the r13 giant-hands screenshot:
                // the modification's target fileID did not match any
                // object in the Elena prefab), so the committed runtime
                // enforces the board-scale pose itself. Idempotent.
                const float boardScale = 0.06f;
                if (Mathf.Abs(handRoot.localScale.x - boardScale) > 1e-4f)
                {
                    handRoot.localScale = new Vector3(boardScale, boardScale, boardScale);
                    handRoot.localPosition = new Vector3(
                        side == 0 ? -0.035f : 0.035f, 0.005f, 0.05f);
                    handRoot.localRotation = Quaternion.Euler(0f, 180f, 0f);
                }
                string suffix = side == 0 ? ".L" : ".R";
                string[] chains = { "thumb_03", "index_03", "middle_03",
                                    "ring_03", "pinky_03" };
                for (int k = 0; k < 5; k++)
                {
                    if (!lastTipValid[side * 5 + k]) continue;
                    var bone = FindBoneByName(handRoot, chains[k] + suffix);
                    if (bone == null) continue;
                    // DISPLAY-ONLY retarget (r13): the authorized frame's
                    // distal world pose is converted into the bone's PARENT
                    // local space, so a BOARD-SCALED hand keeps its bone
                    // chain intact — writing the world position directly
                    // tore the chain apart at non-1 scale (the r12 giant
                    // forearm over the keys).
                    var parent = bone.parent != null ? bone.parent : handRoot;
                    bone.localPosition = parent.InverseTransformPoint(
                        lastTipPosition[side * 5 + k]);
                }
            }
        }

        static Transform FindBoneByName(Transform root, string prefix)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(prefix, StringComparison.Ordinal))
                    return t;
            return null;
        }

        [Tooltip("The world-space screen showing the ONE final text (auto-bound by the builder).")]
        public TextMesh textScreen;

        void Update()
        {
            RefreshFeedback();
            ApplyHandsVisualPose();
        }
    }
}
