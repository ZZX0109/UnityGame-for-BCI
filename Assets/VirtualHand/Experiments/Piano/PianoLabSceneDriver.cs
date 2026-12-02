using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Experiments.Piano
{
    /// <summary>
    /// GLM-H16-102 rework r2 (hb-20261202-1613): the SCENE-OWNED piano
    /// driver. Lives in the VirtualPianoLab scene, consumes authorized
    /// FingerContactEvent batches through one explicit entry (never
    /// drains another consumer's queue), runs them through the
    /// <see cref="PianoContactPlayer"/> ledger, drives per-key VISUAL
    /// state (emissive/color flip) and optional local AUDIO feedback,
    /// and records an append-only event trace.
    ///
    /// It is a MonoBehaviour registered in the scene by the builder —
    /// not a plain class — so the piano path is executable end to end.
    /// Audio is scene software feedback only and stays independent of
    /// contact authorization.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Piano Lab Scene Driver")]
    [DisallowMultipleComponent]
    public sealed class PianoLabSceneDriver : MonoBehaviour
    {
        [Tooltip("Key root holding Key_<note>_<id> children (auto-found when null).")]
        public Transform keysRoot;

        [Tooltip("Optional audio source for the local synthesized feedback.")]
        public AudioSource audioSource;

        [Tooltip("Optional audio clips by note name.")]
        public AudioClip[] noteClips;

        private PianoContactPlayer _player;
        private readonly Dictionary<int, Renderer> _keyRenderers =
            new Dictionary<int, Renderer>();
        private readonly Dictionary<int, string> _keyMap =
            new Dictionary<int, string>();
        private readonly List<string> _trace = new List<string>();
        private int _batchesConsumed;

        /// <summary>Append-only trace of consumed batch events.</summary>
        public IReadOnlyList<string> Trace => _trace;

        /// <summary>The ledger this driver owns.</summary>
        public PianoContactPlayer Player => _player;

        private void Awake()
        {
            Initialize();
        }

        /// <summary>
        /// Builds the ledger + key map + renderer table deterministically
        /// from the key root's naming convention Key_&lt;note&gt;_&lt;id&gt;.
        /// </summary>
        public void Initialize()
        {
            _player = new PianoContactPlayer(VirtualPianoLabDriver.DefaultKeyMap());
            _keyRenderers.Clear();
            _keyMap.Clear();
            _trace.Clear();
            _batchesConsumed = 0;

            var root = keysRoot != null ? keysRoot : transform;
            foreach (Transform key in root)
            {
                var parts = key.name.Split('_');
                if (parts.Length != 3 || parts[0] != "Key") continue;
                int objectId;
                if (!int.TryParse(parts[2], out objectId)) continue;
                _keyMap[objectId] = parts[1];
                var renderer = key.GetComponent<Renderer>();
                if (renderer != null) _keyRenderers[objectId] = renderer;
            }
        }

        /// <summary>
        /// ONE explicit consumption entry for an authorized contact batch
        /// (the scene's own feed — nothing is drained from a shared host
        /// queue here). Applies the batch to the ledger, then refreshes
        /// every key's visual state and fires audio for new onsets.
        /// </summary>
        public int ConsumeAuthorizedBatch(IReadOnlyList<FingerContactEvent> events)
        {
            if (events == null) return 0;
            int before = _player.OnsetCount;
            int ledgerFrom = _player.Ledger.Count;
            _player.ConsumeAuthorizedEvents(events);
            _batchesConsumed++;

            for (int i = ledgerFrom; i < _player.Ledger.Count; i++)
            {
                var e = _player.Ledger[i];
                _trace.Add($"{e.Kind} note={e.Note} obj={e.ObjectId} " +
                           $"hand={e.Hand} finger={e.Finger} t={e.TimeSeconds:F3} " +
                           $"seq={e.Sequence} src={e.TruthSource}");
                if (e.Kind == PianoContactPlayer.TerminalKind.NoteOn)
                    PlayAudio(e.Note);
            }
            RefreshKeyVisuals();
            return _player.OnsetCount - before;
        }

        private void RefreshKeyVisuals()
        {
            foreach (var kv in _keyRenderers)
            {
                string note;
                if (!_keyMap.TryGetValue(kv.Key, out note)) continue;
                bool active = _player.IsNoteActive(note);
                var r = kv.Value;
                if (r == null) continue;
                // Material color IS the key state: pressed = bright cyan,
                // idle = dark gray. Deterministic and screenshot-comparable.
                r.sharedMaterial.color = active // EditMode-safe: no material instantiation
                    ? new Color(0.2f, 0.9f, 1f)
                    : new Color(0.15f, 0.15f, 0.17f);
            }
        }

        private void PlayAudio(string note)
        {
            if (audioSource == null || noteClips == null) return;
            foreach (var clip in noteClips)
            {
                if (clip != null && clip.name == note)
                {
                    audioSource.PlayOneShot(clip);
                    return;
                }
            }
        }

        /// <summary>Number of authorized batches consumed (denominator).</summary>
        public int BatchesConsumed { get { return _batchesConsumed; } }

        /// <summary>Recomputable per-batch summary for evidence.</summary>
        public string SummaryLine()
        {
            return $"batches={_batchesConsumed} {_player.SummaryLine()}";
        }
    }
}
