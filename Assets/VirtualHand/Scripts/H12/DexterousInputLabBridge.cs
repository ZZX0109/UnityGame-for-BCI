using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Experiments.DexterousInputLab
{
    public enum KeyboardTouchMode
    {
        FreeTouch = 0,
        StandardTouchTyping = 1,
    }

    public enum KeyboardTargetKind
    {
        Letter = 0,
        Space = 1,
        Function = 2,
        Digit = 3,
    }

    [Serializable]
    public struct KeyboardTargetDescriptor
    {
        public int ObjectId;
        public string Label;
        public KeyboardTargetKind Kind;
        public char Letter;
        public FunctionKey Function;
    }

    [Serializable]
    public struct FingertipEventContext
    {
        public bool HasFrameContext;
        public double Timestamp;
        public long Epoch;
        public long Revision;
        public string InputSource;
        public string PoseControlSource;
        public bool IsMeasured;
        public bool AssistanceActive;
        public bool SourceChanged;
    }

    /// <summary>One Host-event outcome for input and trial-data export.</summary>
    [Serializable]
    public struct FingertipTextEvent
    {
        public long EpisodeId;
        public ulong HostSequence;
        public FingertipIdentity Tip;
        public int ObjectId;
        public string Target;
        public string Kind;
        public char DeclaredKey;
        public char Key;
        public Vector3 ContactPoint;
        public double Timestamp;
        public double DurationSeconds;
        public string TouchMode;
        public string InputSource;
        public string PoseControlSource;
        public string TruthSource;
        public bool HasFrameContext;
        public long Epoch;
        public long Revision;
        public bool IsMeasured;
        public bool AssistanceActive;
        public bool Accepted;
        public bool Applied;
        public string RefusalReason;
        public string TextBefore;
        public string TextAfter;
    }

    /// <summary>
    /// The only keyboard-to-text consumer in DexterousInputLab. It consumes
    /// Host Down/Held/Up/Cancel decisions, keeps one active episode per actual
    /// fingertip, and shares one KeyboardTextBuffer with the H12-103 function
    /// layer. It never segments a contact frame.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DexterousInputLabBridge : MonoBehaviour
    {
        public FingertipFrameIngress frameIngress;
        public Transform board;
        [Min(0.001f)] public float letterLayoutScale = 1f;
        public Vector2 letterLayoutPivot;
        public bool reverseLetterRows;
        public double holdSeconds = GLMH12103Runtime.DefaultHoldSeconds;
        public double repeatSeconds = GLMH12103Runtime.DefaultRepeatSeconds;

        private sealed class ActiveEpisode
        {
            public long Id;
            public int ObjectId;
            public KeyboardTargetDescriptor Target;
            public double DownTime;
        }

        private readonly Dictionary<int, ActiveEpisode> activeByActor =
            new Dictionary<int, ActiveEpisode>();
        private readonly List<FingertipTextEvent> trace =
            new List<FingertipTextEvent>();
        private KeyboardTextBuffer sharedText;
        private FingertipKeyboardIngress letters;
        private GLMH12103Runtime functions;
        private int refusedCount;
        private int acceptedDownCount;
        private string lastRefusal = string.Empty;
        private KeyboardTouchMode touchMode = KeyboardTouchMode.FreeTouch;

        private void Awake()
        {
            EnsureRuntime();
        }

        private void EnsureRuntime()
        {
            if (frameIngress == null)
                frameIngress = GetComponent<FingertipFrameIngress>();
            if (frameIngress == null)
                frameIngress = gameObject.AddComponent<FingertipFrameIngress>();
            if (board != null)
                frameIngress.board = board;
            if (sharedText != null)
                return;
            sharedText = new KeyboardTextBuffer();
            letters = new FingertipKeyboardIngress(sharedText);
            functions = new GLMH12103Runtime(sharedText);
        }

        public string Text
        {
            get { EnsureRuntime(); return sharedText.Text; }
        }

        public IReadOnlyList<FingertipTextEvent> Trace => trace;
        public KeyboardTouchMode TouchMode => touchMode;
        public bool SetTouchMode(KeyboardTouchMode mode)
        {
            if (!Enum.IsDefined(typeof(KeyboardTouchMode), mode)) return false;
            touchMode = mode;
            return true;
        }
        public IReadOnlyList<FunctionKeyEvent> FunctionEvents
        {
            get { EnsureRuntime(); return functions.Events; }
        }
        public int RefusedCount => refusedCount;
        public int AcceptedDownCount => acceptedDownCount;
        public string LastRefusal => lastRefusal;
        public bool IsShiftHeld { get { EnsureRuntime(); return functions.IsShiftHeld; } }
        public int ActiveEpisodeCount => activeByActor.Count;
        public const string IntegratedLabScenePath =
            "Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity";

        /// <summary>
        /// Enables the Host's existing deterministic replay contact gate only
        /// for this saved lab scene and the exact active, non-measured replay
        /// source supplied by its scene driver. Replay events remain software
        /// input; this does not grant device or external-truth authority.
        /// </summary>
        public bool ConfigureSoftwareReplayContactAuthority(VirtualHandHost host,
            XRHandsPoseProvider provider, ITrackedJointEpochSource replaySource,
            bool authorized, out string refusal)
        {
            refusal = string.Empty;
            if (host == null)
            {
                refusal = "host_unavailable";
                return false;
            }

            if (!authorized)
            {
                host.AuthorizeDeterministicReplayContacts(false);
                return true;
            }

            if (host.gameObject.scene.path != IntegratedLabScenePath ||
                provider == null || replaySource == null ||
                !provider.isActiveAndEnabled || !replaySource.IsRunning ||
                provider.AttachedSourceIsMeasured ||
                !ReferenceEquals(provider.AttachedSource, replaySource) ||
                !string.Equals(provider.SourceCategory, "replay", StringComparison.Ordinal) ||
                !string.Equals(replaySource.InputSource, "replay", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(replaySource.TrackingOriginId) ||
                double.IsNaN(replaySource.Timestamp) || double.IsInfinity(replaySource.Timestamp) ||
                replaySource.GetSourceEpoch(SeatedHandSide.Left) < 0 ||
                replaySource.GetSourceEpoch(SeatedHandSide.Right) < 0)
            {
                host.AuthorizeDeterministicReplayContacts(false);
                refusal = "software_replay_source_not_current_or_lab_scene";
                return false;
            }

            host.AuthorizeDeterministicReplayContacts(true);
            return true;
        }

        public int CandidateCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < trace.Count; i++)
                    if (trace[i].Kind == "ContactCandidate") count++;
                return count;
            }
        }

        /// <summary>
        /// Consumes one already-drained Host event. Unknown targets are
        /// ignored by the caller so the same Host batch can be routed to piano.
        /// </summary>
        public void ConsumeHostEvent(in FingerContactEvent contact,
            in KeyboardTargetDescriptor target, in FingertipEventContext context)
        {
            EnsureRuntime();
            if (board != null)
                frameIngress.board = board;

            if (!frameIngress.TryMapHostEvent(contact, out FingertipIdentity tip,
                    out long eventEpisode, out Vector3 boardPoint, out string mapRefusal))
            {
                AddTrace(contact, default, 0, target, "Rejected", false, false,
                    mapRefusal, null, null, context);
                return;
            }

            int actor = tip.ChannelId;
            switch (contact.Type)
            {
                case FingerContactEventType.Contact:
                    AddTrace(contact, tip, eventEpisode, target, "ContactCandidate",
                        false, false, "host_fsm_debounce_pending", null, null, context);
                    return;

                case FingerContactEventType.Down:
                    ConsumeDown(contact, tip, eventEpisode, boardPoint, target, context);
                    return;

                case FingerContactEventType.Held:
                    if (!activeByActor.TryGetValue(actor, out ActiveEpisode held) ||
                        held.ObjectId != contact.ObjectId)
                    {
                        AddTrace(contact, tip, eventEpisode, target, "Rejected",
                            false, false, "held_without_matching_episode", null, null, context);
                        return;
                    }
                    AddTrace(contact, tip, held.Id, held.Target, "Held",
                        true, false, string.Empty, null, null, context);
                    return;

                case FingerContactEventType.Up:
                case FingerContactEventType.Cancel:
                    ConsumeTerminal(contact, tip, target, context);
                    return;

                default:
                    AddTrace(contact, tip, eventEpisode, target, "Rejected",
                        false, false, "unsupported_event_type", null, null, context);
                    return;
            }
        }

        private void ConsumeDown(in FingerContactEvent contact, FingertipIdentity tip,
            long episodeId, Vector3 boardPoint, in KeyboardTargetDescriptor target,
            in FingertipEventContext context)
        {
            if (!Enum.IsDefined(typeof(KeyboardTargetKind), target.Kind))
            {
                AddTrace(contact, tip, episodeId, target, "Rejected", false, false,
                    "invalid_keyboard_target_kind", null, null, context);
                return;
            }
            if (target.ObjectId != contact.ObjectId || target.ObjectId <= 0)
            {
                AddTrace(contact, tip, episodeId, target, "Rejected", false, false,
                    "target_identity_mismatch", null, null, context);
                return;
            }
            if (activeByActor.ContainsKey(tip.ChannelId))
            {
                AddTrace(contact, tip, episodeId, target, "Rejected", false, false,
                    "actor_already_has_live_episode", null, null, context);
                return;
            }
            if (touchMode == KeyboardTouchMode.StandardTouchTyping &&
                !TryGetStandardTouchRefusal(target, tip, out string touchRefusal))
            {
                AddTrace(contact, tip, episodeId, target, "Rejected", false, false,
                    touchRefusal, null, null, context);
                return;
            }

            string before = sharedText.Text;
            bool accepted = false;
            char declared = '\0';
            char output = '\0';
            string refusal = string.Empty;

            switch (target.Kind)
            {
                case KeyboardTargetKind.Letter:
                    declared = char.ToUpperInvariant(target.Letter);
                    if (declared < 'A' || declared > 'Z')
                    {
                        refusal = "invalid_letter_target";
                        break;
                    }
                    output = functions.ApplyChord(declared);
                    if (touchMode == KeyboardTouchMode.StandardTouchTyping &&
                        char.IsUpper(output) && !HasOppositePinkyShiftHeld(tip))
                    {
                        refusal = "standard_touch_shift_must_be_opposite_hand_pinky";
                        break;
                    }
                    accepted = letters.HandleContactDown(episodeId, tip,
                        declared, output, CanonicalLetterPoint(boardPoint));
                    if (!accepted) refusal = "letter_ingress_refused";
                    break;

                case KeyboardTargetKind.Digit:
                    if (target.Label?.Length == 1)
                    {
                        declared = output = target.Label[0];
                        accepted = sharedText.AppendDigit(output);
                    }
                    if (!accepted) refusal = "invalid_digit_target";
                    break;

                case KeyboardTargetKind.Space:
                    declared = output = ' ';
                    accepted = functions.Down(episodeId, FunctionKey.Space,
                        tip.ChannelId, contact.Time);
                    if (!accepted) refusal = "space_function_runtime_refused";
                    break;

                case KeyboardTargetKind.Function:
                    if (!Enum.IsDefined(typeof(FunctionKey), target.Function))
                    {
                        refusal = "invalid_function_key";
                        break;
                    }
                    accepted = functions.Down(episodeId, target.Function,
                        tip.ChannelId, contact.Time);
                    if (!accepted)
                    {
                        refusal = "function_key_runtime_refused";
                        break;
                    }
                    if (target.Function == FunctionKey.Enter)
                        sharedText.AppendLineBreak();
                    break;
            }

            if (!accepted)
            {
                AddTrace(contact, tip, episodeId, target, "Rejected", false, false,
                    refusal.Length == 0 ? "input_refused" : refusal,
                    before, sharedText.Text, context, declared, output);
                return;
            }

            activeByActor[tip.ChannelId] = new ActiveEpisode
            {
                Id = episodeId,
                ObjectId = target.ObjectId,
                Target = target,
                DownTime = contact.Time,
            };
            acceptedDownCount++;
            AddTrace(contact, tip, episodeId, target, "Down", true, true,
                string.Empty, before, sharedText.Text, context, declared, output);
        }

        private Vector3 CanonicalLetterPoint(Vector3 point)
        {
            if (letterLayoutScale == 1f && !reverseLetterRows) return point;
            // Scene keys face the operator. Translate the planar point back to the frozen text grid.
            Vector2 offset = new Vector2(point.x, point.y) - letterLayoutPivot;
            if (reverseLetterRows) offset.y = -offset.y;
            Vector2 uv = letterLayoutPivot + offset / letterLayoutScale;
            return new Vector3(uv.x, uv.y, point.z);
        }

        private static bool TryGetStandardTouchRefusal(in KeyboardTargetDescriptor target,
            FingertipIdentity tip, out string refusal)
        {
            refusal = string.Empty;
            if (target.Kind == KeyboardTargetKind.Space)
            {
                if (tip.IsThumb) return true;
                refusal = "standard_touch_wrong_finger_expected_thumb_got_" + tip;
                return false;
            }

            if (target.Kind == KeyboardTargetKind.Letter)
            {
                char letter = char.ToUpperInvariant(target.Letter);
                if (letter < 'A' || letter > 'Z') return true;
                KeyboardLab.Finger expected = KeyboardLab.FingerFor(letter);
                if (!tip.IsThumb && tip.LetterFinger == expected) return true;
                refusal = "standard_touch_wrong_finger_expected_" + expected + "_got_" + tip;
                return false;
            }

            if (target.Kind != KeyboardTargetKind.Function ||
                !Enum.IsDefined(typeof(FunctionKey), target.Function))
                return true;

            if (target.Function == FunctionKey.Shift && tip.Finger == FingertipIdentity.Kind.Pinky)
                return true;
            if ((target.Function == FunctionKey.Backspace || target.Function == FunctionKey.Enter) &&
                tip.Side == FingertipIdentity.HandSide.Right &&
                tip.Finger == FingertipIdentity.Kind.Pinky)
                return true;

            if (target.Function == FunctionKey.Shift)
                refusal = "standard_touch_wrong_finger_expected_pinky_for_shift_got_" + tip;
            else if (target.Function == FunctionKey.Backspace || target.Function == FunctionKey.Enter)
                refusal = "standard_touch_wrong_finger_expected_RightPinky_for_" +
                    target.Function + "_got_" + tip;
            return refusal.Length == 0;
        }

        private bool HasOppositePinkyShiftHeld(FingertipIdentity letterTip)
        {
            foreach (KeyValuePair<int, ActiveEpisode> entry in activeByActor)
            {
                ActiveEpisode active = entry.Value;
                if (active == null || active.Target.Kind != KeyboardTargetKind.Function ||
                    active.Target.Function != FunctionKey.Shift)
                    continue;
                FingertipIdentity shiftTip = FingertipIdentity.FromChannel(entry.Key);
                if (shiftTip.Finger == FingertipIdentity.Kind.Pinky &&
                    shiftTip.Side != letterTip.Side)
                    return true;
            }
            return false;
        }

        private void ConsumeTerminal(in FingerContactEvent contact, FingertipIdentity tip,
            in KeyboardTargetDescriptor target, in FingertipEventContext context)
        {
            if (!activeByActor.TryGetValue(tip.ChannelId, out ActiveEpisode active) ||
                active.ObjectId != contact.ObjectId ||
                active.Target.Kind != target.Kind)
            {
                AddTrace(contact, tip, 0, target, "Rejected", false, false,
                    "terminal_without_matching_episode", null, null, context);
                return;
            }

            bool cancelled = contact.Type == FingerContactEventType.Cancel;
            string before = sharedText.Text;
            bool closed;
            if (active.Target.Kind == KeyboardTargetKind.Letter)
            {
                closed = letters.HandleContactUp(active.Id, tip, cancelled);
            }
            else if (active.Target.Kind == KeyboardTargetKind.Digit)
            {
                closed = true;
            }
            else
            {
                if (cancelled)
                {
                    CancelReason reason = contact.CancelReason ==
                        FingerContactCancelReason.ObjectSwitch
                        ? CancelReason.TargetSwitch
                        : context.SourceChanged ? CancelReason.SourceSwitch
                        : CancelReason.TrackingLoss;
                    closed = functions.Cancel(tip.ChannelId, reason, contact.Time);
                }
                else
                {
                    closed = functions.Up(active.Id, active.Target.Function,
                        tip.ChannelId, contact.Time);
                }
            }

            if (!closed)
            {
                AddTrace(contact, tip, active.Id, active.Target, "Rejected",
                    false, false, "terminal_refused", before, sharedText.Text, context);
                return;
            }
            activeByActor.Remove(tip.ChannelId);
            AddTrace(contact, tip, active.Id, active.Target,
                cancelled ? "Cancel" : "Up", true, false, string.Empty,
                before, sharedText.Text, context, duration:
                    Math.Max(0d, contact.Time - active.DownTime));
        }

        /// <summary>Advances H12-103 long-press and configured repeat behavior.</summary>
        public int TickFunctionKeys(double nowSeconds, in FingertipEventContext context)
        {
            EnsureRuntime();
            if (IsFinite(holdSeconds) && holdSeconds > 0d)
                functions.HoldSeconds = holdSeconds;
            if (IsFinite(repeatSeconds) && repeatSeconds > 0d)
                functions.RepeatSeconds = repeatSeconds;

            int beforeCount = functions.Events.Count;
            int fired = functions.Tick(nowSeconds);
            if (fired <= 0)
                return 0;
            var events = functions.Events;
            for (int i = beforeCount; i < events.Count; i++)
            {
                FunctionKeyEvent functionEvent = events[i];
                if (functionEvent.Kind != FunctionKeyEventKind.LongPressFired &&
                    functionEvent.Kind != FunctionKeyEventKind.AutoRepeat)
                    continue;
                FingertipIdentity tip = FingertipIdentity.FromChannel(
                    functionEvent.ActorChannel);
                string before = functionEvent.TextBefore;
                string after = functionEvent.TextAfter;
                trace.Add(new FingertipTextEvent
                {
                    EpisodeId = functionEvent.EpisodeId,
                    Tip = tip,
                    TouchMode = touchMode.ToString(),
                    ObjectId = FindObjectId(functionEvent.ActorChannel),
                    Target = functionEvent.Key.ToString(),
                    Kind = functionEvent.Key + ":" + functionEvent.Kind,
                    DeclaredKey = functionEvent.OriginalKey,
                    Key = functionEvent.Character,
                    Timestamp = functionEvent.TimeSeconds,
                    InputSource = Safe(context.InputSource),
                    PoseControlSource = Safe(context.PoseControlSource),
                    TruthSource = "software_runtime_repeat",
                    HasFrameContext = context.HasFrameContext,
                    Epoch = context.Epoch,
                    Revision = context.Revision,
                    IsMeasured = context.IsMeasured,
                    AssistanceActive = context.AssistanceActive,
                    Accepted = true,
                    Applied = true,
                    TextBefore = before,
                    TextAfter = after,
                });
            }
            return fired;
        }

        private int FindObjectId(int actorChannel)
        {
            return activeByActor.TryGetValue(actorChannel, out ActiveEpisode active)
                ? active.ObjectId : 0;
        }

        private void AddTrace(in FingerContactEvent contact, FingertipIdentity tip,
            long episodeId, in KeyboardTargetDescriptor target, string kind,
            bool accepted, bool applied, string refusal, string before, string after,
            in FingertipEventContext context, char declared = '\0', char output = '\0',
            double duration = 0d)
        {
            if (!accepted && refusal != "host_fsm_debounce_pending")
            {
                refusedCount++;
                lastRefusal = refusal ?? string.Empty;
            }
            trace.Add(new FingertipTextEvent
            {
                EpisodeId = episodeId,
                HostSequence = contact.Sequence,
                Tip = tip,
                ObjectId = contact.ObjectId,
                Target = string.IsNullOrEmpty(target.Label)
                    ? target.Kind.ToString() : target.Label,
                Kind = kind,
                ContactPoint = contact.Point,
                DeclaredKey = declared,
                Key = output,
                Timestamp = contact.Time,
                DurationSeconds = duration,
                TouchMode = (target.Kind == KeyboardTargetKind.Digit ? KeyboardTouchMode.FreeTouch : touchMode).ToString(),
                InputSource = Safe(context.InputSource),
                PoseControlSource = Safe(context.PoseControlSource),
                TruthSource = contact.TruthSource.ToString(),
                HasFrameContext = context.HasFrameContext,
                Epoch = context.Epoch,
                Revision = context.Revision,
                IsMeasured = context.IsMeasured,
                AssistanceActive = context.AssistanceActive,
                Accepted = accepted,
                Applied = applied,
                RefusalReason = refusal ?? string.Empty,
                TextBefore = before,
                TextAfter = after,
            });
        }

        public void ResetSession()
        {
            EnsureRuntime();
            activeByActor.Clear();
            trace.Clear();
            refusedCount = 0;
            acceptedDownCount = 0;
            lastRefusal = string.Empty;
            letters.ResetSession();
            functions.Reset();
            frameIngress.ResetSession();
        }

        /// <summary>
        /// Full trace export. CER and WPM remain null until their required
        /// denominators exist; no simulation metric is labelled as clinical.
        /// </summary>
        public string ExportTrace(string referenceText, string finalText, double elapsedSeconds,
            bool metricsApplicable = true, KeyboardTouchMode? touchModeOverride = null)
        {
            EnsureRuntime();
            bool referenceProvided = referenceText != null;
            referenceText = referenceText ?? string.Empty;
            finalText = finalText ?? sharedText.Text;
            bool hasReference = metricsApplicable && referenceText.Length > 0;
            bool hasElapsed = metricsApplicable && IsFinite(elapsedSeconds) && elapsedSeconds > 0d;
            int cerEditDistance = hasReference
                ? EditDistance(referenceText, finalText)
                : 0;
            double cer = hasReference
                ? (double)cerEditDistance / referenceText.Length
                : double.NaN;
            double wpm = hasElapsed ? finalText.Length * 12d / elapsedSeconds : double.NaN;
            int keyActivationCount = 0;
            for (int i = 0; i < trace.Count; i++)
            {
                FingertipTextEvent item = trace[i];
                if (!item.Accepted || !item.Applied) continue;

                // Every accepted Down is a virtual key activation. Backspace's
                // first long-press firing and later AutoRepeat events each
                // apply another deletion and count as repeated activations.
                if (item.Kind == "Down" ||
                    item.Kind == "Backspace:LongPressFired" ||
                    item.Kind.EndsWith(":AutoRepeat", StringComparison.Ordinal))
                    keyActivationCount++;
            }
            bool hasCommittedCharacters = finalText.Length > 0;
            double kspc = hasCommittedCharacters
                ? (double)keyActivationCount / finalText.Length
                : double.NaN;
            string cerStatus = !metricsApplicable ? "not_applicable_mode" : hasReference ? "available" :
                referenceProvided ? "unavailable_empty_reference" : "unavailable_missing_reference";
            string wpmStatus = !metricsApplicable ? "not_applicable_mode" : hasElapsed ? "available" :
                IsFinite(elapsedSeconds) ? "unavailable_nonpositive_clock" : "unavailable_invalid_clock";
            string kspcStatus = hasCommittedCharacters
                ? "available" : "unavailable_zero_committed_characters";

            var downsByActor = new int[FingertipIdentity.Count];
            var downsByFrame = new Dictionary<string, int>();
            int active = 0;
            int maxActive = 0;
            for (int i = 0; i < trace.Count; i++)
            {
                FingertipTextEvent item = trace[i];
                if (item.Kind == "Down" && item.Applied)
                {
                    int channel = item.Tip.ChannelId;
                    if ((uint)channel < FingertipIdentity.Count) downsByActor[channel]++;
                    active++;
                    maxActive = Math.Max(maxActive, active);
                    if (item.HasFrameContext)
                    {
                        string frameKey = item.Epoch.ToString(CultureInfo.InvariantCulture) + ":" +
                            item.Revision.ToString(CultureInfo.InvariantCulture);
                        downsByFrame.TryGetValue(frameKey, out int count);
                        downsByFrame[frameKey] = count + 1;
                    }
                }
                else if ((item.Kind == "Up" || item.Kind == "Cancel") && item.Accepted)
                    active = Math.Max(0, active - 1);
            }
            int concurrentFrames = 0;
            foreach (int count in downsByFrame.Values)
                if (count > 1) concurrentFrames++;

            var json = new StringBuilder(4096);
            json.Append("{\"schema\":\"neuralife.dexterous-input/1\"")
                .Append(",\"metrics_applicable\":").Append(metricsApplicable ? "true" : "false")
                .Append(",\"touch_mode\":\"").Append(touchModeOverride ?? touchMode).Append("\"")
                .Append(",\"reference_text\":\"").Append(JsonEscape(referenceText)).Append("\"")
                .Append(",\"final_text\":\"").Append(JsonEscape(finalText)).Append("\"")
                .Append(",\"elapsed_seconds\":").Append(NumberOrNull(elapsedSeconds))
                .Append(",\"committed_character_count\":").Append(finalText.Length)
                .Append(",\"cer\":").Append(hasReference ? NumberOrNull(cer) : "null")
                .Append(",\"cer_status\":\"").Append(cerStatus).Append("\"")
                .Append(",\"cer_numerator_edit_distance\":").Append(hasReference ? cerEditDistance.ToString(CultureInfo.InvariantCulture) : "null")
                .Append(",\"cer_denominator_reference_characters\":").Append(hasReference ? referenceText.Length.ToString(CultureInfo.InvariantCulture) : "null")
                .Append(",\"wpm\":").Append(hasElapsed ? NumberOrNull(wpm) : "null")
                .Append(",\"wpm_status\":\"").Append(wpmStatus).Append("\"")
                .Append(",\"wpm_numerator_committed_characters\":").Append(finalText.Length)
                .Append(",\"wpm_denominator_elapsed_seconds\":").Append(hasElapsed ? NumberOrNull(elapsedSeconds) : "null")
                .Append(",\"kspc\":").Append(hasCommittedCharacters ? NumberOrNull(kspc) : "null")
                .Append(",\"kspc_status\":\"").Append(kspcStatus).Append("\"")
                .Append(",\"kspc_numerator_key_activations\":").Append(keyActivationCount)
                .Append(",\"kspc_denominator_committed_characters\":").Append(finalText.Length)
                .Append(",\"error_rate\":");
            int attempts = acceptedDownCount + refusedCount;
            json.Append(attempts > 0 ? NumberOrNull((double)refusedCount / attempts) : "null")
                .Append(",\"accepted_downs\":").Append(acceptedDownCount)
                .Append(",\"refused_events\":").Append(refusedCount)
                .Append(",\"contact_candidates\":").Append(CandidateCount)
                .Append(",\"max_concurrent_episodes\":").Append(maxActive)
                .Append(",\"concurrent_input_frames\":").Append(concurrentFrames)
                .Append(",\"active_episodes_at_export\":").Append(activeByActor.Count)
                .Append(",\"per_finger_downs\":[");
            for (int i = 0; i < downsByActor.Length; i++)
            {
                if (i > 0) json.Append(',');
                json.Append("{\"actor\":").Append(i)
                    .Append(",\"identity\":\"").Append(FingertipIdentity.FromChannel(i))
                    .Append("\",\"downs\":").Append(downsByActor[i]).Append('}');
            }
            json.Append("],\"raw_input_sequence\":[");
            for (int i = 0; i < trace.Count; i++)
            {
                FingertipTextEvent e = trace[i];
                if (i > 0) json.Append(',');
                json.Append("{\"kind\":\"").Append(JsonEscape(e.Kind)).Append("\"")
                    .Append(",\"touch_mode\":\"").Append(JsonEscape(e.TouchMode)).Append("\"")
                    .Append(",\"episode_id\":").Append(e.EpisodeId)
                    .Append(",\"host_seq\":").Append(e.HostSequence)
                    .Append(",\"hand\":\"").Append(e.Tip.Side)
                    .Append("\",\"finger\":\"").Append(e.Tip.Finger)
                    .Append("\",\"object_id\":").Append(e.ObjectId)
                    .Append(",\"target\":\"").Append(JsonEscape(e.Target)).Append("\"")
                    .Append(",\"declared_key\":\"").Append(JsonEscape(e.DeclaredKey == '\0' ? "" : e.DeclaredKey.ToString())).Append("\"")
                    .Append(",\"output_key\":\"").Append(JsonEscape(e.Key == '\0' ? "" : e.Key.ToString())).Append("\"")
                    .Append(",\"point\":[")
                    .Append(NumberOrNull(e.ContactPoint.x)).Append(',')
                    .Append(NumberOrNull(e.ContactPoint.y)).Append(',')
                    .Append(NumberOrNull(e.ContactPoint.z)).Append(']')
                    .Append(",\"t\":").Append(NumberOrNull(e.Timestamp))
                    .Append(",\"duration_s\":").Append(NumberOrNull(e.DurationSeconds))
                    .Append(",\"input_source\":\"").Append(JsonEscape(e.InputSource)).Append("\"")
                    .Append(",\"pose_source\":\"").Append(JsonEscape(e.PoseControlSource)).Append("\"")
                    .Append(",\"truth_source\":\"").Append(JsonEscape(e.TruthSource)).Append("\"")
                    .Append(",\"epoch\":").Append(e.HasFrameContext ? e.Epoch.ToString(CultureInfo.InvariantCulture) : "null")
                    .Append(",\"revision\":").Append(e.HasFrameContext ? e.Revision.ToString(CultureInfo.InvariantCulture) : "null")
                    .Append(",\"measured\":").Append(e.IsMeasured ? "true" : "false")
                    .Append(",\"assistance_active\":").Append(e.AssistanceActive ? "true" : "false")
                    .Append(",\"accepted\":").Append(e.Accepted ? "true" : "false")
                    .Append(",\"applied\":").Append(e.Applied ? "true" : "false")
                    .Append(",\"refusal\":\"").Append(JsonEscape(e.RefusalReason)).Append("\"")
                    .Append(",\"text_before\":\"").Append(JsonEscape(e.TextBefore)).Append("\"")
                    .Append(",\"text_after\":\"").Append(JsonEscape(e.TextAfter)).Append("\"}");
            }
            json.Append("],\"function_events\":[");
            IReadOnlyList<FunctionKeyEvent> functionEvents = functions.Events;
            for (int i = 0; i < functionEvents.Count; i++)
            {
                FunctionKeyEvent e = functionEvents[i];
                if (i > 0) json.Append(',');
                json.Append("{\"episode_id\":").Append(e.EpisodeId)
                    .Append(",\"key\":\"").Append(e.Key).Append("\"")
                    .Append(",\"actor\":").Append(e.ActorChannel)
                    .Append(",\"kind\":\"").Append(e.Kind).Append("\"")
                    .Append(",\"t\":").Append(NumberOrNull(e.TimeSeconds))
                    .Append(",\"character\":\"").Append(JsonEscape(e.Character == '\0' ? "" : e.Character.ToString())).Append("\"")
                    .Append(",\"original_key\":\"").Append(JsonEscape(e.OriginalKey == '\0' ? "" : e.OriginalKey.ToString())).Append("\"")
                    .Append(",\"cancel_reason\":\"").Append(e.Reason).Append("\"")
                    .Append(",\"text_before\":\"").Append(JsonEscape(e.TextBefore)).Append("\"")
                    .Append(",\"text_after\":\"").Append(JsonEscape(e.TextAfter)).Append("\"}");
            }
            return json.Append("]}").ToString();
        }

        private static string Safe(string value) =>
            string.IsNullOrEmpty(value) ? "unavailable" : value;

        private static bool IsFinite(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value);

        private static string NumberOrNull(double value) => IsFinite(value)
            ? value.ToString("R", CultureInfo.InvariantCulture) : "null";

        private static string JsonEscape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var escaped = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': escaped.Append("\\\\"); break;
                    case '"': escaped.Append("\\\""); break;
                    case '\b': escaped.Append("\\b"); break;
                    case '\f': escaped.Append("\\f"); break;
                    case '\n': escaped.Append("\\n"); break;
                    case '\r': escaped.Append("\\r"); break;
                    case '\t': escaped.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            escaped.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            escaped.Append(c);
                        break;
                }
            }
            return escaped.ToString();
        }

        private static int EditDistance(string left, string right)
        {
            var previous = new int[right.Length + 1];
            var current = new int[right.Length + 1];
            for (int j = 0; j <= right.Length; j++) previous[j] = j;
            for (int i = 1; i <= left.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= right.Length; j++)
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1),
                        previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
                int[] swap = previous; previous = current; current = swap;
            }
            return previous[right.Length];
        }
    }
}
