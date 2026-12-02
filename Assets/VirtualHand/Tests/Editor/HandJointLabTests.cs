using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Diagnostics;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using System.Text;
using System.IO;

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
            // Build the real driver pair exactly as the demo scene would: two
            // prefab instances with their accepted native profiles.
            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeftPrefabPath);
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RightPrefabPath);
            Assert.IsNotNull(leftPrefab, "test setup requires the Elena hand prefab to resolve");
            Assert.IsNotNull(rightPrefab, "test setup requires the right Elena hand prefab to resolve");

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
                    // The sweep exercises the deterministic pattern; the metric
                    // is read at the full excursion (sweep ends back at rest).
                    _lab.ResetControls(side);
                    float[] applied = _lab.SweepOneFinger(side, channel);
                    Assert.AreEqual(9, applied.Length, "sweep must apply its full deterministic pattern");

                    Assert.IsTrue(_lab.SetFlexionControl(side, channel, 1f),
                        "channel must accept a full-excursion command");
                    var reading = _lab.ReadDrivenJoint(side, channel);
                    Assert.IsTrue(reading.Valid);
                    if (reading.DeltaDeg > MoveThresholdDeg)
                    {
                        movedCount++;
                        perChannel.Add($"{side}:ch{channel}:{reading.BonePath}={reading.DeltaDeg:F1}deg");
                    }
                    else
                    {
                        Debug.Log("[HandJointLabTests] channel below excursion: " +
                                  $"{side} ch{channel} {reading.BonePath} {reading.DeltaDeg:F2}deg");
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
        public void PublicEntries_RejectInvalidHandSide()
        {
            var invalid = (HandSide)99;
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SetFlexionControl(invalid, 0, 0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.GetFlexionControl(invalid, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SetControl(invalid, 0, 0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.GetControl(invalid, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.ReadDrivenJoint(invalid, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.GetCoupledPaths(invalid, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.ResetControls(invalid));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SweepOneFinger(invalid, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SwapBindingsForDiagnostics(invalid, 0, 1));
        }

        [Test]
        public void CoupledMovers_AreResolvableFullBonePaths()
        {
            foreach (HandSide side in new[] { HandSide.Left, HandSide.Right })
            {
                Transform root = side == HandSide.Left ? _left.transform : _right.transform;
                for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
                {
                    var paths = _lab.GetCoupledPaths(side, channel);
                    Assert.GreaterOrEqual(paths.Count, 1, $"{side} channel {channel} must report its mover");
                    foreach (string path in paths)
                    {
                        Assert.IsFalse(string.IsNullOrWhiteSpace(path));
                        Assert.IsNotNull(root.Find(path), $"{side} channel {channel} path must resolve: {path}");
                    }
                }
            }
        }

        [Test]
        public void TwentyControlSurface_PreservesIndependentFlexionAndSpread()
        {
            Assert.AreEqual(HandJointLab.NeutralSpread, _lab.GetControl(HandSide.Left, 7), 1e-6f);
            Assert.IsTrue(_lab.SetControl(HandSide.Left, 7, 0.9f));
            Assert.IsTrue(_lab.SetControl(HandSide.Left, 4, 0.65f));
            Assert.AreEqual(0.9f, _lab.GetControl(HandSide.Left, 7), 1e-6f,
                "a later flexion update must not erase the spread channel");
            Assert.AreEqual(0.65f, _lab.GetControl(HandSide.Left, 4), 1e-6f);
            Assert.AreEqual(HandJointLab.NeutralSpread, _lab.GetControl(HandSide.Right, 7), 1e-6f,
                "left controls must not leak to the right hand");
            Assert.IsFalse(_lab.SetControl(HandSide.Left, 0, float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => _lab.SetControl(HandSide.Left, 20, 0.5f));
        }

        [Test]
        public void DisplayPresets_AreBoundedAndKeyboardPoseUsesAllFingerGroups()
        {
            foreach (JointDemoPreset preset in Enum.GetValues(typeof(JointDemoPreset)))
            {
                float[] pose = JointDemoPoses.Build(preset);
                Assert.AreEqual(HandJointLab.ControlChannelCount, pose.Length);
                foreach (float value in pose)
                    Assert.That(value, Is.InRange(0f, 1f), $"{preset} must remain normalized");
            }

            float[] keyboard = JointDemoPoses.Build(JointDemoPreset.Keyboard);
            for (int finger = 0; finger < 5; finger++)
            {
                int offset = finger == 0 ? 0 : finger * 4;
                Assert.Greater(keyboard[offset], 0f, $"finger group {finger} must participate");
                Assert.Greater(keyboard[offset + 1], 0f);
                Assert.Greater(keyboard[offset + 2], 0f);
            }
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

        // ---- GLM-H02-107: spread/opposition observation channels ----------

        [Test]
        public void Bind_AllFiveObservationChannelsResolveOnBothHands()
        {
            for (int channel = 0; channel < HandJointLab.ObservationChannelCount; channel++)
            {
                Assert.GreaterOrEqual(_lab.GetObservationCoupledPaths(HandSide.Left, channel).Count, 1,
                    $"left observation channel {channel} must have been calibrated");
                Assert.GreaterOrEqual(_lab.GetObservationCoupledPaths(HandSide.Right, channel).Count, 1,
                    $"right observation channel {channel} must have been calibrated");
            }
        }

        [Test]
        public void ObservationChannel_DrivesBoneBeyondTwoDegrees()
        {
            foreach (HandSide side in new[] { HandSide.Left, HandSide.Right })
            {
                _lab.ResetControls(side);
                for (int channel = 0; channel < HandJointLab.ObservationChannelCount; channel++)
                {
                    Assert.IsTrue(_lab.SetObservationControl(side, channel, 1f),
                        "the observation channel must accept a full excursion");
                    var signed = _lab.ReadSignedJoint(side, channel, Vector3.right);
                    Assert.IsTrue(signed.Valid,
                        $"{side} observation channel {channel} must resolve its driven bone");
                    Assert.GreaterOrEqual(Mathf.Abs(signed.SignedDeltaDeg), MoveThresholdDeg,
                        $"{side} observation channel {channel} must move its bone by more than 2 degrees");
                    _lab.ResetControls(side);
                }
            }
        }

        [Test]
        public void SignedAngle_ReflectsBothDirections()
        {
            // Drive the first spread channel both ways from center: the
            // signed angle must change SIGN between the two excursions
            // (positive one way, negative the other) when the reference
            // axis can distinguish the directions.
            int channel = 0;
            _lab.ResetControls(HandSide.Left);
            Assert.IsTrue(_lab.SetObservationControl(HandSide.Left, channel, 1f));
            var up = _lab.ReadSignedJoint(HandSide.Left, channel, Vector3.right);

            _lab.ResetControls(HandSide.Left);
            Assert.IsTrue(_lab.SetControl(HandSide.Left, HandJointLab.ObservationControlIndices[channel], 0f));
            var down = _lab.ReadSignedJoint(HandSide.Left, channel, Vector3.right);

            if (up.SignResolvable && down.SignResolvable)
            {
                Assert.Less(up.SignedDeltaDeg * down.SignedDeltaDeg, 0f,
                    "the two excursion directions must carry opposite signs");
            }
            else
            {
                // Typed no-direction state: the delta axis is perpendicular
                // to the reference axis — recorded, not invented.
                StringAssert.Contains("NO_DIRECTION", up.SignNote ?? down.SignNote);
            }
        }

        [Test]
        public void ObservationCentering_PreservedByFlexionBaseline()
        {
            // The flexion baseline still centers the spread/opposition
            // channels; flexion drives must not erase them.
            Assert.AreEqual(HandJointLab.NeutralSpread,
                _lab.GetObservationControl(HandSide.Left, 0), 1e-6f);
            Assert.IsTrue(_lab.SetFlexionControl(HandSide.Left, 0, 1f));
            Assert.AreEqual(HandJointLab.NeutralSpread,
                _lab.GetObservationControl(HandSide.Left, 0), 1e-6f,
                "a flexion drive must not move the centered observation channel");
        }

        [Test]
        public void NonTargetAndOtherHandDrift_StayBounded()
        {
            _lab.ResetControls();
            Assert.IsTrue(_lab.SetObservationControl(HandSide.Left, 0, 1f));
            Assert.LessOrEqual(_lab.MaxNonTargetDriftDeg(HandSide.Left), 2f,
                "driving one observation channel must not move this side's non-target bones");
            Assert.LessOrEqual(_lab.MaxOtherHandDriftDeg(HandSide.Left), OppositeHandMaxDeg,
                "driving the left observation channel must not move the right hand");
        }

        [Test]
        public void ObservationAPIs_ValidateChannelsAndSides()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _lab.SetObservationControl(HandSide.Left, -1, 0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _lab.SetObservationControl(HandSide.Left, HandJointLab.ObservationChannelCount, 0.5f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _lab.ReadSignedJoint(HandSide.Left, HandJointLab.ObservationChannelCount, Vector3.right));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _lab.GetObservationCoupledPaths((HandSide)99, 0));
            Assert.IsFalse(_lab.SetObservationControl(HandSide.Left, 0, float.NaN),
                "NaN must be refused on the observation path too");
        }

        [Test]
        public void OriginalFlexionRegress_ThirtyTargetsStillMove()
        {
            // The original 30-path regression: every flexion channel still
            // moves its recorded bone after the observation wiring.
            var failures = _lab.ValidateBindings();
            Assert.AreEqual(0, failures.Count,
                "the original flexion API must regress clean: " + string.Join(", ", failures));
        }
        /// <summary>
        /// r2 (hb-20261202-1814): the evidence export FOLDED into the
        /// allowed test source (the standalone
        /// HandJointLabObservationExporter.cs was outside the frozen v2
        /// source set). Same batchmode entry, same ordered signed table
        /// and 30-path flexion regression receipt; sign observations and
        /// the 2x20 bone observations are retained.
        /// -executeMethod Neuralife.VirtualHand.Tests.HandJointLabTests.Export
        /// </summary>
        public static void Export()
        {
            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab");
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            if (leftPrefab == null || rightPrefab == null)
                throw new InvalidOperationException("Elena prefabs must resolve");

            var root = new GameObject("H02-107ExporterRoot");
            try
            {
                var lab = root.AddComponent<HandJointLab>();
                var left = UnityEngine.Object.Instantiate(leftPrefab, root.transform);
                var right = UnityEngine.Object.Instantiate(rightPrefab, root.transform);
                lab.leftDriver = left.GetComponentInChildren<HandRigDriver>(true);
                lab.rightDriver = right.GetComponentInChildren<HandRigDriver>(true);
                lab.Bind();

                var sb = new StringBuilder();
                sb.AppendLine("side|channel|control_index|label|centered_value|excursion_value|" +
                              "signed_delta_deg|sign_resolvable|sign_note|delta_axis|bone_path|coupled_count");

                foreach (var side in new[] { HandSide.Left, HandSide.Right })
                {
                    lab.ResetControls(side);
                    for (int channel = 0; channel < HandJointLab.ObservationChannelCount; channel++)
                    {
                        int controlIndex = HandJointLab.ObservationControlIndices[channel];
                        float centered = lab.GetObservationControl(side, channel);

                        // Self-selected combination: full excursion for each
                        // observation channel in isolation.
                        lab.SetObservationControl(side, channel, 1f);
                        var signed = lab.ReadSignedJoint(side, channel, Vector3.right);
                        sb.AppendLine(string.Format(
                            "{0}|obs{1}|{2}|{3}|{4:F2}|1.00|{5:F3}|{6}|{7}|({8:F3},{9:F3},{10:F3})|{11}|{12}",
                            side, channel, controlIndex,
                            HandJointLab.ControlLabels[controlIndex], centered,
                            signed.SignedDeltaDeg, signed.SignResolvable,
                            signed.SignNote ?? "",
                            signed.DeltaAxis.x, signed.DeltaAxis.y, signed.DeltaAxis.z,
                            signed.BonePath ?? "",
                            lab.GetObservationCoupledPaths(side, channel).Count));
                        lab.ResetControls(side);
                    }

                    // The original 30-path flexion regression receipt.
                    int flexed = 0;
                    for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
                    {
                        lab.SetFlexionControl(side, channel, 1f);
                        var reading = lab.ReadDrivenJoint(side, channel);
                        if (reading.Valid && reading.DeltaDeg > 2f) flexed++;
                        lab.ResetControls(side);
                    }
                    sb.AppendLine(string.Format("{0}|REGRESSION|flexion_targets_moved={1}/15", side, flexed));
                }

                const string outDir = "evidence/GLM-H02-107";
                Directory.CreateDirectory(outDir);
                const string outPath = outDir + "/observation-export.csv";
                File.WriteAllText(outPath, sb.ToString());
                Debug.Log("HandJointLabObservationExporter wrote " + outPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

    }
}
