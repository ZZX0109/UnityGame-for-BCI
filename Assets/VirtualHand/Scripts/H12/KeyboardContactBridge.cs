using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>r9: all ten digits of both hands (mirrors H12-102).</summary>
    public enum HandDigit
    {
        LeftThumb = 0, LeftIndex = 1, LeftMiddle = 2, LeftRing = 3, LeftPinky = 4,
        RightThumb = 5, RightIndex = 6, RightMiddle = 7, RightRing = 8, RightPinky = 9,
    }

    /// <summary>
    /// GLM-H12-101 (rework 8): the SCENE's authorized-contact consumer,
    /// driven by PER-DIGIT canonical joint frames. The bridge reads an
    /// <see cref="ITrackedJointSource"/> (the same injectable seam the Host
    /// pose pipeline uses; a test fake or a real XR Hands adapter both
    /// implement it), extracts each intended fingertip's joint pose
    /// (ThumbTip=6, IndexTip=11, MiddleTip=16, RingTip=21, LittleTip=26),
    /// checks per-joint VALIDITY, converts the tip position into the
    /// board-local space and probes the canonical 19 mm seam. A tip that
    /// enters a key's half-open extent is a typed Down; leaving it is the
    /// matching Up. Host authorization is preserved: the bridge refuses
    /// everything while <c>hostAuthorized</c> is false (the Host's trust
    /// gate), and per-joint invalidity is a typed miss — never a
    /// fabricated press. No live XR/device input is claimed.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Keyboard Contact Bridge")]
    [DisallowMultipleComponent]
    public sealed class KeyboardContactBridge : MonoBehaviour
    {
        [Tooltip("Per-joint tracked source (same seam the Host pose pipeline consumes).")]
        public ITrackedJointSource jointSource;

        [Tooltip("Which hand the source provides (drives the joint ids).")]
        public SeatedHandSide side = SeatedHandSide.Left;

        [Tooltip("Authorized-contact ingress consuming the positioned probes.")]
        public KeyboardContactIngress ingress;

        [Tooltip("Contact depth (metres, board-local z) at which a tip counts as pressed.")]
        public float pressDepthMeters = 0.005f;

        // r10 (hb-20261202-1517): the Host trust gate is no longer a public
        // settable bool — tests and scene callers could self-authorize.
        // Authorization flows through the epoch-gated Grant/Revoke API; the
        // granted source epoch is monotonic (a stale epoch can never
        // re-authorize or revoke a newer session).
        private bool _hostAuthorized;
        private long _authorizedEpoch;
        private long _epochWatermark;

        /// <summary>Whether the Host currently trusts this bridge.</summary>
        public bool IsHostAuthorized { get { return _hostAuthorized; } }

        /// <summary>The epoch of the currently (or most recently) authorized source session; 0 = never granted.</summary>
        public long AuthorizedEpoch { get { return _authorizedEpoch; } }

        /// <summary>
        /// r10: grants Host trust for a source epoch. The epoch must be
        /// strictly NEWER than every epoch seen before (the watermark) — a
        /// replayed or stale epoch is refused. Granting trust implicitly
        /// revokes any current session first (its episodes terminate).
        /// </summary>
        public bool GrantHostAuthority(long sourceEpoch)
        {
            if (sourceEpoch <= 0 || sourceEpoch <= _epochWatermark)
            {
                return false; // stale/replayed epoch: never re-authorize
            }
            if (_hostAuthorized)
            {
                RevokeAuthority(); // implicit pre-grant revocation
            }
            _epochWatermark = sourceEpoch;
            _authorizedEpoch = sourceEpoch;
            _hostAuthorized = true;
            return true;
        }

        /// <summary>
        /// r10: revokes Host trust BY SOURCE EPOCH — only the epoch that
        /// currently holds authority may revoke it. All open episodes
        /// terminate with their matching terminals (the ingress live-state
        /// mirrors the revoked truth). A mismatched epoch is a typed no-op.
        /// </summary>
        public bool RevokeHostAuthority(long sourceEpoch)
        {
            if (!_hostAuthorized || sourceEpoch != _authorizedEpoch)
            {
                return false;
            }
            RevokeAuthority();
            return true;
        }

        /// <summary>r11: records the authoritative frame sequence sampled by the link (audit).</summary>
        public void NotifyFrameSequence(ulong seq)
        {
            _lastFrameSequence = seq;
        }

        private ulong _lastFrameSequence;

        /// <summary>r11: last authoritative frame sequence (audit).</summary>
        public ulong LastFrameSequence { get { return _lastFrameSequence; } }

        /// <summary>The five intended fingertips with their canonical joint ids.</summary>
        public static readonly TrackedJoint[] TipJoints =
        {
            TrackedJoint.ThumbTip, TrackedJoint.IndexTip, TrackedJoint.MiddleTip,
            TrackedJoint.RingTip, TrackedJoint.LittleTip,
        };

        private long _episodeId;
        private readonly Dictionary<KeyboardLab.Finger, long> _liveEpisodes =
            new Dictionary<KeyboardLab.Finger, long>();
        private int _invalidJointSkips;

        /// <summary>Probes skipped because the joint sample was invalid (typed diagnostics).</summary>
        public int InvalidJointSkips { get { return _invalidJointSkips; } }

        private void Awake()
        {
            if (ingress == null)
                ingress = GetComponent<KeyboardContactIngress>();
        }

        // r11: the bridge has NO Update of its own — KeyboardHostAuthorityLink
        // is the SINGLE sampling point for the joint source (the review
        // flagged the duplicated per-path sampling).

        /// <summary>
        /// Consumes one canonical 26-joint frame. For every intended
        /// fingertip: an invalid sample is a typed skip; a valid tip whose
        /// board-local point classifies onto a key opens (or continues) an
        /// episode for that finger; a tip that leaves the extent (or stops
        /// being valid) closes its open episode with the matching Up.
        /// Deterministic: the same frame always yields the same decisions.
        /// </summary>
        public void ConsumeJointFrame()
        {
            if (ingress == null) return;
            if (!_hostAuthorized) return; // Host trust gate (epoch-granted)

            for (int i = 0; i < TipJoints.Length; i++)
            {
                bool isThumb = i == 0;
                TrackedJointSample sample = default;
                if (!TryGetTip(TipJoints[i], out sample))
                {
                    _invalidJointSkips++;
                    if (isThumb) CloseThumbEpisodes(); else CloseEpisode(SidedFinger(i));
                    continue;
                }
                Vector3 boardLocal = BoardLocalOf(sample.Pose.position);
                bool pressed =
                    Diagnostics.VirtualKeyboardGeometry.TryGetCandidate(
                        boardLocal.x, boardLocal.y, boardLocal.z, out var candidate)
                    && boardLocal.z <= pressDepthMeters;

                if (isThumb)
                {
                    // r9: THUMB tip -> the ingress THUMB channel (sided),
                    // consistent with H12-102's first-class thumb channels.
                    var channel = side == SeatedHandSide.Left
                        ? (int)HandDigit.LeftThumb : (int)HandDigit.RightThumb;
                    long liveT;
                    bool openT = _liveThumbEpisodes.TryGetValue(channel, out liveT);
                    if (pressed && !openT)
                    {
                        long id = ++_episodeId;
                        _liveThumbEpisodes[channel] = id;
                        ingress.HandleThumbDown(id, channel, ' ', boardLocal);
                    }
                    else if (!pressed && openT)
                    {
                        _liveThumbEpisodes.Remove(channel);
                        ingress.HandleThumbUp(liveT, channel);
                    }
                    continue;
                }

                var finger = SidedFinger(i);
                long live;
                bool isOpen = _liveEpisodes.TryGetValue(finger, out live);
                if (pressed && !isOpen)
                {
                    long id = ++_episodeId;
                    _liveEpisodes[finger] = id;
                    ingress.HandleContactDown(id, finger, candidate.Key, boardLocal);
                }
                else if (!pressed && isOpen)
                {
                    CloseEpisode(finger);
                }
            }
        }

        /// <summary>
        /// r9: maps a tip index (0..4, thumb..little) to the true letter
        /// finger of the BRIDGE'S SIDE — no cross-hand anatomical mixing.
        /// </summary>
        private KeyboardLab.Finger SidedFinger(int tipIndex)
        {
            switch (tipIndex)
            {
                case 0: return side == SeatedHandSide.Left
                    ? KeyboardLab.Finger.LeftIndex // unreachable: tip 0 routes via the thumb channel
                    : KeyboardLab.Finger.RightIndex;
                case 1: return side == SeatedHandSide.Left
                    ? KeyboardLab.Finger.LeftIndex : KeyboardLab.Finger.RightIndex;
                case 2: return side == SeatedHandSide.Left
                    ? KeyboardLab.Finger.LeftMiddle : KeyboardLab.Finger.RightMiddle;
                case 3: return side == SeatedHandSide.Left
                    ? KeyboardLab.Finger.LeftRing : KeyboardLab.Finger.RightRing;
                default: return side == SeatedHandSide.Left
                    ? KeyboardLab.Finger.LeftPinky : KeyboardLab.Finger.RightPinky;
            }
        }

        /// <summary>
        /// r9: HOST AUTHORITY REVOCATION. When the Host withdraws trust, every
        /// OPEN episode terminates with its matching Up immediately (the
        /// ingress live-state mirrors arbiter truth) and nothing new is
        /// probed until trust is restored.
        /// </summary>
        public void RevokeAuthority()
        {
            _hostAuthorized = false;
            foreach (var kv in _liveEpisodes)
            {
                ingress.HandleContactUp(kv.Value, kv.Key);
            }
            _liveEpisodes.Clear();
            CloseThumbEpisodes();
        }

        private bool TryGetTip(TrackedJoint joint, out TrackedJointSample sample)
        {
            sample = default;
            TrackedJointSample[] samples;
            if (jointSource == null || !jointSource.TryGetJoints(side, out samples))
                return false;
            int idx;
            if (!TrackedJointSourceSeam.TryGetJointIndex((int)joint, out idx) || idx >= samples.Length)
                return false;
            sample = samples[idx];
            return sample.IsValid;
        }

        private Vector3 BoardLocalOf(Vector3 world)
        {
            var local = transform.InverseTransformPoint(world);
            return new Vector3(local.x, local.y, local.z);
        }

        private void CloseEpisode(KeyboardLab.Finger finger)
        {
            long live;
            if (_liveEpisodes.TryGetValue(finger, out live))
            {
                _liveEpisodes.Remove(finger);
                ingress.HandleContactUp(live, finger);
            }
        }

        // r9: sided thumb channels (first-class, per H12-102).
        private readonly Dictionary<int, long> _liveThumbEpisodes =
            new Dictionary<int, long>();

        private void CloseThumbEpisodes()
        {
            foreach (var kv in _liveThumbEpisodes)
            {
                ingress.HandleThumbUp(kv.Value, kv.Key);
            }
            _liveThumbEpisodes.Clear();
        }
    }
}
