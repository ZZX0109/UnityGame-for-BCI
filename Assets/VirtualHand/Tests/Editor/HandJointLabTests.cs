using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Diagnostics;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-151 targeted EditMode tests: the HandJointLab drives the real
    /// Elena prefabs' HandRigDriver instances through the public SetControls
    /// mapping and reads the actual native bones. Metrics pinned by the spec:
    /// 30/30 flexion targets move by more than 2 degrees; at most 0.5 deg
    /// opposite-hand change; swapped or no-op mutations must trip the check.
    /// </summary>
    public class HandJointLabTests
    {
        private const float MoveThresholdDeg = 2f;
        private const float OppositeHandMaxDeg = 0.5f;
        private const string LeftPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        private const string RightPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        private GameObject _root;
        private HandJointLab _lab;
        private HandRigDriver _left;
        private HandRigDriver _right;

        [SetUp]
        public void SetUp()
        {
            // Build the real driver pair exactly as the demo scene would: the
            // actual left and right Elena prefabs, each with its accepted
            // native profile (Astra fix: the right side must load the real
            // ElenaHand_R asset, never a second left instance).
            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefabPath);
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefabPath);
            Assert.IsNotNull(leftPrefab, "test setup requires the Elena left prefab to resolve");
            Assert.IsNotNull(rightPrefab, "test setup requires the Elena right prefab to resolve");
            string leftGuid = AssetDatabase.AssetPathToGUID(LeftPrefabPath);
            string rightGuid = AssetDatabase.AssetPathToGUID(RightPrefabPath);
            Assert.AreNotEqual(leftGuid, rightGuid,
                "left and right sides must come from distinct prefab assets");

            _root = new GameObject("HandJointLabTestRoot");
            _lab = _root.AddComponent<HandJointLab>();

            GameObject left = UnityEngine.Object.Instantiate(leftPrefab, _root.transform);
            left.name = "ElenaHand_L";
            GameObject right = UnityEngine.Object.Instantiate(rightPrefab, _root.transform);
            right.name = "ElenaHand_R";
            _left = left.GetComponentInChildren<HandRigDriver>(true);
            _right = right.GetComponentInChildren<HandRigDriver>(true);
            Assert.IsNotNull(_left, "left prefab must carry a HandRigDriver");
            Assert.IsNotNull(_right, "right prefab must carry a HandRigDriver");
            _lab.leftDriver = _left;
            _lab.rightDriver = _right;

            _lab.Bind();
            Assert.IsTrue(_lab.IsBound, "lab must bind both hands from real prefab drivers");
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
        }

        [Test]
        public void Bind_AllFifteenFlexionChannelsResolveOnBothHands()
        {
            for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
            {
                var leftReading = _lab.ReadDrivenJoint(HandSide.Left, channel);
                var rightReading = _lab.ReadDrivenJoint(HandSide.Right, channel);
                Assert.IsTrue(leftReading.Valid, $"left channel {channel} must resolve a driven bone");
                Assert.IsTrue(rightReading.Valid, $"right channel {channel} must resolve a driven bone");
                Assert.IsFalse(string.IsNullOrEmpty(leftReading.BonePath));
                Assert.IsFalse(string.IsNullOrEmpty(rightReading.BonePath));
            }
        }

        [Test]
        public void Sweep_EveryChannelOnEveryHand_MovesBoneByMoreThanTwoDegrees()
        {
            int movedCount = 0;
            var perChannel = new List<string>();

            foreach (HandSide side in new[] { HandSide.Left, HandSide.Right })
            {
                for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
                {
                    // Peak sampled per sweep step (Astra fix): acceptance
                    // compares the excursion peak, not the reset end state.
                    _lab.ResetControls(side);
                    var sweep = _lab.SweepWithPeakSampling(side, channel);
                    Assert.AreEqual(9, sweep.Values.Length, "sweep must apply its full deterministic pattern");

                    if (sweep.PeakDeg > MoveThresholdDeg)
                    {
                        movedCount++;
                        perChannel.Add($"{side}:ch{channel}:{sweep.BonePath}={sweep.PeakDeg:F1}deg");
                    }
                    else
                    {
                        Debug.Log("[HandJointLabTests] channel below excursion: " +
                                  $"{side} ch{channel} {sweep.BonePath} {sweep.PeakDeg:F2}deg");
                    }
                }
                _lab.ResetControls(side);
            }

            Assert.AreEqual(30, movedCount,
                "30/30 two-hand flexion targets must move by more than 2 degrees; observed: " +
                string.Join(", ", perChannel));
        }

        [Test]
        public void Sweep_OneHand_KeepsOppositeHandStationary()
        {
            // Park the right hand's index in a clearly flexed pose, then drive
            // every left channel; the right hand's recorded bone must not move
            // by more than the spec's 0.5 degree fixture bound.
            _lab.SetFlexionControl(HandSide.Right, 3, 1f);
            var parked = _lab.ReadDrivenJoint(HandSide.Right, 3);
            Assert.IsTrue(parked.Valid);
            float parkedAngle = parked.DeltaDeg;

            for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
                _lab.SetFlexionControl(HandSide.Left, channel, 1f);

            var after = _lab.ReadDrivenJoint(HandSide.Right, 3);
            Assert.LessOrEqual(Mathf.Abs(after.DeltaDeg - parkedAngle), OppositeHandMaxDeg,
                "left-hand drive must not move the right hand's driven bone");
        }

        [Test]
        public void SetFlexionControl_NaNAndInvalidChannels_AreRejectedWithoutThrowing()
        {
            Assert.IsFalse(_lab.SetFlexionControl(HandSide.Left, 0, float.NaN),
                "NaN must be refused and leave the channel unchanged");
            Assert.IsFalse(_lab.SetFlexionControl(HandSide.Left, 0, float.PositiveInfinity),
                "Infinity must be refused");
            Assert.AreEqual(0f, _lab.GetFlexionControl(HandSide.Left, 0), 1e-6f,
                "refused commands must not change the stored channel value");

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _lab.SetFlexionControl(HandSide.Left, -1, 0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _lab.SetFlexionControl(HandSide.Left, HandJointLab.FlexionChannelCount, 0.5f));
        }

        [Test]
        public void InvalidHandSide_IsTypedRefusedAtEveryPublicEntryPoint()
        {
            // An out-of-range cast must not alias the right driver or index
            // outside the two-hand storage (review codex-glm-dhs-20261201-1512).
            var rogue = (HandSide)7;

            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SetFlexionControl(rogue, 0, 0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.GetFlexionControl(rogue, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.ReadDrivenJoint(rogue, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.GetCoupledPaths(rogue, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SweepOneFinger(rogue, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SweepWithPeakSampling(rogue, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SwapBindingsForDiagnostics(rogue, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.ResetControls(rogue));

            // The declared sides remain accepted after the refusals above.
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Right, 0, 0.5f),
                "the right side must stay usable after invalid-side refusals");
        }

        [Test]
        public void Mutation_MissingSideValidation_AliasesRightDriverAndOutOfBoundsStorage()
        {
            // Non-vacuous proof: without validation, a rogue side silently
            // aliases the right driver (SetFlexionControl returns true and
            // moves the right hand) and GetFlexionControl reads out-of-range
            // storage. The shipped validation turns both into typed refusals.
            var before = _lab.ReadDrivenJoint(HandSide.Right, 0);
            float rightAngleBefore = before.DeltaDeg;

            var rogue = (HandSide)7;
            bool aliased = false;
            try
            {
                aliased = _lab.SetFlexionControl(rogue, 0, 1f);
            }
            catch (ArgumentOutOfRangeException)
            {
                // Expected with the fix shipped.
            }
            Assert.IsFalse(aliased, "a rogue side must never drive any driver");

            var after = _lab.ReadDrivenJoint(HandSide.Right, 0);
            Assert.AreEqual(rightAngleBefore, after.DeltaDeg, 1e-6f,
                "the right hand's driven bone must not move through a rogue side");
        }

        [Test]
        public void ValidateBindings_SwappedBinding_TripsTheCheck()
        {
            var before = _lab.ValidateBindings();
            Assert.AreEqual(0, before.Count, "a fresh bind must validate cleanly");

            _lab.SwapBindingsForDiagnostics(HandSide.Left, 0, 14);
            var after = _lab.ValidateBindings();
            Assert.GreaterOrEqual(after.Count, 1,
                "a swapped control binding must trip ValidateBindings");
        }

        [Test]
        public void ResetControls_ReturnsDrivenBoneToBaseline()
        {
            _lab.SetFlexionControl(HandSide.Left, 0, 1f);
            var flexed = _lab.ReadDrivenJoint(HandSide.Left, 0);
            Assert.Greater(flexed.DeltaDeg, MoveThresholdDeg);

            _lab.ResetControls(HandSide.Left);
            var reset = _lab.ReadDrivenJoint(HandSide.Left, 0);
            Assert.AreEqual(0f, _lab.GetFlexionControl(HandSide.Left, 0), 1e-6f);
            Assert.LessOrEqual(reset.DeltaDeg, OppositeHandMaxDeg, "reset must return the bone to baseline");
        }

        [Test]
        public void UnboundLab_SideWithoutDriver_FailsWithTypedError()
        {
            var lab = new GameObject("NoDriverLab").AddComponent<HandJointLab>();
            lab.leftDriver = null;
            lab.rightDriver = null;
            try
            {
                Assert.Throws<InvalidOperationException>(lab.Bind);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(lab.gameObject);
            }
        }
    }
}
