using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Body;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H06-021: wrist-to-forearm continuity harness tests. Comparators:
    /// seated vs standing chains, left vs right. Fault families: seam breaks,
    /// bone-scale drift, handedness flips, deliberate discontinuities
    /// (tracking reset, hand swap), non-finite input.
    /// </summary>
    public class GLM_H06_021Tests
    {
        static WristArmInvariantHarness.Frame MakeChain(float wristX, float wristY, float wristZ, bool left, float bendSign)
        {
            var shoulder = new Vector3(left ? -0.18f : 0.18f, 0.45f, 0f);
            var elbow = shoulder + new Vector3(0f, -0.28f, 0.02f);
            var wrist = new Vector3(wristX, wristY, wristZ);
            return new WristArmInvariantHarness.Frame
            {
                Shoulder = shoulder,
                Elbow = elbow,
                Wrist = wrist,
                SolvedWrist = wrist,
                BendNormal = new Vector3(0f, 0f, bendSign * (left ? 1f : -1f)),
                LeftHanded = left,
            };
        }

        /// <summary>Rigidly translated chain: bone lengths preserved by construction.</summary>
        static WristArmInvariantHarness.Frame Translate(WristArmInvariantHarness.Frame f, Vector3 offset)
        {
            f.Shoulder += offset;
            f.Elbow += offset;
            f.Wrist += offset;
            f.SolvedWrist += offset;
            return f;
        }

        [Test]
        public void NominalSeatedChain_AllInvariantsHold()
        {
            var h = new WristArmInvariantHarness();
            var v0 = h.Push(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f));
            Assert.IsTrue(v0.Ok, v0.Code + " " + v0.Detail);

            // small tracked motion within every gate (1 cm, bone-length gate 1 cm)
            var v1 = h.Push(MakeChain(0.01f, 0.03f, 0.31f, left: true, bendSign: 1f));
            Assert.IsTrue(v1.Ok, v1.Code + " " + v1.Detail);
            Assert.AreEqual(2, h.FrameCount);
        }

        [Test]
        public void SeamBreak_IsReportedWithMachineReadableCode()
        {
            var h = new WristArmInvariantHarness();
            var f = MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f);
            f.SolvedWrist = f.Wrist + new Vector3(0.10f, 0f, 0f);   // 10 cm seam gap
            var v = h.Push(f);

            Assert.IsFalse(v.Ok);
            Assert.AreEqual(WristArmInvariantHarness.SeamDiscontinuous, v.Code);
            Assert.That(v.Detail, Does.Contain("0.1000"));
            // evidence line is machine-readable JSON
            string line = WristArmInvariantHarness.ToEvidenceLine(v);
            Assert.That(line, Does.Contain("\"code\":\"SEAM_DISCONTINUOUS\""));
            Assert.That(line, Does.Contain("\"ok\":false"));
        }

        [Test]
        public void BoneScaleDrift_IsDetected_NeverSilent()
        {
            var h = new WristArmInvariantHarness();
            h.Push(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f));

            // wrist pulled 3 cm farther with the elbow held: the forearm bone
            // silently scaled. SolvedWrist follows the wrist so the seam stays closed.
            var stretched = MakeChain(0f, 0.02f, 0.33f, left: true, bendSign: 1f);
            var v = h.Push(stretched);

            Assert.IsFalse(v.Ok);
            Assert.AreEqual(WristArmInvariantHarness.BoneLengthDrift, v.Code);
            Assert.That(v.Detail, Does.Contain("forearm 0.0235"), "the 3 cm pull reads as a 2.35 cm forearm length change");
        }

        [Test]
        public void HandSwap_FlipsBendPlane_AndIsDetected()
        {
            var h = new WristArmInvariantHarness();
            h.Push(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f));

            // same geometry, declared as the right hand: bend normal sign flips
            var swapped = MakeChain(0f, 0.02f, 0.30f, left: false, bendSign: 1f);
            var v = h.Push(swapped);

            Assert.IsFalse(v.Ok);
            Assert.AreEqual(WristArmInvariantHarness.HandednessFlip, v.Code);
            Assert.That(v.Detail, Does.Contain("left->right"));
        }

        [Test]
        public void TrackingReset_Jump_IsDetectedAsDeliberateDiscontinuity()
        {
            var h = new WristArmInvariantHarness();
            h.Push(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f));

            // tracking reset teleports the whole chain 50 cm (bone lengths intact)
            var v = h.Push(Translate(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f), new Vector3(0f, 0f, 0.50f)));

            Assert.IsFalse(v.Ok);
            Assert.AreEqual(WristArmInvariantHarness.DiscontinuityDetected, v.Code);
            Assert.That(v.Detail, Does.Contain("0.5000"));
        }

        [Test]
        public void SeatedVersusStanding_BothChainsHold()
        {
            foreach (var standing in new[] { false, true })
            {
                var h = new WristArmInvariantHarness();
                var shoulder = new Vector3(0.18f, standing ? 0.90f : 0.45f, 0f);
                var elbow = shoulder + new Vector3(0f, -0.28f, standing ? 0.05f : 0.02f);
                var wrist = elbow + new Vector3(0f, -0.24f, 0.26f);
                var f = new WristArmInvariantHarness.Frame
                {
                    Shoulder = shoulder,
                    Elbow = elbow,
                    Wrist = wrist,
                    SolvedWrist = wrist,
                    BendNormal = new Vector3(0f, 0f, -1f),
                    LeftHanded = false,
                };
                var v = h.Push(f);
                Assert.IsTrue(v.Ok, (standing ? "standing" : "seated") + ": " + v.Code + " " + v.Detail);
            }
        }

        [Test]
        public void ExtremeRom_BeyondReach_StillContinuitySafe()
        {
            var h = new WristArmInvariantHarness();
            h.Push(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f));

            // rigid 20-degree rotation about the shoulder axis: full arm
            // extension, bone lengths preserved, wrist far from its rest but
            // inside the deliberate-discontinuity gate (~0.20 m sweep)
            var rot = Quaternion.AngleAxis(20f, Vector3.right);
            var shoulder = new Vector3(-0.18f, 0.45f, 0f);
            var f = MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f);
            f.Elbow = shoulder + rot * (f.Elbow - shoulder);
            f.Wrist = shoulder + rot * (f.Wrist - shoulder);
            f.SolvedWrist = f.Wrist;
            var v = h.Push(f);

            Assert.IsTrue(v.Ok, v.Code + " " + v.Detail);
        }

        [Test]
        public void NonFiniteInput_IsRejectedTyped()
        {
            var h = new WristArmInvariantHarness();
            var bad = MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f);
            bad.Wrist = new Vector3(float.NaN, 0f, 0f);

            var v = h.Push(bad);
            Assert.IsFalse(v.Ok);
            Assert.AreEqual(WristArmInvariantHarness.InvalidInput, v.Code);
        }

        [Test]
        public void FirstPersonSleeveOcclusion_DoesNotBreakInvariants()
        {
            // the sleeve only changes what is visible, never the chain: a run
            // with occluded frames must hold every invariant
            var h = new WristArmInvariantHarness();
            for (int i = 0; i < 10; i++)
            {
                float wobble = Mathf.Sin(i * 0.1f) * 0.005f;
                var v = h.Push(MakeChain(wobble, 0.02f + wobble, 0.30f + wobble, left: true, bendSign: 1f));
                Assert.IsTrue(v.Ok, "frame " + i + ": " + v.Code + " " + v.Detail);
            }
            Assert.AreEqual(10, h.FrameCount);
        }

        // ---------- rework 2: real-component integration ----------

        // ---------- rework 3: solver-bool guard, real bend normal, rotational seam ----------

        [Test]
        public void Rework3_UnsolvedStruct_NeverConsumed()
        {
            var h = new WristArmInvariantHarness();
            // beyond-reach measurement: TrySolve clamps but reports unreachable;
            // ValidateChain must refuse typed WITHOUT consuming the struct
            var v = h.ValidateChain(
                new Vector3(0.18f, 0.45f, 0f),
                new Vector3(0.18f, 0.45f, 5.0f),   // 5 m away
                0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down);

            Assert.IsFalse(v.Ok);
            Assert.AreEqual(WristArmInvariantHarness.InvalidInput, v.Code);
            Assert.That(v.Detail, Does.Contain("SeatedArmSolver"));
            Assert.AreEqual(0, h.FrameCount, "an unsolved measurement pushes no frame");
        }

        [Test]
        public void Rework3_BendNormal_ComputedFromSolvedChainGeometry()
        {
            var h = new WristArmInvariantHarness();
            // solve the same reachable pose for left and right: the bend-plane
            // normals must be geometric mirrors (opposite X sign), not the
            // same constant vector for both sides
            // truly mirrored wrists: the right wrist is offset +0.05 X from its
            // shoulder, the left wrist -0.05 X from its (mirrored) shoulder
            var hR = new WristArmInvariantHarness();
            var hL = new WristArmInvariantHarness();
            var v1 = hR.ValidateChain(
                new Vector3(0.18f, 0.45f, 0f), new Vector3(0.23f, 0.05f, 0.30f),
                0.30f, 0.28f, SeatedHandSide.Right, Vector3.down);
            var f1 = hR.LastFrame.Value;
            var v2 = hL.ValidateChain(
                new Vector3(-0.18f, 0.45f, 0f), new Vector3(-0.23f, 0.05f, 0.30f),
                0.30f, 0.28f, SeatedHandSide.Left, Vector3.down);
            var f2 = hL.LastFrame.Value;

            Assert.IsTrue(v1.Ok && v2.Ok);
            // with a down pole the mirrored wrists produce mirrored Z and
            // same-sign X — both facts only hold for REAL chain geometry
            Assert.That(f1.BendNormal.z * f2.BendNormal.z, Is.LessThan(0f),
                "mirrored wrists must have mirrored bend-normal Z (real geometry, not a constant)");
            Assert.That(f1.BendNormal.x * f2.BendNormal.x, Is.GreaterThan(0f),
                "the X component is shared for a down pole (geometry fact, not a constant)");
        }

        [Test]
        public void Rework3_RotationalSeam_MeasuredAndGated()
        {
            var h = new WristArmInvariantHarness();
            bool solved = WristArmInvariantHarness.MeasureSeam(
                new Vector3(0.18f, 0.45f, 0f), new Vector3(0.18f, 0.05f, 0.30f),
                0.30f, 0.28f, SeatedHandSide.Right, Vector3.down,
                out _, out var verdict);

            Assert.IsTrue(solved, verdict.Code + " " + verdict.Detail);
            Assert.That(verdict.Detail, Does.Contain("rotational seam"),
                "the verdict reports the rotational seam explicitly");
        }

        [Test]
        public void Rework2_MeasureSeam_Unreachable_IsTypedRefused()
        {
            var h = new WristArmInvariantHarness();
            bool solved = WristArmInvariantHarness.MeasureSeam(
                new Vector3(0.18f, 0.45f, 0f),
                new Vector3(0.18f, 0.45f, 5.0f),        // 5 m away: beyond reach
                0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down,
                out _, out var verdict);

            Assert.IsFalse(solved);
            Assert.AreEqual(WristArmInvariantHarness.InvalidInput, verdict.Code,
                "a beyond-reach wrist is a typed solver refusal, not a fabricated seam");
            Assert.That(verdict.Detail, Does.Contain("beyond reach"),
                "the verdict reports the clamped excess separation");
        }

        [Test]
        public void Rework2_ValidateChain_FeedsRealSolverSolution()
        {
            var h = new WristArmInvariantHarness();
            var v = h.ValidateChain(
                new Vector3(0.18f, 0.45f, 0f),
                new Vector3(0.18f, 0.05f, 0.30f),
                0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down);

            Assert.IsTrue(v.Ok, v.Code + " " + v.Detail);
            Assert.AreEqual(1, h.FrameCount, "the chain frame was pushed through the invariant set");
        }

        [Test]
        public void Rework2_ReplayPoseMatrix_DeterministicAndTyped()
        {
            var h1 = new WristArmInvariantHarness();
            var h2 = new WristArmInvariantHarness();
            var reaches = new[] { 0.25f, 0.5f, 0.75f, 2.5f };   // 2.5 = beyond reach
            var laterals = new[] { -0.05f, 0f, 0.05f };

            var run1 = h1.ReplayPoseMatrix(new Vector3(0.18f, 0.45f, 0f),
                0.30f, 0.28f, SeatedHandSide.Right, Vector3.down, reaches, laterals);
            var run2 = h2.ReplayPoseMatrix(new Vector3(0.18f, 0.45f, 0f),
                0.30f, 0.28f, SeatedHandSide.Right, Vector3.down, reaches, laterals);

            Assert.AreEqual(reaches.Length * laterals.Length, run1.Count, "full matrix replayed");
            for (int i = 0; i < run1.Count; i++)
            {
                Assert.AreEqual(run1[i].Ok, run2[i].Ok, "verdict " + i + " replays identically");
                Assert.AreEqual(run1[i].Code, run2[i].Code, "verdict " + i + " code replays identically");
            }

            // fault family retained: extreme-reach cells are typed-refused
            Assert.That(run1, Has.Some.Matches<WristArmInvariantHarness.Verdict>(
                v => !v.Ok), "the matrix includes beyond-reach cells the solver clamps and refuses");
        }

        [Test]
        public void EvidenceLine_AllVerdictsMachineReadable()
        {
            var h = new WristArmInvariantHarness();
            h.Push(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f));
            h.Push(Translate(MakeChain(0f, 0.02f, 0.30f, left: true, bendSign: 1f), new Vector3(0.6f, 0f, 0f)));

            foreach (var v in h.Verdicts)
            {
                string line = WristArmInvariantHarness.ToEvidenceLine(v);
                Assert.That(line.StartsWith("{\"frame\":"), Is.True);
                Assert.That(line, Does.Contain("\"code\":\""));
            }
        }

        // ---------- rework 5: real ElenaWristAligner chain measurement ----------

        List<GameObject> _rigObjects;

        [TearDown]
        public void TearDown_RigCleanup()
        {
            if (_rigObjects == null) return;
            foreach (var go in _rigObjects)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _rigObjects.Clear();
        }

        GameObject Track(GameObject go)
        {
            if (_rigObjects == null) _rigObjects = new List<GameObject>();
            _rigObjects.Add(go);
            return go;
        }

        /// <summary>
        /// Build a synthetic Elena right-hand rig: body wrist bone + finger
        /// bases (bind pose, untouched by the aligner) and a misaligned hand
        /// instance parented under the wrist bone with the canonical Elena
        /// landmark names. Returns the created hand root.
        /// </summary>
        GameObject BuildRig(Vector3 wristBoneWorldPosition, Quaternion wristBoneWorldRotation,
            out Transform wristBone, out Transform bodyMiddle, out Transform bodyIndex,
            out Transform landmark, out Transform handMiddle, out Transform handIndex)
        {
            var body = Track(new GameObject("body"));

            wristBone = Track(new GameObject("hand_r")).transform;
            wristBone.transform.SetParent(body.transform, false);
            wristBone.transform.position = wristBoneWorldPosition;
            wristBone.transform.rotation = wristBoneWorldRotation;

            bodyMiddle = Track(new GameObject("middle_01_r")).transform;
            bodyMiddle.SetParent(wristBone.transform, false);
            bodyMiddle.localPosition = new Vector3(0.01f, 0.02f, 0.12f);
            bodyIndex = Track(new GameObject("index_01_r")).transform;
            bodyIndex.SetParent(wristBone.transform, false);
            bodyIndex.localPosition = new Vector3(-0.03f, 0.01f, 0.10f);

            var handRoot = Track(new GameObject("ElenaHand_R"));
            handRoot.transform.SetParent(wristBone.transform, false);
            // deliberately wrong initial fit: offset, misrotated, wrong scale
            handRoot.transform.localPosition = new Vector3(0.30f, 0.50f, -0.20f);
            handRoot.transform.localRotation = Quaternion.Euler(40f, 30f, 10f);
            handRoot.transform.localScale = Vector3.one * 3f;

            landmark = Track(new GameObject("hand.R_02")).transform;
            landmark.SetParent(handRoot.transform, false);           // local zero: wrist pivot
            handMiddle = Track(new GameObject("middle_01.R_025")).transform;
            handMiddle.SetParent(handRoot.transform, false);
            handMiddle.localPosition = new Vector3(0.01f, 0.02f, 0.12f);
            handIndex = Track(new GameObject("index_01.R_017")).transform;
            handIndex.SetParent(handRoot.transform, false);
            handIndex.localPosition = new Vector3(-0.03f, 0.01f, 0.10f);
            var handTip = Track(new GameObject("middle_tip.R_045")).transform;
            handTip.SetParent(handRoot.transform, false);
            handTip.localPosition = new Vector3(0.01f, 0.03f, 0.24f);
            return handRoot;
        }

        void Measure(
            Transform wristBone, Transform bodyMiddle, Transform bodyIndex,
            Transform landmark, Transform handMiddle, Transform handIndex,
            ElenaWristAligner aligner, Vector3 shoulder, Vector3 measuredWrist,
            out WristArmInvariantHarness.Verdict verdict)
        {
            WristArmInvariantHarness.MeasureAlignerChain(
                wristBone, bodyMiddle, bodyIndex,
                landmark, handMiddle, handIndex, aligner,
                shoulder, measuredWrist, 0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down,
                0.02f, 10f, out verdict);
        }

        [Test]
        public void Rework5_RealAlignerChain_MatchesIndependentBoundPose()
        {
            var shoulder = new Vector3(0.18f, 0.45f, 0f);
            var measuredWrist = shoulder + new Vector3(0f, -0.40f, 0.28f);
            SeatedArmSolver.TrySolve(shoulder, measuredWrist, 0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down, out var solution);
            var solvedWrist = solution.SolvedWristPositionMeters;

            Transform wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex;
            var handRoot = BuildRig(solvedWrist, Quaternion.Euler(30f, 25f, 0f),
                out wristBone, out bodyMiddle, out bodyIndex,
                out landmark, out handMiddle, out handIndex);

            var aligner = handRoot.AddComponent<ElenaWristAligner>();
            aligner.Configure(false, wristBone.root);
            aligner.toleranceMeters = 0.02f;

            Measure(wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex,
                aligner, shoulder, measuredWrist, out var v);
            Assert.IsTrue(v.Ok, v.Code + " " + v.Detail);
            Assert.AreEqual(WristArmInvariantHarness.Ok, v.Code);
            Assert.That(Vector3.Distance(landmark.position, solvedWrist), Is.LessThan(0.02f),
                "the real aligner path landed the hand landmark on the solver endpoint");

            // the real AlignNow output matches the INDEPENDENT bound-pose
            // composition (body bones untouched by the aligner), q/-q safe
            var expected = WristArmInvariantHarness.PalmFrame(
                wristBone.position, bodyMiddle.position, bodyIndex.position);
            var actual = WristArmInvariantHarness.PalmFrame(
                landmark.position, handMiddle.position, handIndex.position);
            Assert.That(WristArmInvariantHarness.QuaternionAngleDeg(expected, actual),
                Is.LessThan(0.5f), "measured palm frame must match the independent bind-pose composition");
        }

        [Test]
        public void Rework5_QuaternionComparator_QAndMinusQAreEquivalent()
        {
            var q = Quaternion.Euler(30f, 25f, 0f);
            var negated = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            Assert.AreEqual(0f, WristArmInvariantHarness.QuaternionAngleDeg(q, negated), 1e-3f,
                "-q is the same physical rotation (double cover)");
            Assert.AreEqual(0f, WristArmInvariantHarness.QuaternionAngleDeg(q, q), 1e-6f);
            Assert.That(WristArmInvariantHarness.QuaternionAngleDeg(q, Quaternion.Euler(55f, 25f, 0f)),
                Is.GreaterThan(1f), "a genuinely different rotation is not collapsed to zero");
        }

        [Test]
        public void Rework5_InjectedForearmTwist_MustFailMeasure()
        {
            var shoulder = new Vector3(0.18f, 0.45f, 0f);
            var measuredWrist = shoulder + new Vector3(0f, -0.40f, 0.28f);
            SeatedArmSolver.TrySolve(shoulder, measuredWrist, 0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down, out var solution);

            Transform wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex;
            var handRoot = BuildRig(solution.SolvedWristPositionMeters, Quaternion.Euler(30f, 25f, 0f),
                out wristBone, out bodyMiddle, out bodyIndex,
                out landmark, out handMiddle, out handIndex);

            var aligner = handRoot.AddComponent<ElenaWristAligner>();
            aligner.Configure(false, wristBone.root);

            Measure(wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex,
                aligner, shoulder, measuredWrist, out var baseline);
            Assert.IsTrue(baseline.Ok, baseline.Code + " " + baseline.Detail);

            // document the old measure's blind spot: a twist AROUND the
            // forearm axis does not move the forearm direction...
            float foreAngleBefore = Vector3.Angle(
                (handMiddle.position - landmark.position).normalized, Vector3.down);
            Vector3 twistAxis = (handMiddle.position - landmark.position).normalized;
            handRoot.transform.RotateAround(landmark.position, twistAxis, 25f);
            float foreAngleAfter = Vector3.Angle(
                (handMiddle.position - landmark.position).normalized, Vector3.down);
            Assert.That(Mathf.Abs(foreAngleAfter - foreAngleBefore), Is.LessThan(1f),
                "twist around the forearm axis is invisible to a direction-vs-down measure");

            // ...but the full-frame q/-q composition compare MUST detect it
            Measure(wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex,
                aligner, shoulder, measuredWrist, out var twisted);
            Assert.IsFalse(twisted.Ok, "an injected forearm twist must fail the chain measure");
            Assert.AreEqual(WristArmInvariantHarness.RotationalSeamExceeded, twisted.Code);
        }

        [Test]
        public void Rework5_InjectedOffset_MustFailMeasure()
        {
            var shoulder = new Vector3(0.18f, 0.45f, 0f);
            var measuredWrist = shoulder + new Vector3(0f, -0.40f, 0.28f);
            SeatedArmSolver.TrySolve(shoulder, measuredWrist, 0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down, out var solution);

            Transform wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex;
            var handRoot = BuildRig(solution.SolvedWristPositionMeters, Quaternion.Euler(30f, 25f, 0f),
                out wristBone, out bodyMiddle, out bodyIndex,
                out landmark, out handMiddle, out handIndex);

            var aligner = handRoot.AddComponent<ElenaWristAligner>();
            aligner.Configure(false, wristBone.root);

            Measure(wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex,
                aligner, shoulder, measuredWrist, out var baseline);
            Assert.IsTrue(baseline.Ok, baseline.Code + " " + baseline.Detail);

            // inject the offset on the BODY wrist bone — the aligner's own
            // target. AlignNow self-heals offsets applied to the HAND root
            // (that is its job), so a hand-side injection would be healed, not
            // detected. A body-side shift instead detaches the true wrist from
            // the arm-solver endpoint: the aligner follows the moved bone, the
            // solver endpoint does not, and the positional seam must break.
            wristBone.position += new Vector3(0f, 0.05f, 0f);
            Measure(wristBone, bodyMiddle, bodyIndex, landmark, handMiddle, handIndex,
                aligner, shoulder, measuredWrist, out var shifted);
            Assert.IsFalse(shifted.Ok, "an injected body-side offset must fail the chain measure");
            Assert.AreEqual(WristArmInvariantHarness.SeamDiscontinuous, shifted.Code);
            Assert.That(Vector3.Distance(landmark.position, solution.SolvedWristPositionMeters),
                Is.GreaterThan(0.02f), "the seam really is broken (aligner followed the moved bone)");
        }

        [Test]
        public void Rework5_AlignerRefusal_IsTypedNotMasked()
        {
            var shoulder = new Vector3(0.18f, 0.45f, 0f);
            var measuredWrist = shoulder + new Vector3(0f, -0.40f, 0.28f);
            SeatedArmSolver.TrySolve(shoulder, measuredWrist, 0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down, out var solution);

            // hand root NOT on the wrist-bone parent chain: the aligner's own
            // gate refuses the fit; the measure surfaces it typed, never masked
            var body = Track(new GameObject("body"));
            var wristBone = Track(new GameObject("hand_r")).transform;
            wristBone.SetParent(body.transform, false);
            wristBone.position = solution.SolvedWristPositionMeters;
            wristBone.rotation = Quaternion.Euler(30f, 25f, 0f);
            var bodyMiddleT = Track(new GameObject("middle_01_r")).transform;
            bodyMiddleT.SetParent(wristBone.transform, false);
            bodyMiddleT.localPosition = new Vector3(0.01f, 0.02f, 0.12f);
            var bodyIndexT = Track(new GameObject("index_01_r")).transform;
            bodyIndexT.SetParent(wristBone.transform, false);
            bodyIndexT.localPosition = new Vector3(-0.03f, 0.01f, 0.10f);

            var orphanHand = Track(new GameObject("ElenaHand_R"));   // sibling, not child
            orphanHand.transform.SetParent(body.transform, false);
            var landmarkT = Track(new GameObject("hand.R_02")).transform;
            landmarkT.SetParent(orphanHand.transform, false);
            var handMiddleT = Track(new GameObject("middle_01.R_025")).transform;
            handMiddleT.SetParent(orphanHand.transform, false);
            handMiddleT.localPosition = new Vector3(0.01f, 0.02f, 0.12f);
            var handIndexT = Track(new GameObject("index_01.R_017")).transform;
            handIndexT.SetParent(orphanHand.transform, false);
            handIndexT.localPosition = new Vector3(-0.03f, 0.01f, 0.10f);

            var aligner = orphanHand.AddComponent<ElenaWristAligner>();
            aligner.Configure(false, body.transform);

            bool ok = WristArmInvariantHarness.MeasureAlignerChain(
                wristBone, bodyMiddleT, bodyIndexT,
                landmarkT, handMiddleT, handIndexT, aligner,
                shoulder, measuredWrist, 0.30f, 0.28f,
                SeatedHandSide.Right, Vector3.down, 0.02f, 10f, out var v);
            Assert.IsFalse(ok, "a refused aligner fit must fail the chain measure");
            Assert.AreEqual(WristArmInvariantHarness.AlignerRefused, v.Code);
        }
    }
}
