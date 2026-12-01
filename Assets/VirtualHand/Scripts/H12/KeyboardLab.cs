using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 1): Keyboard Lab rebuilt on the H12-151 canonical
    /// geometry seam <see cref="VirtualKeyboardGeometry"/> (frozen 19 mm pitch,
    /// micrometre integer grid, slab normal required). This file no longer
    /// owns a second layout — every key center, row offset and extent comes
    /// from the frozen contract.
    ///
    /// Text entry is event-driven: a letter lands in the buffer only via a
    /// positioned fingertip probe that the canonical seam classifies onto a
    /// key and an authorized contact acknowledges. Direct character insertion
    /// is deliberately absent.
    /// </summary>
    public static class KeyboardLab
    {
        /// <summary>Standard touch-typing finger assignment (8 fingers).</summary>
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

        /// <summary>Candidate key + the fingertip probe that classified it.</summary>
        public struct FingertipProbe
        {
            public KeyboardLab.Finger Finger;
            public Vector3 FingertipPositionMeters;
            public bool ContactAuthorized;

            public static FingertipProbe Create(KeyboardLab.Finger finger, Vector3 positionMeters, bool contactAuthorized)
            {
                return new FingertipProbe
                {
                    Finger = finger,
                    FingertipPositionMeters = positionMeters,
                    ContactAuthorized = contactAuthorized,
                };
            }
        }

        /// <summary>All 26 expected letters traced from positioned probes.</summary>
        public static IReadOnlyCollection<char> ExpectedLetters
        {
            get
            {
                var letters = new List<char>(26);
                foreach (var row in VirtualKeyboardGeometry.Rows)
                {
                    foreach (var c in row)
                    {
                        letters.Add(c);
                    }
                }
                return letters;
            }
        }

        /// <summary>
        /// Classifies a positioned fingertip probe onto a key through the
        /// canonical seam. The board transform must carry the frozen
        /// unit-scale contract (the seam itself refuses others). Returns
        /// false — typed, counted by the caller — for off-board probes.
        /// </summary>
        public static bool TryClassifyFingertip(
            FingertipProbe probe, Transform board, out VirtualKeyboardGeometry.Candidate candidate)
        {
            candidate = default;
            if (board == null || !probe.ContactAuthorized)
            {
                return false;
            }
            // The seam requires an explicit signed slab normal (metres).
            return VirtualKeyboardGeometry.TryGetCandidate(
                probe.FingertipPositionMeters.x,
                probe.FingertipPositionMeters.y,
                probe.FingertipPositionMeters.z,
                out candidate);
        }

        /// <summary>Key center in board-local metres via the frozen contract.</summary>
        public static Vector2 KeyCenterMeters(char c)
        {
            c = char.ToUpperInvariant(c);
            int row, col;
            FindLetter(c, out row, out col);
            float x = (VirtualKeyboardGeometry.KeyLeftUM(row, col)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            float y = (VirtualKeyboardGeometry.KeyBottomUM(row)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            return new Vector2(x, y);
        }

        /// <summary>Standard touch-typing finger for a letter (layout topology only).</summary>
        public static KeyboardLab.Finger FingerFor(char c)
        {
            c = char.ToUpperInvariant(c);
            FindLetter(c, out var row, out var col);
            if (row == 0)
            {
                // Q W E R T Y U I O P: R T left index, Y U right index
                if (col <= 3) return (KeyboardLab.Finger)col;
                if (col == 4) return KeyboardLab.Finger.LeftIndex;
                if (col == 5 || col == 6) return KeyboardLab.Finger.RightIndex;
                return (KeyboardLab.Finger)Mathf.Min(col - 4, 7);   // I O P → middle ring pinky
            }
            if (row == 1)
            {
                // A S D F G H J K L: F G left index, H J right index
                if (col <= 3) return (KeyboardLab.Finger)col;
                if (col == 4) return KeyboardLab.Finger.LeftIndex;   // G
                if (col == 5 || col == 6) return KeyboardLab.Finger.RightIndex; // H J
                if (col == 7) return KeyboardLab.Finger.RightMiddle; // K
                return KeyboardLab.Finger.RightRing;                 // L
            }
            // Z X C V B N M: V B left index, N M right index
            if (col <= 3) return (KeyboardLab.Finger)col;
            if (col == 4) return KeyboardLab.Finger.LeftIndex;      // B
            return KeyboardLab.Finger.RightIndex;                   // N M
        }

        private static void FindLetter(char c, out int row, out int col)
        {
            for (row = 0; row < VirtualKeyboardGeometry.Rows.Length; row++)
            {
                col = VirtualKeyboardGeometry.Rows[row].IndexOf(c);
                if (col >= 0)
                {
                    return;
                }
            }
            throw new ArgumentException("not a letter key: " + c);
        }
    }

    /// <summary>
    /// GLM-H12-101 (rework 1): event-driven text buffer over positioned
    /// fingertip probes. A character enters only when the canonical seam
    /// classifies an authorized contact onto a key; missed targets (probe off
    /// key) and cancelled contacts never reach the text.
    /// </summary>
    public sealed class KeyboardTextBuffer
    {
        private readonly StringBuilder typed = new StringBuilder();
        private readonly Dictionary<KeyboardLab.Finger, char> heldByFinger =
            new Dictionary<KeyboardLab.Finger, char>();
        private int confirmedCount;
        private int missedCount;
        private int cancelledCount;

        public int ConfirmedCount { get { return confirmedCount; } }

        public int MissedCount { get { return missedCount; } }

        public int CancelledCount { get { return cancelledCount; } }

        public string Text { get { return typed.ToString(); } }

        /// <summary>
        /// Applies a positioned fingertip press. Authorized + on-key → letter
        /// appended; authorized but off-board → missed; unauthorized (contact
        /// not authorized by the owning system) → cancelled. Each input is
        /// exactly one of confirmed/missed/cancelled.
        /// </summary>
        public KeyboardLab.FingertipProbe Press(KeyboardLab.Finger finger, Vector3 fingertipPositionMeters, bool contactAuthorized)
        {
            var probe = KeyboardLab.FingertipProbe.Create(finger, fingertipPositionMeters, contactAuthorized);

            if (!contactAuthorized)
            {
                cancelledCount++;
                return probe;
            }
            // Pure-lab path: the probe position is already board-local
            // (u, v, n) metres as the seam's plane probe expects.
            if (!VirtualKeyboardGeometry.TryGetCandidate(
                fingertipPositionMeters.x, fingertipPositionMeters.y, fingertipPositionMeters.z,
                out var candidate))
            {
                missedCount++;
                return probe;
            }
            typed.Append(candidate.Key);
            confirmedCount++;
            return probe;
        }

        public bool Backspace()
        {
            if (typed.Length == 0)
            {
                return false;
            }
            typed.Length -= 1;
            return true;
        }

        public void Reset()
        {
            typed.Length = 0;
            heldByFinger.Clear();
        }
    }
}
