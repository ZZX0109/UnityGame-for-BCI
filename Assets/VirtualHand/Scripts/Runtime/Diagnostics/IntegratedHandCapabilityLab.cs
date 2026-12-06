// GLM-H17-114: one runnable capability lab where the SAME authorized
// bilateral hand frame drives joint pose, confirmed contact and keyboard
// text output — without a second Host, Router or contact truth source.
//
// Orchestration contract (spec v2):
//   - the frame is consumed ONCE per frame through the existing Host/Router
//     (TryGetContactFrame); this component NEVER bypasses SetControls or
//     infers new contacts;
//   - the confirmed FingerContactEvent batch is drained EXACTLY ONCE per
//     frame (single drain point) and fanned out to the H08-103 region
//     overlay path and the status display;
//   - the keyboard text line is read from the existing KeyboardContactIngress
//     buffer and mirrored to a TextMesh, labeled with the provenance source;
//   - a source epoch change or tracking loss RESETS the display state
//     (stale frames never render as live).
//
// No clinical efficacy claim, no device claim: everything here is the
// software lab view of the accepted underlying modules.
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Diagnostics
{
    [AddComponentMenu("Neuralife/Virtual Hand/Integrated Hand Capability Lab")]
    [DisallowMultipleComponent]
    public sealed class IntegratedHandCapabilityLab : MonoBehaviour
    {
        [Tooltip("The ONE VirtualHandHost of this lab (ownership kept).")]
        public VirtualHandHost host;
        [Tooltip("The ONE HandInputRouter backing the host (display-only read).")]
        public HandInputRouter inputRouter;
        [Tooltip("Existing H12 ingress owning the keyboard episode/text buffer.")]
        public KeyboardContactIngress keyboardIngress;
        [Tooltip("Optional TextMesh mirroring the keyboard text buffer.")]
        public TextMesh keyboardTextDisplay;
        [Tooltip("Optional TextMesh mirroring the contact/frame status line.")]
        public TextMesh statusText;
        [Tooltip("Region marker transforms, driver convention hand*8+region " +
                 "(reused H08-103 slot semantics; lit on confirmed events).")]
        public Transform[] regionEventMarkers = System.Array.Empty<Transform>();
        [Tooltip("Board transform carrying the canonical keyboard (r2: the " +
                 "confirmed contact view feeds the keyboard THROUGH this).")]
        public Transform keyboardBoard;

        /// <summary>Last frame epoch accepted per side (0 = none yet).</summary>
        public long LeftEpoch { get; private set; }
        public long RightEpoch { get; private set; }
        /// <summary>Confirmed contact events drained during the latest frame.</summary>
        public int LastBatchContactEvents { get; private set; }
        /// <summary>True after an epoch change or tracking loss reset.</summary>
        public bool ResetFlagged { get; private set; }
        /// <summary>Characters typed through the shared contact view so far.</summary>
        public int TypedCharacterCount { get; private set; }

        long _leftRevision, _rightRevision;
        bool _hadLeftFrame, _hadRightFrame;
        long _nextKeyboardEpisodeId = 1;

        /// <summary>
        /// r2 (review): the saved scene RUNS ITSELF — Update drives the same
        /// TickLab the tests call. One tick per frame; nothing else drives
        /// the displays.
        /// </summary>
        void Update()
        {
            TickLab();
        }

        /// <summary>
        /// Runs ONE lab tick against the existing authorized route: reads the
        /// Host contact frames for both sides, drains the confirmed contact
        /// batch once, fans the view out to the displays and resets on epoch
        /// change or loss. Returns false when the lab is not wired.
        /// </summary>
        public bool TickLab()
        {
            if (host == null || inputRouter == null)
                return false;

            long leftEpoch = LeftEpoch, rightEpoch = RightEpoch;
            long leftRevision = _leftRevision, rightRevision = _rightRevision;
            bool leftFresh = TryReadSide(SeatedHandSide.Left, ref leftEpoch,
                ref leftRevision, ref _hadLeftFrame);
            bool rightFresh = TryReadSide(SeatedHandSide.Right, ref rightEpoch,
                ref rightRevision, ref _hadRightFrame);
            LeftEpoch = leftEpoch;
            RightEpoch = rightEpoch;
            _leftRevision = leftRevision;
            _rightRevision = rightRevision;

            // ONE destructive drain per frame — the same array feeds the
            // marker display, the batch counter AND the keyboard consumer
            // (r2: one shared contact view, no isolated component feeds).
            FingerContactEvent[] batch = host.DrainFingerContactEvents();
            LastBatchContactEvents = batch != null ? batch.Length : 0;
            LightMarkers(batch);
            FeedKeyboard(batch, leftFresh || rightFresh);

            UpdateTexts(leftFresh, rightFresh, ResetFlagged);
            return true;
        }

        /// <summary>
        /// r2 (review): the SAME confirmed batch drives the keyboard. A
        /// confirmed Down resolves its contact point against the canonical
        /// board geometry; the resolved key becomes ONE HandleContactDown
        /// call through the existing H12 ingress (episode id minted per
        /// event; the ingress keeps its own dedup/geometry authority —
        /// nothing is bypassed, no character is fabricated off-board).
        /// </summary>
        /// r3 (review hour06): the episode LIFECYCLE is closed — the live
        /// episode id per (hand, finger) is remembered on Down, and the
        /// matching Up/Cancel of the SAME (hand, finger) forwards
        /// HandleContactUp (Cancel maps to the ingress's cancelled path)
        /// so no episode dangles and no edge resurrects after loss.
        /// </summary>
        void FeedKeyboard(FingerContactEvent[] batch, bool anyFresh)
        {
            if (keyboardIngress == null || keyboardBoard == null || batch == null)
                return;
            if (!anyFresh) return; // stale frames never type
            foreach (var e in batch)
            {
                KeyboardLab.Finger? mapped = MapFinger(e.Hand, e.Finger);
                if (mapped.HasValue == false) continue; // thumbs never type
                int slot = LiveEpisodeSlot(e.Hand, e.Finger);

                if (e.Type == FingerContactEventType.Down)
                {
                    if (!VirtualKeyboardGeometry.TryGetCandidate(
                            e.Point, keyboardBoard,
                            out VirtualKeyboardGeometry.Candidate candidate))
                        continue; // off-board contact: nothing to type
                    // r4 (review hour07): the ingress's HandleContactDown
                    // contract takes BOARD-LOCAL metres (u=X, v=Z, n=Y).
                    // The event point is WORLD space — r2/r3 only worked
                    // because the lab board sat at the origin. Convert.
                    Vector3 boardLocal = keyboardBoard.InverseTransformPoint(e.Point);
                    long episode = _nextKeyboardEpisodeId++;
                    if (keyboardIngress.HandleContactDown(
                            episode, mapped.Value, candidate.Key, boardLocal))
                    {
                        liveKeyboardEpisodes[slot] = episode;
                        TypedCharacterCount++;
                    }
                }
                else if (e.Type == FingerContactEventType.Up)
                {
                    if (liveKeyboardEpisodes[slot] == NoLiveKeyboardEpisode)
                        continue;
                    keyboardIngress.HandleContactUp(
                        liveKeyboardEpisodes[slot], mapped.Value);
                    liveKeyboardEpisodes[slot] = NoLiveKeyboardEpisode;
                }
                else if (e.Type == FingerContactEventType.Cancel)
                {
                    if (liveKeyboardEpisodes[slot] == NoLiveKeyboardEpisode)
                        continue;
                    // r4 (review hour07): Cancel is a DISTINCT terminal, not
                    // a disguised Up — it takes the ingress's dedicated
                    // cancelled path (its own counter and buffer state).
                    keyboardIngress.HandleContactCancel(
                        liveKeyboardEpisodes[slot], mapped.Value);
                    liveKeyboardEpisodes[slot] = NoLiveKeyboardEpisode;
                }
            }
        }

        /// <summary>Live keyboard episode per (hand, finger); 0 = free.</summary>
        readonly long[] liveKeyboardEpisodes =
            { 0, 0, 0, 0, 0, 0, 0, 0 }; // 4 typing fingers x 2 hands
        const long NoLiveKeyboardEpisode = 0;

        /// <summary>r3: live keyboard episode count (test/audit observer).</summary>
        public int KeyboardLiveEpisodeCount()
        {
            int n = 0;
            foreach (var e in liveKeyboardEpisodes)
                if (e != NoLiveKeyboardEpisode) n++;
            return n;
        }

        static int LiveEpisodeSlot(FingerContactHand hand,
            FingerContactFinger finger)
        {
            int index = (int)finger - 1; // Index..Little -> 0..3
            return (hand == FingerContactHand.Left ? 0 : 4) + index;
        }

        /// <summary>Bilateral contact hand+finger -> the keyboard's
        /// left-to-right 8-finger ring. Thumbs never type on the canonical
        /// board (null: skip the event).</summary>
        static KeyboardLab.Finger? MapFinger(FingerContactHand hand,
                                             FingerContactFinger finger)
        {
            if (finger == FingerContactFinger.Thumb)
                return null; // thumbs never type
            int index = (int)finger - 1; // Index..Little -> 0..3
            return hand == FingerContactHand.Left
                ? (KeyboardLab.Finger)index
                : (KeyboardLab.Finger)(4 + index);
        }

        bool TryReadSide(SeatedHandSide side, ref long epoch, ref long revision,
                         ref bool hadFrame)
        {
            if (host.TryGetContactFrame(side, out var frame,
                    out long frameEpoch, out long frameRevision))
            {
                // source epoch change = tracking boundary: reset the display
                if (hadFrame && frameEpoch != epoch)
                {
                    ResetFlagged = true;
                    OnSourceReset("epoch change " + epoch + " -> " + frameEpoch);
                }
                epoch = frameEpoch;
                revision = frameRevision;
                hadFrame = true;
                return true;
            }

            // no fresh frame this tick: tracking loss resets the display once
            if (hadFrame)
            {
                ResetFlagged = true;
                OnSourceReset(side + " tracking lost");
            }
            return false;
        }

        string _resetReason;

        void OnSourceReset(string reason)
        {
            // display state resets; the Host owns the contact state machine
            // and no synthetic events are fabricated here. The reason is
            // rendered by UpdateTexts (which owns the status line).
            _resetReason = reason;
            // r3 (review hour06): tracking loss / epoch change also CLOSES
            // every live keyboard episode. r4 (review hour07): through the
            // ingress's CANCELLED path (its own counter), never a normal Up.
            for (int i = 0; i < liveKeyboardEpisodes.Length; i++)
            {
                if (liveKeyboardEpisodes[i] == NoLiveKeyboardEpisode) continue;
                keyboardIngress.HandleContactCancel(
                    liveKeyboardEpisodes[i], (KeyboardLab.Finger)i);
                liveKeyboardEpisodes[i] = NoLiveKeyboardEpisode;
            }
        }

        void LightMarkers(FingerContactEvent[] batch)
        {
            if (regionEventMarkers == null || regionEventMarkers.Length == 0)
                return;
            // H08-103 slot convention: index = (int)hand * 8 + (int)region;
            // a marker lights ONLY for a confirmed event in that slot.
            var active = new HashSet<int>();
            if (batch != null)
            {
                foreach (var e in batch)
                {
                    if (e.Type != FingerContactEventType.Down &&
                        e.Type != FingerContactEventType.Held)
                        continue;
                    if (e.Region == FingerContactRegion.Unknown)
                        continue; // legacy Unknown has no marker slot
                    active.Add((int)e.Hand * 8 + (int)e.Region);
                }
            }
            for (int i = 0; i < regionEventMarkers.Length && i < 16; i++)
            {
                if (regionEventMarkers[i] == null) continue;
                bool shouldBeActive = active.Contains(i);
                if (regionEventMarkers[i].gameObject.activeSelf != shouldBeActive)
                    regionEventMarkers[i].gameObject.SetActive(shouldBeActive);
            }
        }

        void UpdateTexts(bool leftFresh, bool rightFresh, bool resetFlagged)
        {
            if (keyboardTextDisplay != null)
                keyboardTextDisplay.text = keyboardIngress != null
                    ? keyboardIngress.Text
                    : string.Empty;
            if (statusText == null) return;
            statusText.text =
                "frames L=" + (leftFresh ? "fresh" : "stale") +
                " R=" + (rightFresh ? "fresh" : "stale") +
                " | contacts=" + LastBatchContactEvents +
                " | epochs L=" + LeftEpoch + " R=" + RightEpoch +
                " | source=REPLAY lab view";
            if (resetFlagged)
                statusText.text += "\n[reset] " + _resetReason;
        }
    }
}
