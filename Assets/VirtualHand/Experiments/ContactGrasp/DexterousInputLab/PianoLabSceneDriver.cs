using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    /// <summary>
    /// Scene-owned piano presentation and audio layer. It receives the same
    /// Host event batch already drained by HostContactBatchRouter; it never
    /// reads or drains the Host queue itself.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Dexterous Input Piano")]
    [DisallowMultipleComponent]
    public sealed class PianoLabSceneDriver : MonoBehaviour
    {
        [Tooltip("Children named Key_<note>_<objectId>.")]
        public Transform keysRoot;
        [Range(0f, 0.2f)] public float synthesizedGain = 0.035f;
        public bool audioFeedback = true;

        [Serializable]
        private struct RawEvent
        {
            public string Kind;
            public string Hand;
            public string Finger;
            public int ObjectId;
            public ulong Sequence;
            public double Time;
            public string TruthSource;
            public string CancelReason;
            public Vector3 Point;
            public bool HasFrameContext;
            public double FrameTimestamp;
            public long Epoch;
            public long Revision;
            public string InputSource;
            public string PoseControlSource;
            public bool IsMeasured;
            public bool AssistanceActive;
        }

        private VirtualPianoLabDriver _runtime;
        private readonly Dictionary<int, Renderer> _keyRenderers = new Dictionary<int, Renderer>();
        private readonly Dictionary<int, string> _keyMap = new Dictionary<int, string>();
        private readonly Dictionary<string, AudioSource> _voices = new Dictionary<string, AudioSource>();
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        private readonly List<RawEvent> _rawEvents = new List<RawEvent>();
        private MaterialPropertyBlock _propertyBlock;
        private int _batchesConsumed;

        public PianoContactPlayer Player => _runtime?.Player;
        public IReadOnlyDictionary<int, string> KeyMap => _keyMap;
        public int BatchesConsumed => _batchesConsumed;
        public int RawEventCount => _rawEvents.Count;

        private void Awake() => Initialize();

        public void Initialize()
        {
            _keyMap.Clear();
            _keyRenderers.Clear();
            _rawEvents.Clear();
            _batchesConsumed = 0;
            _propertyBlock = new MaterialPropertyBlock();
            Transform root = keysRoot != null ? keysRoot : transform;
            foreach (Transform key in root)
            {
                string[] parts = key.name.Split('_');
                if (parts.Length != 3 || parts[0] != "Key" ||
                    !int.TryParse(parts[2], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out int objectId))
                    continue;
                _keyMap[objectId] = parts[1];
                Renderer renderer = key.GetComponentInChildren<Renderer>();
                if (renderer != null) _keyRenderers[objectId] = renderer;
            }
            if (_keyMap.Count == 0)
                foreach (KeyValuePair<int, string> entry in VirtualPianoLabDriver.DefaultKeyMap())
                    _keyMap.Add(entry.Key, entry.Value);
            _runtime = new VirtualPianoLabDriver(_keyMap, acceptsInferredContacts: true);
            RefreshKeyFeedback();
        }

        /// <summary>Consumes only events whose object ids belong to this piano.</summary>
        public int ConsumeAuthorizedBatch(IReadOnlyList<FingerContactEvent> events)
        {
            return ConsumeAuthorizedBatch(events, null);
        }

        public int ConsumeAuthorizedBatch(IReadOnlyList<FingerContactEvent> events,
            IReadOnlyList<FingertipEventContext> contexts)
        {
            if (events == null || _runtime == null) return 0;
            var pianoEvents = new List<FingerContactEvent>(events.Count);
            for (int i = 0; i < events.Count; i++)
            {
                FingerContactEvent e = events[i];
                if (!_keyMap.ContainsKey(e.ObjectId)) continue;
                _rawEvents.Add(new RawEvent
                {
                    Kind = Enum.IsDefined(typeof(FingerContactEventType), e.Type)
                        ? e.Type.ToString() : "InvalidEnum",
                    Hand = Enum.IsDefined(typeof(FingerContactHand), e.Hand)
                        ? e.Hand.ToString() : "InvalidEnum",
                    Finger = Enum.IsDefined(typeof(FingerContactFinger), e.Finger)
                        ? e.Finger.ToString() : "InvalidEnum",
                    ObjectId = e.ObjectId,
                    Sequence = e.Sequence,
                    Time = e.Time,
                    TruthSource = Enum.IsDefined(typeof(FingerContactTruthSource), e.TruthSource)
                        ? e.TruthSource.ToString() : "InvalidEnum",
                    CancelReason = Enum.IsDefined(typeof(FingerContactCancelReason), e.CancelReason)
                        ? e.CancelReason.ToString() : "InvalidEnum",
                    Point = e.Point,
                    HasFrameContext = contexts != null && i < contexts.Count && contexts[i].HasFrameContext,
                    FrameTimestamp = contexts != null && i < contexts.Count ? contexts[i].Timestamp : 0d,
                    Epoch = contexts != null && i < contexts.Count ? contexts[i].Epoch : 0,
                    Revision = contexts != null && i < contexts.Count ? contexts[i].Revision : 0,
                    InputSource = contexts != null && i < contexts.Count ? contexts[i].InputSource : null,
                    PoseControlSource = contexts != null && i < contexts.Count ? contexts[i].PoseControlSource : null,
                    IsMeasured = contexts != null && i < contexts.Count && contexts[i].IsMeasured,
                    AssistanceActive = contexts != null && i < contexts.Count && contexts[i].AssistanceActive,
                });
                pianoEvents.Add(e);
            }

            int before = _runtime.Player.OnsetCount;
            if (contexts != null && contexts.Count == events.Count)
            {
                var pianoContexts = new List<FingertipEventContext>(pianoEvents.Count);
                for (int i = 0; i < events.Count; i++)
                    if (_keyMap.ContainsKey(events[i].ObjectId)) pianoContexts.Add(contexts[i]);
                _runtime.ConsumeAuthorizedEvents(pianoEvents, pianoContexts);
            }
            else _runtime.ConsumeAuthorizedEvents(pianoEvents);
            _batchesConsumed++;
            RefreshKeyFeedback();
            return _runtime.Player.OnsetCount - before;
        }

        private void RefreshKeyFeedback()
        {
            foreach (KeyValuePair<int, Renderer> entry in _keyRenderers)
            {
                if (entry.Value == null || !_keyMap.TryGetValue(entry.Key, out string note)) continue;
                bool active = _runtime != null && _runtime.Player.IsNoteActive(note);
                _propertyBlock.Clear();
                _propertyBlock.SetColor("_Color", active
                    ? new Color(0.12f, 0.9f, 0.98f)
                    : note.Contains("#") ? new Color(0.13f, 0.15f, 0.18f)
                    : new Color(0.83f, 0.84f, 0.87f));
                entry.Value.SetPropertyBlock(_propertyBlock);
                RefreshVoice(note, active);
            }
        }

        private void RefreshVoice(string note, bool active)
        {
            if (!audioFeedback) active = false;
            if (!_voices.TryGetValue(note, out AudioSource voice) && active)
            {
                var voiceObject = new GameObject("PianoVoice_" + note.Replace("#", "Sharp"));
                voiceObject.transform.SetParent(transform, false);
                voice = voiceObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.loop = true;
                voice.spatialBlend = 0f;
                voice.volume = synthesizedGain;
                voice.clip = CreateTone(note);
                _voices.Add(note, voice);
            }
            if (voice == null) return;
            voice.volume = synthesizedGain;
            if (active && !voice.isPlaying) voice.Play();
            else if (!active && voice.isPlaying) voice.Stop();
        }

        private AudioClip CreateTone(string note)
        {
            if (_clips.TryGetValue(note, out AudioClip cached)) return cached;
            const int sampleRate = 44100;
            double frequency = FrequencyOf(note);
            int cycles = Mathf.Max(1, Mathf.RoundToInt((float)frequency));
            int samples = Mathf.Max(512, Mathf.RoundToInt(sampleRate * cycles / (float)frequency));
            var data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                double phase = 2.0 * Math.PI * cycles * i / samples;
                data[i] = (float)(Math.Sin(phase) * 0.45);
            }
            AudioClip clip = AudioClip.Create("DexterousPiano_" + note, samples, 1,
                sampleRate, false);
            clip.SetData(data, 0);
            _clips[note] = clip;
            return clip;
        }

        private static double FrequencyOf(string note)
        {
            if (string.IsNullOrEmpty(note)) return 440d;
            int pitchLength = note.Length > 1 && note[1] == '#' ? 2 : 1;
            if (note.Length <= pitchLength) return 440d;
            string pitch = note.Substring(0, pitchLength);
            if (!int.TryParse(note.Substring(pitchLength), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int octave)) return 440d;
            int semitone;
            switch (pitch)
            {
                case "C": semitone = 0; break; case "C#": semitone = 1; break;
                case "D": semitone = 2; break; case "D#": semitone = 3; break;
                case "E": semitone = 4; break; case "F": semitone = 5; break;
                case "F#": semitone = 6; break; case "G": semitone = 7; break;
                case "G#": semitone = 8; break; case "A": semitone = 9; break;
                case "A#": semitone = 10; break; case "B": semitone = 11; break;
                default: return 440d;
            }
            int midi = (octave + 1) * 12 + semitone;
            return 440d * Math.Pow(2d, (midi - 69) / 12d);
        }

        public string ExportTrace()
        {
            string piano = _runtime != null ? _runtime.ExportTrace() : "{}";
            if (piano.EndsWith("}")) piano = piano.Substring(0, piano.Length - 1);
            var json = new StringBuilder(piano).Append(",\"batches_consumed\":")
                .Append(_batchesConsumed).Append(",\"raw_events\":[");
            for (int i = 0; i < _rawEvents.Count; i++)
            {
                RawEvent e = _rawEvents[i];
                if (i > 0) json.Append(',');
                json.Append("{\"kind\":\"").Append(Escape(e.Kind)).Append("\"")
                    .Append(",\"hand\":\"").Append(Escape(e.Hand)).Append("\"")
                    .Append(",\"finger\":\"").Append(Escape(e.Finger)).Append("\"")
                    .Append(",\"object_id\":").Append(e.ObjectId)
                    .Append(",\"seq\":").Append(e.Sequence)
                    .Append(",\"t\":").Append(VirtualPianoLabDriver.NumberOrNull(e.Time))
                    .Append(",\"truth_source\":\"").Append(Escape(e.TruthSource)).Append("\"")
                    .Append(",\"cancel_reason\":\"").Append(Escape(e.CancelReason)).Append("\"")
                    .Append(",\"point\":[")
                    .Append(VirtualPianoLabDriver.NumberOrNull(e.Point.x)).Append(',')
                    .Append(VirtualPianoLabDriver.NumberOrNull(e.Point.y)).Append(',')
                    .Append(VirtualPianoLabDriver.NumberOrNull(e.Point.z)).Append(']')
                    .Append(",\"has_frame_context\":").Append(e.HasFrameContext ? "true" : "false")
                    .Append(",\"frame_t\":").Append(e.HasFrameContext
                        ? VirtualPianoLabDriver.NumberOrNull(e.FrameTimestamp) : "null")
                    .Append(",\"epoch\":").Append(e.HasFrameContext ? e.Epoch.ToString(CultureInfo.InvariantCulture) : "null")
                    .Append(",\"revision\":").Append(e.HasFrameContext ? e.Revision.ToString(CultureInfo.InvariantCulture) : "null")
                    .Append(",\"input_source\":\"").Append(VirtualPianoLabDriver.JsonEscape(e.InputSource)).Append('"')
                    .Append(",\"pose_source\":\"").Append(VirtualPianoLabDriver.JsonEscape(e.PoseControlSource)).Append('"')
                    .Append(",\"measured\":").Append(e.IsMeasured ? "true" : "false")
                    .Append(",\"assistance_active\":").Append(e.AssistanceActive ? "true" : "false")
                    .Append('}');
            }
            return json.Append("]}").ToString();
        }

        private static string Escape(string value) => VirtualPianoLabDriver.JsonEscape(value);

        public string SummaryLine() => "batches=" + _batchesConsumed + " raw=" + _rawEvents.Count +
            " " + (_runtime != null ? _runtime.Player.SummaryLine() : "uninitialized");

        private void OnDestroy()
        {
            foreach (AudioClip clip in _clips.Values)
                if (clip != null) Destroy(clip);
        }
    }
}
