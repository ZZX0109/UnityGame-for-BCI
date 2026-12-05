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
        /// FingertipFrameIngress + this bridge, all serialized. Runtime-
        /// assembly code guarded to the editor so PlayMode tests exercise
        /// the exact scene path (spec: no manual open).
        /// </summary>
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/ContactTextLab.unity";
        public const string LabRootName = "ContactTextLabRoot";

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

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                // r3: save THIS hierarchy to LabScenePath explicitly —
                // never the caller's active scene to its own path.
                var built = root.scene; // the scene that hosts the lab root
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(built);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(
                    built, LabScenePath);
            }
#endif
            return root;
        }
#endif

        /// <summary>Clears the trace (the text belongs to the ingress).</summary>
        public void ResetTrace() => trace.Clear();
    }
}
