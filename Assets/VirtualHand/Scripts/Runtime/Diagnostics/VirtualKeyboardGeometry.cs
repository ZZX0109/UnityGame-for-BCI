using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    /// <summary>
    /// GLM-H12-151: exact typed lookup over the frozen
    /// virtual-keyboard-geometry/v1 contract. The 26-key layout is derived
    /// from the shared integer micrometer table — rows QWERTYUIOP /
    /// ASDFGHJKL / ZXCVBNM, bottom-left edges at x = 19000*c + offsetUM[r],
    /// y = 19000*r (um), each rectangle 17000 x 17000 um. Every rectangle
    /// owns its left/bottom edge and EXCLUDES its right/top edge
    /// (half-open). A candidate is allowed only when the signed board
    /// normal |n| &lt;= 6000 um. Nonfinite inputs are rejected BEFORE any
    /// conversion; meters are converted to integer micrometers with
    /// midpoint rounding away from zero and then compared EXACTLY.
    /// Unity plane mapping: u → local X, v → local Z, n → local Y.
    /// The geometry candidate is deliberately distinct from contact, HID,
    /// finger identity and committed keys — this is a pure lab classifier.
    /// </summary>
    public static class VirtualKeyboardGeometry
    {
        /// <summary>Frozen contract name/version tag (never renumbered).</summary>
        public const string Contract = "virtual-keyboard-geometry/v1";

        /// <summary>Key pitch (edge-to-edge stride) in micrometers.</summary>
        public const long PitchUM = 19000;

        /// <summary>Key width and height in micrometers (half-open extent).</summary>
        public const long KeyExtentUM = 17000;

        /// <summary>Row x-offsets (um) for the three staggered rows.</summary>
        static readonly long[] RowOffsetUM = { 0, 4750, 14250 };

        /// <summary>The three keyboard rows, left-to-right key order.</summary>
        static readonly string[] Rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };

        /// <summary>
        /// r2 (H02-102 review): the frozen tables are READ-ONLY at the seam —
        /// a public mutable static array lets any caller corrupt the
        /// canonical channel map for every consumer. Keys are served as a
        /// fresh copy; per-row strings remain immutable references.
        /// </summary>
        public static System.Collections.Generic.IReadOnlyList<string> RowKeys => Rows;

        /// <summary>Row x-offsets (um), defensive copy OUT.</summary>
        public static long[] RowOffsetsUMCopy => (long[])RowOffsetUM.Clone();

        /// <summary>Slab half-thickness: |n| must be &lt;= this many um.</summary>
        public const long MaxAbsNormalUM = 6000;

        /// <summary>
        /// Conversion bound: |metres| &lt;= 9.2e12 keeps metres*1e6 strictly
        /// inside the long range (9.2e18 &lt; long.MaxValue ≈ 9.223e18).
        /// Anything beyond — however finite — is refused as unrepresentable,
        /// never silently wrapped (r2 review: finite but unrepresentable
        /// metres reached an unchecked double-to-long conversion).
        /// </summary>
        public const double MaxRepresentableMetres = 9.2e12;

        /// <summary>Boards with any other scale are unsupported (refused, never silently rescaled).</summary>
        public const float AllowedScaleEpsilon = 1e-4f;

        /// <summary>One classified candidate key (row/column identify the frozen table).</summary>
        public struct Candidate
        {
            public char Key;
            public int Row;
            public int Column;
        }

        /// <summary>
        /// Board-local probe: u/v in the plane (metres), n the signed normal
        /// (metres). ALL THREE are required explicitly — a probe without a
        /// declared signed normal is not a valid slab query (review
        /// lesson from the DS sibling task: a defaulted n silently turns
        /// off-board queries into plane hits).
        /// </summary>
        public static bool TryGetCandidate(double uMeters, double vMeters, double nMeters, out Candidate candidate)
        {
            candidate = default;

            // reject nonfinite BEFORE conversion (contract order)
            if (!IsFinite(uMeters) || !IsFinite(vMeters) || !IsFinite(nMeters))
                return false;

            // r2: range-guarded conversion — finite-but-unrepresentable
            // values are refused, never wrapped
            if (!TryMetersToUM(uMeters, out long u) ||
                !TryMetersToUM(vMeters, out long v) ||
                !TryMetersToUM(nMeters, out long n))
                return false;

            // r2: SIGNED slab comparison — Math.Abs(long.MinValue) throws,
            // a plain range check cannot
            if (n < -MaxAbsNormalUM || n > MaxAbsNormalUM)
                return false;

            // rows are exact vertical bands: v in [19000r, 19000r + extent)
            // r2: row validated in the LONG domain before narrowing to int
            if (v < 0)
                return false;
            long rowLong = v / PitchUM;
            if (rowLong >= Rows.Length)
                return false;
            int row = (int)rowLong;
            long vBottom = PitchUM * row;
            if (v >= vBottom + KeyExtentUM)
                return false; // horizontal gap band between rows

            string keys = Rows[row];
            long uRel = u - RowOffsetUM[row];

            // r2: gap/off-board refusal stays in the LONG domain; the
            // column is narrowed to int only after colLong is proven < 10
            // (a raw (int) cast of a huge uRel truncated into key range)
            if (uRel < 0)
                return false;
            long colLong = uRel / PitchUM;
            if (colLong >= keys.Length)
                return false;
            int col = (int)colLong;
            long uLeft = PitchUM * colLong;
            if (uRel >= uLeft + KeyExtentUM)
                return false; // vertical gap between keys

            candidate = new Candidate { Key = keys[col], Row = row, Column = col };
            return true;
        }

        /// <summary>
        /// World-space entry: inverse-transform the probe into board-local
        /// metres (u → X, v → Z, n → Y) and classify. Refuses nonfinite
        /// points, boards with lossyScale ≠ 1 (unsupported scaling is
        /// refused, never silently rescaled) and a null board.
        /// </summary>
        public static bool TryGetCandidate(Vector3 worldPoint, Transform board, out Candidate candidate)
        {
            candidate = default;
            if (board == null)
                return false;

            var s = board.lossyScale;
            if (Mathf.Abs(s.x - 1f) > AllowedScaleEpsilon ||
                Mathf.Abs(s.y - 1f) > AllowedScaleEpsilon ||
                Mathf.Abs(s.z - 1f) > AllowedScaleEpsilon)
                return false; // unsupported board scaling: refused

            if (!IsFinite(worldPoint.x) || !IsFinite(worldPoint.y) || !IsFinite(worldPoint.z))
                return false;

            Vector3 local = board.InverseTransformPoint(worldPoint);
            return TryGetCandidate(local.x, local.z, local.y, out candidate);
        }

        /// <summary>
        /// Metres → integer micrometers with midpoint rounding AWAY FROM
        /// ZERO (contract: 0.5 um → 1 um, −0.5 um → −1 um), then compared
        /// exactly as integers downstream. Throws for nonfinite or
        /// unrepresentable magnitudes (see <see cref="MaxRepresentableMetres"/>) —
        /// use <see cref="TryGetCandidate"/> for refusal-style flow.
        /// </summary>
        public static long MetersToUM(double meters)
        {
            if (double.IsNaN(meters) || double.IsInfinity(meters) ||
                Math.Abs(meters) > MaxRepresentableMetres)
                throw new ArgumentOutOfRangeException(nameof(meters),
                    $"value not representable as integer micrometres: {meters:G17}");
            return (long)Math.Round(meters * 1e6, MidpointRounding.AwayFromZero);
        }

        /// <summary>r2: refusal-style conversion — false for nonfinite and out-of-range magnitudes.</summary>
        static bool TryMetersToUM(double meters, out long um)
        {
            um = 0;
            if (double.IsNaN(meters) || double.IsInfinity(meters) ||
                Math.Abs(meters) > MaxRepresentableMetres)
                return false;
            um = (long)Math.Round(meters * 1e6, MidpointRounding.AwayFromZero);
            return true;
        }

        /// <summary>Bottom-left edge of key (row, col) in um — the frozen table, exposed for builders/tests.</summary>
        public static long KeyLeftUM(int row, int col) => PitchUM * col + RowOffsetUM[row];

        /// <summary>Bottom edge of key (row, col) in um.</summary>
        public static long KeyBottomUM(int row) => PitchUM * row;

        static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
    }
}
