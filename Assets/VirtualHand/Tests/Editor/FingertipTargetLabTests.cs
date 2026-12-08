// Task-owned H05-104 tests: the interactive fingertip-target lab.
// Synthetic straight-chain fixtures for the lab semantics (target
// set/move/clear, per-finger independence, refusal propagation, mode
// preservation) plus the real scene-builder build for the merged baseline.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipTargetLabTests
    {
        static readonly string[] Fingers =
            { "thumb", "index", "middle", "ring", "pinky" };

        static ElenaNativeRigProfile StraightProfile()
        {
            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            var bones = new System.Collections.Generic.List<ElenaNativeRigProfile.NativeBone>();
            foreach (var finger in Fingers)
            {
                for (int k = 1; k <= 3; k++)
                {
                    string parent = k == 1 ? "root" : $"root/{finger}_0{k - 1}.R";
                    bones.Add(new ElenaNativeRigProfile.NativeBone
                    {
                        path = $"{parent}/{finger}_0{k}.R",
                        name = $"{finger}_0{k}.R",
                    });
                }
            }
            profile.bones = bones.ToArray();
            return profile;
        }

        static GameObject StraightRig()
        {
            var root = new GameObject("root");
            foreach (var finger in Fingers)
            {
                Transform parent = root.transform;
                for (int k = 1; k <= 3; k++)
                {
                    var bone = new GameObject($"{finger}_0{k}.R");
                    bone.transform.SetParent(parent, false);
                    bone.transform.localPosition = k == 1
                        ? Vector3.zero
                        : new Vector3(0.1f, 0f, 0f);
                    parent = bone.transform;
                }
                var end = new GameObject($"{finger}_03.R_end");
                end.transform.SetParent(parent, false);
                end.transform.localPosition = new Vector3(0.1f, 0f, 0f);
            }
            return root;
        }

        static GameObject SpreadRig()
        {
            var root = new GameObject("root");
            var wrist = new GameObject("hand.R_02");
            wrist.transform.SetParent(root.transform, false);
            Vector3[] mcpPositions =
            {
                new Vector3(0.06f, 0f, 0.06f),
                new Vector3(0.10f, 0f, 0.03f),
                new Vector3(0.10f, 0f, 0.01f),
                new Vector3(0.10f, 0f, -0.01f),
                new Vector3(0.10f, 0f, -0.03f),
            };
            for (int digit = 0; digit < Fingers.Length; digit++)
            {
                Transform parent = root.transform;
                for (int k = 1; k <= 3; k++)
                {
                    var bone = new GameObject($"{Fingers[digit]}_0{k}.R");
                    bone.transform.SetParent(parent, false);
                    bone.transform.localPosition = k == 1
                        ? mcpPositions[digit] : new Vector3(0.1f, 0f, 0f);
                    parent = bone.transform;
                }
                var end = new GameObject($"{Fingers[digit]}_03.R_end");
                end.transform.SetParent(parent, false);
                end.transform.localPosition = new Vector3(0.1f, 0f, 0f);
            }
            return root;
        }

        static GameObject ThumbOppositionRig()
        {
            var root = SpreadRig();
            var thumbBase = new GameObject("thumb_base.R_03");
            thumbBase.transform.SetParent(root.transform, false);
            thumbBase.transform.localPosition = new Vector3(0f, 0f, 0.1f);
            Transform thumbMcp = root.transform.Find("thumb_01.R");
            thumbMcp.SetParent(thumbBase.transform, false);
            thumbMcp.localPosition = new Vector3(0.06f, 0f, 0.08f);
            return root;
        }

        FingertipIkPoseProvider StraightProvider(out GameObject rig)
        {
            rig = StraightRig();
            return FingertipIkPoseProvider.BuildFromProfile(
                StraightProfile(), rig.transform, "R", null);
        }

        [Test]
        public void IdentityOnlySyntheticProfileRetainsGenericFingerFk()
        {
            var rig = StraightRig();
            var profile = StraightProfile();
            try
            {
                foreach (var bone in profile.bones)
                {
                    bone.openLocal = Quaternion.identity;
                    bone.closedLocal = Quaternion.identity;
                }

                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, rig.transform, "R", null);

                Assert.That(provider.DofCount, Is.EqualTo(15),
                    "identity-only synthetic profiles have no native control deltas and use the generic solver model");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rig);
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void DlsLinearSolve_UsesTheSwappedPivotRow()
        {
            // This symmetric positive-definite system requires a first-column
            // row pivot. Its exact solution is [1, -1].
            var augmented = new float[2, 3];
            var solution = new float[2];
            bool solved = FingertipIkPoseProvider.SolveSymmetric(
                new[] { 1f, 2f, 2f, 10f }, new[] { -1f, -8f },
                2, augmented, solution);

            Assert.That(solved, Is.True);
            Assert.That(solution[0], Is.EqualTo(1f).Within(1e-6f));
            Assert.That(solution[1], Is.EqualTo(-1f).Within(1e-6f));
        }

        [Test]
        public void Provider_UsesEndMarkerAsTipAndAddsDistalFlexionDof()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                Assert.That(provider.TipBindPosition(1).x,
                    Is.EqualTo(0.3f).Within(1e-6f),
                    "the true tip includes the *_03.R_end offset");
                Assert.That(provider.DofCount, Is.EqualTo(15),
                    "the five terminal joints each contribute a distal flexion DOF");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Provider_UsesPalmNormalForSpreadAndMapsNeutralAtHalfControl()
        {
            var rig = SpreadRig();
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    StraightProfile(), rig.transform, "R", null, maxSpreadDeg: 10f);
                Assert.That(provider.DofCount, Is.EqualTo(19),
                    "native wrist and endpoint geometry adds four non-thumb spread DOFs");

                Vector3 mcp = rig.transform.InverseTransformPoint(
                    rig.transform.Find("index_01.R").position);
                Vector3 target = mcp + Quaternion.AngleAxis(
                    5f, Vector3.down) * (provider.TipBindPosition(1) - mcp);
                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget { Digit = 1, Position = target },
                }, null);

                Assert.That(result.Tips[0].Reached, Is.True,
                    "a target produced by the modeled spread axis should be reachable");
                Assert.That(result.Controls[7], Is.EqualTo(0.75f).Within(0.02f),
                    "5 degrees within a -10..+10 degree spread ROM maps to 0.75");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Provider_RebuildsThumbOppositionFromCurrentIndexPose()
        {
            var rig = ThumbOppositionRig();
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    StraightProfile(), rig.transform, "R", null,
                    maxSpreadDeg: 10f, thumbOppositionStrength: 1f);
                Assert.That(provider.DofCount, Is.EqualTo(20),
                    "wrist/end markers add four spread DOFs and a thumb-base opposition DOF");

                Vector3 pivot = rig.transform.InverseTransformPoint(
                    rig.transform.Find("thumb_base.R_03").position);
                Vector3 thumbVector = provider.TipBindPosition(0) - pivot;
                Vector3 indexMcp = rig.transform.InverseTransformPoint(
                    rig.transform.Find("index_01.R").position);
                Vector3 indexTipBind = provider.TipBindPosition(1);
                // This fixture's native index spread axis is -Y. Build the
                // target from the current 10-degree spread pose, not bind pose.
                Vector3 indexTip = indexMcp + Quaternion.AngleAxis(
                    10f, Vector3.down) * (indexTipBind - indexMcp);
                Quaternion align = Quaternion.FromToRotation(
                    thumbVector, indexTip - pivot);
                align.ToAngleAxis(out float alignDeg, out Vector3 axis);
                Vector3 target = pivot + Quaternion.AngleAxis(
                    alignDeg * 0.5f, axis) * thumbVector;
                var currentControls = new float[20];
                for (int c = 3; c < currentControls.Length; c += 4)
                    currentControls[c] = 0.5f;
                currentControls[7] = 1f; // index spread is already active

                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget { Digit = 0, Position = target },
                }, currentControls);

                Assert.That(result.Tips[0].Reached, Is.True,
                    "a target along the native thumb alignment arc should be reachable");
                Assert.That(result.Controls[3], Is.EqualTo(0.75f).Within(0.02f),
                    "half opposition angle maps to a centered control value of 0.75");
                Assert.That(result.Controls[7], Is.EqualTo(1f).Within(1e-6f),
                    "untargeted current index spread is preserved");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Provider_AnchorsThumbOppositionToLiveIndexEndpointWhenEnabled()
        {
            var rig = ThumbOppositionRig();
            try
            {
                var profile = StraightProfile();
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, rig.transform, "R", null,
                    maxSpreadDeg: 10f, thumbOppositionStrength: 1f,
                    useLiveIndexEndpointReadback: true);
                rig.transform.Find("index_01.R").localRotation =
                    Quaternion.AngleAxis(8f, Vector3.down);

                Vector3 pivot = rig.transform.InverseTransformPoint(
                    rig.transform.Find("thumb_base.R_03").position);
                Vector3 thumbVector = provider.TipBindPosition(0) - pivot;
                Vector3 liveIndexTip = rig.transform.InverseTransformPoint(
                    rig.transform.Find("index_03.R_end").position);
                Quaternion expectedAlignment = Quaternion.FromToRotation(
                    thumbVector, liveIndexTip - pivot);
                expectedAlignment.ToAngleAxis(
                    out float expectedLimitDeg, out Vector3 expectedAxis);

                var currentControls = new float[20];
                for (int c = 3; c < currentControls.Length; c += 4)
                    currentControls[c] = 0.5f;
                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget
                    { Digit = 0, Position = provider.TipBindPosition(0) },
                }, currentControls);

                Assert.That(result.UsedLiveIndexEndpointReadback, Is.True,
                    "the opt-in path must report its software rig endpoint readback");
                Assert.That(Vector3.Dot(
                        result.ThumbOppositionAxisRoot, expectedAxis.normalized),
                    Is.GreaterThan(0.999f),
                    "the opposition axis follows the current index endpoint");
                Assert.That(result.ThumbOppositionLimitRad,
                    Is.EqualTo(expectedLimitDeg * Mathf.Deg2Rad).Within(0.01f),
                    "the modeled opposition limit uses the live endpoint alignment");

                var defaultProvider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, rig.transform, "R", null,
                    maxSpreadDeg: 10f, thumbOppositionStrength: 1f);
                var defaultResult = defaultProvider.SolveTargets(new[]
                {
                    new FingertipIkTarget
                    { Digit = 0, Position = defaultProvider.TipBindPosition(0) },
                }, currentControls);
                Assert.That(defaultResult.UsedLiveIndexEndpointReadback, Is.False,
                    "providers keep the existing modeled-only default");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Provider_CalibratesLiveTipBaselinesAndSkipsAlreadyReachedSolve()
        {
            var rig = StraightRig();
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    StraightProfile(), rig.transform, "R", null,
                    calibrateLiveFingertipEndpoints: true);
                Transform indexTip = rig.transform.Find("index_03.R_end");
                Transform middleTip = rig.transform.Find("middle_03.R_end");
                Vector3 indexOriginalLocalPosition = indexTip.localPosition;
                Vector3 middleOriginalLocalPosition = middleTip.localPosition;
                indexTip.localPosition += new Vector3(0.02f, 0.01f, 0f);
                middleTip.localPosition += new Vector3(-0.01f, 0.015f, 0f);

                var currentControls = new float[20];
                for (int c = 3; c < currentControls.Length; c += 4)
                    currentControls[c] = 0.5f;
                Vector3 indexTarget = rig.transform.InverseTransformPoint(indexTip.position);
                Vector3 middleTarget = rig.transform.InverseTransformPoint(middleTip.position);
                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget { Digit = 1, Position = indexTarget },
                    new FingertipIkTarget { Digit = 2, Position = middleTarget },
                }, currentControls);

                Assert.That(result.UsedLiveFingertipEndpointCalibration, Is.True);
                Assert.That(result.LiveFingertipEndpointReadbackCount, Is.EqualTo(5));
                Assert.That(result.AllReached, Is.True,
                    "the current actual tip positions should match their calibrated FK baseline");
                Assert.That(result.IterationsUsed, Is.Zero,
                    "an already-reached target must skip the DLS restart and iteration loop");
                Assert.That(Vector3.Distance(result.Tips[0].AchievedPosition, indexTarget),
                    Is.LessThan(1e-6f));
                Assert.That(Vector3.Distance(result.Tips[1].AchievedPosition, middleTarget),
                    Is.LessThan(1e-6f));

                indexTip.localPosition = indexOriginalLocalPosition;
                middleTip.localPosition = middleOriginalLocalPosition;
                var restored = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget
                    { Digit = 1, Position = provider.TipBindPosition(1) },
                    new FingertipIkTarget
                    { Digit = 2, Position = provider.TipBindPosition(2) },
                }, currentControls);
                Assert.That(restored.AllReached, Is.True,
                    "a later solve must discard the previous frame's endpoint offsets");
                Assert.That(restored.IterationsUsed, Is.Zero);
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Provider_CalibratesThumbAfterLiveIndexOppositionRebuild()
        {
            var rig = ThumbOppositionRig();
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    StraightProfile(), rig.transform, "R", null,
                    maxSpreadDeg: 10f, thumbOppositionStrength: 1f,
                    useLiveIndexEndpointReadback: true,
                    calibrateLiveFingertipEndpoints: true);
                rig.transform.Find("index_01.R").localRotation =
                    Quaternion.AngleAxis(8f, Vector3.down);
                rig.transform.Find("thumb_base.R_03").localRotation =
                    Quaternion.AngleAxis(12f, Vector3.up);
                Transform thumbTip = rig.transform.Find("thumb_03.R_end");
                var currentControls = new float[20];
                for (int c = 3; c < currentControls.Length; c += 4)
                    currentControls[c] = 0.5f;
                currentControls[3] = 0.75f;
                Vector3 target = rig.transform.InverseTransformPoint(thumbTip.position);

                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget { Digit = 0, Position = target },
                }, currentControls);

                Assert.That(result.UsedLiveIndexEndpointReadback, Is.True);
                Assert.That(result.UsedLiveFingertipEndpointCalibration, Is.True);
                Assert.That(result.LiveFingertipEndpointReadbackCount, Is.EqualTo(5));
                Assert.That(result.Tips[0].Reached, Is.True);
                Assert.That(result.Tips[0].ResidualM, Is.LessThan(1e-6f));
                Assert.That(result.IterationsUsed, Is.Zero);
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Provider_SolvesSimultaneousThumbAndIndexTargetsWithSpreadCoupling()
        {
            var rig = ThumbOppositionRig();
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    StraightProfile(), rig.transform, "R", null,
                    maxSpreadDeg: 10f, thumbOppositionStrength: 1f);
                Vector3 pivot = rig.transform.InverseTransformPoint(
                    rig.transform.Find("thumb_base.R_03").position);
                Vector3 thumbVector = provider.TipBindPosition(0) - pivot;
                Vector3 indexMcp = rig.transform.InverseTransformPoint(
                    rig.transform.Find("index_01.R").position);
                Vector3 indexTip = indexMcp + Quaternion.AngleAxis(
                    10f, Vector3.down) *
                    (provider.TipBindPosition(1) - indexMcp);
                Quaternion align = Quaternion.FromToRotation(
                    thumbVector, indexTip - pivot);
                align.ToAngleAxis(out float alignDeg, out Vector3 axis);
                Vector3 thumbTarget = pivot + Quaternion.AngleAxis(
                    alignDeg * 0.5f, axis) * thumbVector;

                var currentControls = new float[20];
                for (int c = 3; c < currentControls.Length; c += 4)
                    currentControls[c] = 0.5f;
                currentControls[7] = 0f; // start spread opposite the target

                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget
                    { Digit = 0, Position = thumbTarget },
                    new FingertipIkTarget
                    { Digit = 1, Position = indexTip },
                }, currentControls);

                Assert.That(result.AllReached, Is.True,
                    "thumb opposition and index spread must converge together");
                Assert.That(result.Tips.Length, Is.EqualTo(2));
                Assert.That(result.Tips[0].ResidualM, Is.LessThan(1e-4f));
                Assert.That(result.Tips[1].ResidualM, Is.LessThan(1e-4f));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void SetTarget_Reaches_AndResidualIsReported()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                var result = lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));
                Assert.That(result, Is.Not.Null);
                Assert.That(result.AllReached, Is.True,
                    "a mid-reach target is reached");
                Assert.That(lab.LastStatuses.Count, Is.EqualTo(1));
                Assert.That(lastStatus(lab).ResidualM, Is.LessThan(1e-3f));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void ActualReadback_RecordsRealEndpointAndRejectsForeignTransforms()
        {
            var provider = StraightProvider(out var rig);
            var foreignRoot = new GameObject("foreign endpoint root");
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                Transform endpoint = rig.transform.Find(
                    "index_01.R/index_02.R/index_03.R/index_03.R_end");
                Assert.That(endpoint, Is.Not.Null);
                lab.SetTarget(1, lab.CurlPlaneTargetWorld(1, 0.002f));
                FingertipTargetStatus status = lab.LastStatuses[0];
                Assert.That(status.ActualAvailable, Is.False,
                    "predicted reach is not reported as an actual bone readback");

                Assert.That(lab.CaptureActualReadback(1, endpoint, 17, 2.5d), Is.True);
                Assert.That(status.ActualAvailable, Is.True);
                Assert.That(status.ActualPositionWorldM, Is.EqualTo(endpoint.position));
                Assert.That(status.ActualResidualM, Is.EqualTo(
                    Vector3.Distance(status.TargetPositionWorldM, endpoint.position)).Within(1e-6f));
                Assert.That(status.ActualReached, Is.False);
                Assert.That(status.ActualToleranceM, Is.EqualTo(provider.ToleranceM));
                Assert.That(status.ActualFrame, Is.EqualTo(17));
                Assert.That(status.ActualTimestampS, Is.EqualTo(2.5d));
                Assert.That(status.ActualSource, Is.EqualTo("ELENA_TRANSFORM_READBACK"));
                Assert.That(lab.CaptureActualReadback(1,
                    foreignRoot.transform, 18, 2.6d), Is.False,
                    "a Transform outside the lab's real rig is rejected");
                Assert.That(status.ActualAvailable, Is.False,
                    "rejected readback clears stale actual values");
                Assert.That(status.ActualFrame, Is.EqualTo(-1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(foreignRoot);
                UnityEngine.Object.DestroyImmediate(rig);
            }
        }

        [Test]
        public void SolverFrameConversionsAndReachUseMetersForScaledRig()
        {
            var rig = StraightRig();
            var profile = StraightProfile();
            try
            {
                rig.transform.position = new Vector3(0.4f, -0.2f, 0.7f);
                rig.transform.rotation = Quaternion.Euler(17f, 31f, -12f);
                rig.transform.localScale = Vector3.one * 0.1f;
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, rig.transform, "R", null);
                Transform endpoint = rig.transform.Find(
                    "index_01.R/index_02.R/index_03.R/index_03.R_end");
                Assert.That(endpoint, Is.Not.Null);

                Vector3 targetFrameM = provider.WorldToSolverFramePoint(endpoint.position);
                Assert.That(targetFrameM.x, Is.EqualTo(0.03f).Within(1e-5f));
                Assert.That(targetFrameM.y, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(targetFrameM.z, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(Vector3.Distance(
                    provider.SolverFramePointToWorld(targetFrameM), endpoint.position),
                    Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(provider.TipBindPosition(1), targetFrameM),
                    Is.LessThan(1e-5f));
                Assert.That(provider.ChainReach(1), Is.EqualTo(0.03f).Within(1e-5f));

                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget { Digit = 1, Position = targetFrameM },
                }, null);
                Assert.That(result.AllReached, Is.True);
                Assert.That(result.Tips[0].ResidualM, Is.LessThan(1e-5f));

                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                lab.SetTarget(1, endpoint.position);
                Assert.That(Vector3.Distance(
                    lab.LastStatuses[0].TargetPosition, endpoint.position), Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(
                    lab.LastStatuses[0].AchievedPosition, endpoint.position), Is.LessThan(1e-5f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rig);
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void SetTarget_NonFinite_IsRefused()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                Assert.Throws<ArgumentException>(() => lab.SetTarget(1,
                    new Vector3(float.NaN, 0f, 0f)));
                Assert.That(lab.Targets.Count, Is.EqualTo(0),
                    "a refused target is not stored");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void ClearTarget_OtherFingersKeepTheirResults()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));
                lab.SetTarget(2, new Vector3(0.15f, -0.08f, 0f));
                Assert.That(lab.Targets.Count, Is.EqualTo(2));

                lab.ClearTarget(1);
                Assert.That(lab.Targets.ContainsKey(1), Is.False);
                Assert.That(lab.Targets.ContainsKey(2), Is.True,
                    "clearing one digit does not clear unrelated fingers");
                Assert.That(lab.LastResult, Is.Not.Null,
                    "the remaining finger re-solves");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Solve_PreservesUntargetedChannelsFromCurrentDriverPose()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var current = new float[20];
                for (int i = 0; i < current.Length; i++)
                    current[i] = 0.2f + 0.01f * i;
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame,
                    () => current);

                lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));

                float[] proposal = lab.LastResult.Controls;
                Assert.That(proposal[0], Is.EqualTo(current[0]).Within(1e-6f),
                    "untargeted thumb flexion is preserved");
                Assert.That(proposal[3], Is.EqualTo(current[3]).Within(1e-6f),
                    "untargeted thumb opposition is preserved");
                Assert.That(proposal[8], Is.EqualTo(current[8]).Within(1e-6f),
                    "untargeted middle finger flexion is preserved");
                Assert.That(proposal[11], Is.EqualTo(current[11]).Within(1e-6f),
                    "untargeted middle finger spread is preserved");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void SolveWithoutCurrentPose_UsesNeutralOpenControlFrame()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget
                    {
                        Digit = 1,
                        Position = new Vector3(0.15f, 0.08f, 0f),
                    },
                }, null);

                float[] proposal = result.Controls;
                Assert.That(proposal[0], Is.EqualTo(0f).Within(1e-6f));
                Assert.That(proposal[3], Is.EqualTo(0.5f).Within(1e-6f));
                Assert.That(proposal[8], Is.EqualTo(0f).Within(1e-6f));
                Assert.That(proposal[11], Is.EqualTo(0.5f).Within(1e-6f));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void ClearAll_LabContributesNothing()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));
                lab.ClearAll();
                Assert.That(lab.LastResult, Is.Null,
                    "with no targets the lab must not emit an all-zero proposal");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void UnreachableTarget_IsReportedNotShownAsReached()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                lab.SetTarget(1, new Vector3(5f, 5f, 5f));
                Assert.That(lab.LastStatuses[0].Refusal,
                    Is.EqualTo(FingertipIkRefusal.UnreachableTarget));
                Assert.That(lab.LastStatuses[0].Reached, Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void CertifiedUnreachableTargetDoesNotSuppressReachableTarget()
        {
            var rig = StraightRig();
            var profile = StraightProfile();
            try
            {
                foreach (var bone in profile.bones)
                {
                    bone.openLocal = Quaternion.identity;
                    bone.closedLocal = Quaternion.identity;
                }

                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, rig.transform, "R", null, toleranceM: 1e-3f);
                var controls = new float[20];
                for (int channel = 3; channel < controls.Length; channel += 4)
                    controls[channel] = 0.5f;

                Transform indexMcp = rig.transform.Find("index_01.R");
                Transform indexPip = indexMcp.Find("index_02.R");
                Transform indexTip = indexPip.Find("index_03.R/index_03.R_end");
                Quaternion savedMcp = indexMcp.localRotation;
                Quaternion savedPip = indexPip.localRotation;
                indexMcp.localRotation = Quaternion.AngleAxis(5f, Vector3.forward);
                indexPip.localRotation = Quaternion.AngleAxis(7f, Vector3.forward);
                Vector3 reachableIndexTarget =
                    rig.transform.InverseTransformPoint(indexTip.position);
                indexMcp.localRotation = savedMcp;
                indexPip.localRotation = savedPip;

                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget
                    {
                        Digit = 1,
                        Position = reachableIndexTarget,
                    },
                    new FingertipIkTarget
                    {
                        Digit = 4,
                        Position = new Vector3(5f, 5f, 5f),
                    },
                }, controls);

                Assert.That(result.Tips[0].Reached, Is.True,
                    "a certified unreachable pinky target must not suppress index DLS");
                Assert.That(result.Tips[1].Refusal,
                    Is.EqualTo(FingertipIkRefusal.UnreachableTarget));
                Assert.That(result.ContainsUnreachable, Is.True);
                Assert.That(result.AllReached, Is.False);
                Assert.That(result.IterationsUsed, Is.GreaterThan(0));
                for (int channel = 16; channel <= 19; channel++)
                    Assert.That(result.Controls[channel],
                        Is.EqualTo(controls[channel]).Within(1e-6f),
                        "the unreachable finger retains its incoming controls");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rig);
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void InvalidSide_IsRefused()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                Assert.Throws<ArgumentException>(
                    () => new FingertipTargetLab(provider, "X", null));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        static FingertipTargetStatus lastStatus(FingertipTargetLab lab) =>
            lab.LastStatuses[lab.LastStatuses.Count - 1];
    }
}
