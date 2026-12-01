using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101: Keyboard Lab — deterministic QWERTY A–Z key geometry,
    /// per-key home fingertip mapping and a text buffer component.
    ///
    /// Pure C# (no scene, no device): the layout is a metric plane where each
    /// key occupies one 18 mm pitch cell; positions are body-space plane
    /// coordinates (metres, +X right, +Y up the keyboard). The finger
    /// mapping follows standard QWERTY home-row touch typing columns.
    /// </summary>
    public static class KeyboardLab
    {
        public const float KeyPitchMeters = 0.018f;

        public enum Finger
        {
            LeftPinky = 0,
            LeftRing = 1,
            LeftMiddle = 2,
            LeftIndex = 3,
            RightIndex = 4,
            RightMiddle = 5,
            RightRing = 6,
            RightPinky = 7,
        }

        /// <summary>One key: character, plane cell center (metres) and owning finger.</summary>
        public struct KeyInfo
        {
            public char Character;
            public Vector2 CenterMeters;
            public Finger Finger;
            public int Row;
            public int Column;
        }

        // Row-major QWERTY letter rows. Row 0 is the top letter row.
        private static readonly string[] Rows =
        {
            "QWERTYUIOP",
            "ASDFGHJKL",
            "ZXCVBNM",
        };

        // Standard touch-typing finger columns for the letters, by row/col.
        private static readonly Finger[] HomeFingers =
        {
            Finger.LeftPinky, Finger.LeftRing, Finger.LeftMiddle, Finger.LeftIndex,
            Finger.RightIndex, Finger.RightMiddle, Finger.RightRing, Finger.RightPinky,
        };

        private static readonly Dictionary<char, KeyInfo> Layout = BuildLayout();

        public static IReadOnlyDictionary<char, KeyInfo> Keys { get { return Layout; } }

        private static Dictionary<char, KeyInfo> BuildLayout()
        {
            var layout = new Dictionary<char, KeyInfo>(26);
            for (int row = 0; row < Rows.Length; row++)
            {
                // Stagger the rows like a real keyboard: lower rows shift right.
                float rowOffset = row * 0.5f;
                for (int col = 0; col < Rows[row].Length; col++)
                {
                    char c = Rows[row][col];
                    var info = new KeyInfo
                    {
                        Character = c,
                        CenterMeters = new Vector2(
                            (col + rowOffset) * KeyPitchMeters,
                            -row * KeyPitchMeters),
                        Row = row,
                        Column = col,
                        Finger = FingerFor(row, col),
                    };
                    layout[c] = info;
                }
            }
            return layout;
        }

        private static Finger FingerFor(int row, int col)
        {
            // Standard touch-typing columns, spelled out per row so the
            // letter-only layout stays deterministic and readable.
            if (row == 0)
            {
                // Q W E R T Y U I O P
                switch (col)
                {
                    case 0: return Finger.LeftPinky;
                    case 1: return Finger.LeftRing;
                    case 2: return Finger.LeftMiddle;
                    case 3: case 4: return Finger.LeftIndex;   // R T
                    case 5: case 6: return Finger.RightIndex;  // Y U
                    case 7: return Finger.RightMiddle;
                    case 8: return Finger.RightRing;
                    default: return Finger.RightPinky;         // P
                }
            }
            if (row == 1)
            {
                // A S D F G H J K L
                switch (col)
                {
                    case 0: return Finger.LeftPinky;
                    case 1: return Finger.LeftRing;
                    case 2: return Finger.LeftMiddle;
                    case 3: case 4: return Finger.LeftIndex;   // F G
                    case 5: case 6: return Finger.RightIndex;  // H J
                    case 7: return Finger.RightMiddle;
                    default: return Finger.RightRing;          // L
                }
            }
            // Z X C V B N M
            switch (col)
            {
                case 0: return Finger.LeftPinky;
                case 1: return Finger.LeftRing;
                case 2: return Finger.LeftMiddle;
                case 3: case 4: return Finger.LeftIndex;       // V B
                default: return Finger.RightIndex;             // N M
            }
        }

        /// <summary>Lookup a key by character (case-insensitive). False for non A–Z.</summary>
        public static bool TryGetKey(char c, out KeyInfo info)
        {
            c = char.ToUpperInvariant(c);
            return Layout.TryGetValue(c, out info);
        }

        /// <summary>All keys owned by one finger, ordered row-major.</summary>
        public static IReadOnlyList<KeyInfo> KeysForFinger(Finger finger)
        {
            var result = new List<KeyInfo>();
            foreach (var row in Rows)
            {
                foreach (var c in row)
                {
                    if (Layout[c].Finger == finger)
                    {
                        result.Add(Layout[c]);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Target pose for pressing a key: the key center projected onto the
        /// press plane, at the given hover height (metres above the plane).
        /// </summary>
        public static Vector3 PressTargetPositionMeters(char c, float hoverHeightMeters)
        {
            if (!TryGetKey(c, out var info))
            {
                throw new ArgumentException("not a letter key: " + c);
            }
            if (float.IsNaN(hoverHeightMeters) || float.IsInfinity(hoverHeightMeters) || hoverHeightMeters < 0f)
            {
                throw new ArgumentException("hover height must be finite and non-negative");
            }
            return new Vector3(info.CenterMeters.x, info.CenterMeters.y, hoverHeightMeters);
        }
    }

    /// <summary>
    /// GLM-H12-101: typed text buffer over the Keyboard Lab layout —
    /// deterministic press/commit semantics with an explicit cursor and a
    /// typed-text readback for the seated keyboard demo.
    /// </summary>
    public sealed class KeyboardTextBuffer
    {
        private readonly StringBuilder typed = new StringBuilder();
        private char? pendingKey;
        private int confirmedPresses;
        private int rejectedPresses;

        public int ConfirmedPresses { get { return confirmedPresses; } }

        public int RejectedPresses { get { return rejectedPresses; } }

        public string Text { get { return typed.ToString(); } }

        /// <summary>
        /// Press flow: aim at a key (hover), then confirm. Only valid letters
        /// confirm; everything else is a counted rejection that leaves the
        /// buffer untouched.
        /// </summary>
        public bool Aim(char c)
        {
            if (!KeyboardLab.TryGetKey(c, out _))
            {
                rejectedPresses++;
                return false;
            }
            pendingKey = char.ToUpperInvariant(c);
            return true;
        }

        /// <summary>Confirms the pending key press, appending its letter.</summary>
        /// <summary>
        /// GLM-H12-102 rework 3: the ONLY entry point the arbiter bridge
        /// uses. The caller (arbiter) has already validated the episode,
        /// re-classified the positioned probe through the canonical seam and
        /// deduplicated by episode id — this method appends exactly the
        /// validated key. Aim/Confirm remain for the pure-layout lab but the
        /// arbiter bridge never calls them.
        /// </summary>
        public bool ConsumeTypedEpisode(long episodeId, char validatedKey)
        {
            if (typedEpisodes.Contains(episodeId))
            {
                return false; // idempotent at the buffer level too
            }
            typedEpisodes.Add(episodeId);
            typed.Append(validatedKey);
            confirmedPresses++;
            return true;
        }

        private readonly HashSet<long> typedEpisodes = new HashSet<long>();

        public bool Confirm()
        {
            if (pendingKey == null)
            {
                rejectedPresses++;
                return false;
            }
            typed.Append(pendingKey.Value);
            pendingKey = null;
            confirmedPresses++;
            return true;
        }

        /// <summary>Removes the last confirmed letter (backspace).</summary>
        public bool Backspace()
        {
            if (typed.Length == 0)
            {
                return false;
            }
            typed.Length -= 1;
            return true;
        }

        /// <summary>Clears the text and the pending aim; counters are kept for the receipt.</summary>
        public void Reset()
        {
            typed.Length = 0;
            pendingKey = null;
        }
    }
}
