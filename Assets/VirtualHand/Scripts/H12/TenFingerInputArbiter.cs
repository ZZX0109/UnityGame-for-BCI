using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-102: ten-finger keyboard input arbitration over the H12-101
    /// Keyboard Lab layout. Tracks per-finger key claims, resolves multi-finger
    /// conflicts deterministically and supports repeated same-finger presses
    /// and two-hand chords. Pure C#, no device dependency.
    ///
    /// Conflict rule (frozen): a key press is granted only when the claiming
    /// finger is FREE and the target key is not held by another finger. A
    /// finger can hold exactly one key; the last claim wins for a finger that
    /// releases late — the losing claim is a counted, typed rejection.
    /// </summary>
    public sealed class TenFingerInputArbiter
    {
        /// <summary>Why a press request was refused. Typed, never a string.</summary>
        public enum RefusalReason
        {
            None = 0,
            FingerNotPartOfLayout = 1,
            UnknownKey = 2,
            FingerAlreadyHolding = 3,
            KeyHeldByOtherFinger = 4,
            ReleaseWithoutHold = 5,
            KeyAlreadyFree = 6,
        }

        /// <summary>A granted press: which finger holds which key since which press index.</summary>
        public struct Hold
        {
            public KeyboardLab.Finger Finger;
            public char Key;
            public int PressIndex;
        }

        /// <summary>Typed request outcome — one request, one outcome, no partial state.</summary>
        public struct PressResult
        {
            public bool Granted;
            public RefusalReason Refusal;
            public KeyboardLab.Finger Finger;
            public char Key;
        }

        private readonly Dictionary<KeyboardLab.Finger, char> holds =
            new Dictionary<KeyboardLab.Finger, char>();

        private int pressCounter;
        private int grantedCount;
        private int refusedCount;

        public int GrantedCount { get { return grantedCount; } }

        public int RefusedCount { get { return refusedCount; } }

        public int ActiveHoldCount { get { return holds.Count; } }

        /// <summary>Read-only snapshot of the current holds (for the text-buffer bridge).</summary>
        public IReadOnlyDictionary<KeyboardLab.Finger, char> Holds { get { return holds; } }

        /// <summary>
        /// Requests a press of <paramref name="key"/> by <paramref name="finger"/>.
        /// Deterministic: identical arbiter state + identical request → identical result.
        /// </summary>
        public PressResult Press(KeyboardLab.Finger finger, char key)
        {
            pressCounter++;

            var result = new PressResult { Finger = finger, Key = char.ToUpperInvariant(key) };

            if (finger < KeyboardLab.Finger.LeftPinky || finger > KeyboardLab.Finger.RightPinky)
            {
                result.Refusal = RefusalReason.FingerNotPartOfLayout;
                refusedCount++;
                return result;
            }
            if (!KeyboardLab.TryGetKey(result.Key, out _))
            {
                result.Refusal = RefusalReason.UnknownKey;
                refusedCount++;
                return result;
            }
            if (holds.ContainsKey(finger))
            {
                result.Refusal = RefusalReason.FingerAlreadyHolding;
                refusedCount++;
                return result;
            }
            foreach (var kv in holds)
            {
                if (kv.Value == result.Key)
                {
                    result.Refusal = RefusalReason.KeyHeldByOtherFinger;
                    refusedCount++;
                    return result;
                }
            }

            holds[finger] = result.Key;
            grantedCount++;
            result.Granted = true;
            return result;
        }

        /// <summary>
        /// Releases the finger's hold. Returns the released key in
        /// <paramref name="releasedKey"/>; a release with no hold is a typed
        /// no-op refusal that leaves state untouched.
        /// </summary>
        public bool Release(KeyboardLab.Finger finger, out char releasedKey, out RefusalReason refusal)
        {
            releasedKey = default;
            refusal = RefusalReason.None;
            if (!holds.TryGetValue(finger, out releasedKey))
            {
                refusal = RefusalReason.ReleaseWithoutHold;
                refusedCount++;
                return false;
            }
            holds.Remove(finger);
            return true;
        }

        /// <summary>
        /// Releases every held key (frame end / hands-off reset). Returns the
        /// number of holds released.
        /// </summary>
        public int ReleaseAll()
        {
            int count = holds.Count;
            holds.Clear();
            return count;
        }

        /// <summary>
        /// Bridges granted presses into a <see cref="KeyboardTextBuffer"/>:
        /// each granted press appends its letter on the buffer (press = aim +
        /// confirm in one step for this lab). Repeated same-finger presses on
        /// the same key work naturally because Press→Release→Press re-grants.
        /// </summary>
        public int TypeGrantedPresses(IEnumerable<PressResult> results, KeyboardTextBuffer buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }
            int typed = 0;
            foreach (var r in results)
            {
                if (r.Granted && buffer.Aim(r.Key) && buffer.Confirm())
                {
                    typed++;
                }
            }
            return typed;
        }
    }
}
