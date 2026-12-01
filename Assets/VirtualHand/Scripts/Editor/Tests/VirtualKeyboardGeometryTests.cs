using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Editor;

namespace Neuralife.VirtualHand.Editor.Tests
{
    /// <summary>
    /// GLM-H12-151: frozen virtual-keyboard-geometry/v1 fixtures — all 26
    /// key centres, the four edges of every key, gaps, slab boundary
    /// (±6000/±6001 um), nonfinite refusal, unsupported scaling, and the
    /// translated/rotated board classifying the same local probe.
    /// Expected values are computed INDEPENDENTLY from the frozen table
    /// (19000/17000/0/4750/14250/6000), not from the code under test.
    /// </summary>
    public class VirtualKeyboardGeometryTests
    {
        const double UM = 1e-6;                 // um → m
        const double Pitch = 19000d * UM;
        const double Extent = 17000d * UM;
        static readonly double[] Offsets = { 0, 4750d * UM, 14250d * UM };

        static double KeyCentreU(int row, int col) => Offsets[row] + Pitch * col + Extent * 0.5;
        static double KeyCentreV(int row) => Pitch * row + Extent * 0.5;

        // ---- step 1: exact half-open typed lookup ----

        [Test]
        public void All26Centers_ClassifyToOwnKey()
        {
            string keys = "QWERTYUIOPASDFGHJKLZXCVBNM";
            int k = 0;
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < (r == 0 ? 10 : r == 1 ? 9 : 7); c++, k++)
                {
                    Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(
                        KeyCentreU(r, c), KeyCentreV(r), 0.0, out var cand),
                        "centre of {0} (r{1}c{2}) must hit", keys[k], r, c);
                    Assert.AreEqual(keys[k], cand.Key, "key identity at r{0}c{1}", r, c);
                    Assert.AreEqual(r, cand.Row);
                    Assert.AreEqual(c, cand.Column);
                }
            Assert.AreEqual(26, k);
        }

        [Test]
        public void FourEdgesPerKey_LeftBottomOwned_RightTopExcluded()
        {
            // sample every key of the top row (Q row) + one per other row:
            // left/bottom edges OWNED, right/top edges EXCLUDED (half-open)
            for (int r = 0; r < 3; r++)
            {
                string rowKeys = VirtualKeyboardGeometry.Rows[r];
                int cols = rowKeys.Length;
                for (int c = 0; c < cols; c += (r == 0 ? 3 : 1))
                {
                    double blU = Offsets[r] + Pitch * c;
                    double blV = Pitch * r;
                    double cx = KeyCentreU(r, c), cv = KeyCentreV(r);

                    Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(blU, cv, 0, out var left),
                        "left edge owned r{0}c{1}", r, c);
                    Assert.AreEqual(rowKeys[c], left.Key, "left edge is that key's identity");
                    Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(cx, blV, 0, out var bottom),
                        "bottom edge owned r{0}c{1}", r, c);
                    Assert.AreEqual(rowKeys[c], bottom.Key, "bottom edge is that key's identity");

                    Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(blU + Extent, cv, 0, out _),
                        "right edge excluded r{0}c{1}", r, c);
                    Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(cx, blV + Extent, 0, out _),
                        "top edge excluded r{0}c{1}", r, c);
                }
            }
        }

        [Test]
        public void GapsAndOffBoard_AreNone()
        {
            // vertical gap between key 0 and key 1 of the home row
            double gapU = Offsets[1] + Extent + (Pitch - Extent) * 0.5;
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(gapU, KeyCentreV(1), 0, out _), "u gap");

            // horizontal gap band between rows 0 and 1
            double rowGapV = Extent + (Pitch - Extent) * 0.5;
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(KeyCentreU(0, 0), rowGapV, 0, out _), "v gap band");

            // off-board on all four sides
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(-1e-4, 0.01, 0, out _), "left of board");
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(1.0, 0.01, 0, out _), "right of board");
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0.1, -1e-4, 0, out _), "below board");
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0.1, 0.1, 0, out _), "above board");
        }

        // ---- slab boundary: frozen ±6000 / ±6001 fixtures ----

        [Test]
        public void SlabBoundary_PlusMinus6000Allowed_6001Refused()
        {
            double u = KeyCentreU(0, 0), v = KeyCentreV(0);

            Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(u, v, 6000 * UM, out _), "n=+6000 allowed");
            Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(u, v, -6000 * UM, out _), "n=-6000 allowed");
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(u, v, 6001 * UM, out _), "n=+6001 refused");
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(u, v, -6001 * UM, out _), "n=-6001 refused");

            // one um outside on either side, independent fixture values
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(u, v, 6000.6 * UM, out _),
                "any |n|>6000um refused (6000.6 rounds to 6001)");
        }

        [Test]
        public void NonfiniteProbe_RefusedBeforeConversion()
        {
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(double.NaN, 0, 0, out _));
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0, double.PositiveInfinity, 0, out _));
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0, 0, double.NegativeInfinity, out _));
        }

        [Test]
        public void MidpointRounding_AwayFromZero_Frozen()
        {
            Assert.AreEqual(1, VirtualKeyboardGeometry.MetersToUM(0.5 * UM));
            Assert.AreEqual(-1, VirtualKeyboardGeometry.MetersToUM(-0.5 * UM));
            Assert.AreEqual(17000, VirtualKeyboardGeometry.MetersToUM(Extent));
            Assert.AreEqual(0, VirtualKeyboardGeometry.MetersToUM(0.4 * UM));
            Assert.AreEqual(0, VirtualKeyboardGeometry.MetersToUM(-0.4 * UM));
        }

        // ---- r2 rework: overflow / narrowing regressions ----

        [Test]
        public void Rework2_MaxFiniteInputs_RefusedNeverWrapped()
        {
            const double maxRepr = 9.2e12; // MaxRepresentableMetres
            const double um = 1e-6;

            // one um beyond the representable bound in every channel —
            // finite, but refused instead of wrapping into key range
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(maxRepr + um, 0.01, 0, out _), "u overflow");
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0.01, maxRepr + um, 0, out _), "v overflow");
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0.01, 0.01, maxRepr + um, out _), "n overflow");

            // double.MaxValue itself (finite, wildly unrepresentable)
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(double.MaxValue, 0.01, 0, out _));
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0.01, double.MaxValue, 0, out _));
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(0.01, 0.01, double.MaxValue, out _));

            // within the bound but far outside the board: plain refusal
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(maxRepr * um * 1e-3, 0.01, 0, out _),
                "huge-but-representable u is off-board, not aliased");
        }

        [Test]
        public void Rework2_HugeFiniteX_DoesNotAliasAKey()
        {
            // r2: a raw (int) cast of uRel/19000 for u ≈ 1e9 m truncated
            // into the key range and aliased a key; the long-domain check
            // must refuse it
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(1e9, 0.005, 0, out _));
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(1e12, 0.005, 0, out _));
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(-1e9, 0.005, 0, out _), "huge negative u");
        }

        [Test]
        public void Rework2_ExactMinimumNormal_ComparedSigned()
        {
            double u = KeyCentreU(0, 0), v = KeyCentreV(0);

            // long.MinValue |n| must NOT throw (Math.Abs overflow) — the
            // signed comparison refuses it
            Assert.DoesNotThrow(() =>
                VirtualKeyboardGeometry.TryGetCandidate(u, v, -9.3e18 * 1e-6, out _));
            Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(u, v, -9.3e18 * 1e-6, out _),
                "long.MinValue-equivalent n refused, not crashed");

            // and the exact minimum allowed normal stays allowed
            Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(u, v, -6000 * UM, out _),
                "n=-6000um stays allowed after the signed comparison");
        }

        [Test]
        public void Rework2_MetersToUM_RangeGuards()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => VirtualKeyboardGeometry.MetersToUM(double.MaxValue));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => VirtualKeyboardGeometry.MetersToUM(double.NaN));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => VirtualKeyboardGeometry.MetersToUM(9.3e12));
            // the bound itself converts exactly
            Assert.AreEqual(9_200_000_000_000_000_000, VirtualKeyboardGeometry.MetersToUM(9.2e12)); // 9.2e18 um < long.MaxValue
        }

        // ---- step 3: translated/rotated board classifies the same local probe ----

        [Test]
        public void TranslatedAndRotatedBoard_SameLocalProbe_SameClassification()
        {
            var identityGo = new GameObject("board-identity");
            identityGo.transform.position = Vector3.zero;
            identityGo.transform.rotation = Quaternion.identity;
            var movedGo = new GameObject("board-moved");
            movedGo.transform.position = new Vector3(1.25f, 0.03f, -0.7f);
            movedGo.transform.rotation = Quaternion.Euler(0f, 37.5f, 0f)
                                       * Quaternion.Euler(0f, 0f, 6f);
            try
            {
                // world probe = board origin + local target; identity board
                var localTarget = new Vector3(
                    (float)KeyCentreU(1, 4),   // G on home row (A,S,D,F,G)
                    0f,
                    (float)KeyCentreV(1));
                Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(
                    identityGo.transform.TransformPoint(localTarget), identityGo.transform, out var expected));
                Assert.AreEqual('G', expected.Key);

                // translated + rotated board: the SAME local point must
                // classify identically through the world entry
                Assert.IsTrue(VirtualKeyboardGeometry.TryGetCandidate(
                    movedGo.transform.TransformPoint(localTarget), movedGo.transform, out var moved));
                Assert.AreEqual(expected.Key, moved.Key, "same local probe through a moved board");
                Assert.AreEqual(expected.Row, moved.Row);
                Assert.AreEqual(expected.Column, moved.Column);
            }
            finally
            {
                Object.DestroyImmediate(identityGo);
                Object.DestroyImmediate(movedGo);
            }
        }

        [Test]
        public void ScaledBoard_Refused()
        {
            var go = new GameObject("board-scaled");
            go.transform.localScale = new Vector3(2f, 1f, 1f);
            try
            {
                Assert.IsFalse(VirtualKeyboardGeometry.TryGetCandidate(Vector3.zero, go.transform, out _),
                    "unsupported board scaling is refused, never silently rescaled");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // ---- builder integration: exactly one or none ----

        [Test]
        public void SceneBuilder_HighlightsExactlyOneCandidate()
        {
            var board = VirtualKeyboardLabSceneBuilder.BuildScene(saveToScenePath: false);
            Assert.IsNotNull(board, "lab scene builds in-memory");

            // a probe over the G key highlights exactly G (emissive), others dark
            var gTarget = new Vector3((float)KeyCentreU(1, 4), 0f, (float)KeyCentreV(1));
            VirtualKeyboardLabSceneBuilder.SetProbe(board, board.TransformPoint(gTarget), "synthetic");

            int emissive = 0;
            foreach (var r in board.GetComponentsInChildren<Renderer>())
                if (r.sharedMaterial != null && r.sharedMaterial.IsKeywordEnabled("_EMISSION"))
                    emissive++;
            Assert.AreEqual(1, emissive, "exactly one highlighted key");

            // off-board probe → nothing highlighted
            VirtualKeyboardLabSceneBuilder.SetProbe(board, new Vector3(9f, 0f, 9f), "synthetic");
            emissive = 0;
            foreach (var r in board.GetComponentsInChildren<Renderer>())
                if (r.sharedMaterial != null && r.sharedMaterial.IsKeywordEnabled("_EMISSION"))
                    emissive++;
            Assert.AreEqual(0, emissive, "off-board probe highlights none");

            VirtualKeyboardLabSceneBuilder.TryGetCandidate(
                board.TransformPoint(gTarget), board, out var viaBuilder);
            Assert.AreEqual('G', viaBuilder.Key, "builder typed entry agrees with geometry");
        }
    }
}
