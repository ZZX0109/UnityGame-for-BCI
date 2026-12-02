using System;
using System.Collections.Generic;
using System.Globalization;
using Neuralife.VirtualHand.Control;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-103 targeted EditMode tests: the DIP fallback inference emits
    /// a sparse Inference layer ONLY for authorized missing DIP channels of
    /// an admitted measurement layer; measured DIP priority, disabled
    /// default, invalid config fail-closed, stale/crossed input refusal and
    /// measured-DIP recovery are all typed. The integration fixture drives
    /// the composed result through the existing HandRigDriver and reads the
    /// actual Elena bone localRotation.
    /// </summary>
    public class GLMH02103Tests
    {
        const int Channels = JointCommandLayer.ChannelCount;

        static JointCommandLayer Measurement(float[] values, bool[] mask)
        {
            return new JointCommandLayer(
                "Measurement/test", JointCommandProvenance.Measurement,
                authority: 100, mask, values,
                new[] { JointDofKind.Flexion, JointDofKind.Spread });
        }

        static JointCommandLayer FullMeasurement(int pipIndex, float pipValue)
        {
            var values = new float[Channels];
            var mask = new bool[Channels];
            for (int i = 0; i < Channels; i++) { mask[i] = true; values[i] = 0.5f; }
            values[pipIndex] = pipValue;
            return Measurement(values, mask);
        }

        static DipFlexionFallback.PairConfig Cfg(bool enabled, float ratio)
        {
            return new DipFlexionFallback.PairConfig { Enabled = enabled, Ratio = ratio };
        }

        // ---- core inference ------------------------------------------------

        [Test]
        public void MissingDip_WithEnabledPair_EmitsInferenceLayer()
        {
            // Index PIP measured at 0.8, DIP absent (unmasked); ratio 0.5.
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[5] = true; values[5] = 0.8f;   // Index PIP measured
            mask[6] = false;                    // Index DIP explicitly absent
            var measured = Measurement(values, mask);

            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
                Cfg(true, 0.5f), // only the LAST pair maps 17/18... pairs are index/middle/ring/little
            });
            // The 4 pairs are 5/6, 9/10, 13/14, 17/18; enable the INDEX pair instead.
            fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });

            var result = fallback.TryBuildLayer(measured, epoch: 7, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.Produced, result.Outcome, result.Note);
            Assert.IsNotNull(result.Layer);
            Assert.AreEqual(JointCommandProvenance.Inference, result.Layer.Provenance);
            Assert.AreEqual("DipFallback/Left/e7", result.Layer.Name);

            // Sparse: exactly ONE channel (6) is masked, value = 0.8 × 0.5.
            int maskedCount = 0;
            for (int i = 0; i < Channels; i++)
            {
                if (result.Layer.Mask[i])
                {
                    maskedCount++;
                    Assert.AreEqual(6, i, "only the authorized missing DIP is masked");
                    Assert.AreEqual(0.4f, result.Layer.Values[6], 1e-5f,
                        "DIP = clamp01(PIP × ratio)");
                }
            }
            Assert.AreEqual(1, maskedCount, "sparse layer touches only the missing DIP");
            Assert.AreEqual(1, result.Layer.SupportedDofs.Count);
            Assert.AreEqual(JointDofKind.Flexion, result.Layer.SupportedDofs[0]);
        }

        [Test]
        public void MeasuredDip_IsRespected_NeverOverridden()
        {
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[5] = true; values[5] = 0.8f;  // Index PIP measured
            mask[6] = true; values[6] = 0.1f;  // Index DIP MEASURED — must win
            var measured = Measurement(values, mask);

            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });
            var result = fallback.TryBuildLayer(measured, epoch: 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.NothingToDo, result.Outcome);
            StringAssert.Contains("dip_observed_respected", result.Note);
        }

        [Test]
        public void DefaultInstance_IsFullyDisabled()
        {
            var fallback = DipFlexionFallback.CreateDisabled();
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[5] = true; values[5] = 0.8f;
            var result = fallback.TryBuildLayer(Measurement(values, mask), 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.NothingToDo, result.Outcome);
            StringAssert.Contains("pair0:disabled", result.Note);
        }

        [Test]
        public void InvalidRatio_FailsClosed_Typed()
        {
            foreach (var bad in new[] { float.NaN, float.PositiveInfinity, -0.1f, 1.1f })
            {
                var fallback = new DipFlexionFallback(new[]
                {
                    Cfg(true, bad), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
                });
                var result = fallback.TryBuildLayer(
                    FullMeasurement(5, 0.8f), 1, "Left");
                Assert.AreEqual(DipFlexionFallback.Outcome.InvalidConfig, result.Outcome,
                    "ratio " + bad + " must fail closed");
                Assert.IsNull(result.Layer);
            }
        }

        [Test]
        public void WrongConfigLength_FailsClosed()
        {
            var fallback = new DipFlexionFallback(new DipFlexionFallback.PairConfig[3]);
            var result = fallback.TryBuildLayer(FullMeasurement(5, 0.8f), 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.InvalidConfig, result.Outcome);
            Assert.IsNull(result.Layer);
        }

        [Test]
        public void NullLayer_AndNonMeasurementProvenance_AreTypedRefusals()
        {
            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });
            var nullResult = fallback.TryBuildLayer(null, 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.InvalidInput, nullResult.Outcome);

            // An inference-class input is NOT promoted to measurement input.
            var inferenceLayer = new JointCommandLayer(
                "Other/inference", JointCommandProvenance.Inference, 10,
                new bool[Channels], new float[Channels],
                new[] { JointDofKind.Flexion });
            var result = fallback.TryBuildLayer(inferenceLayer, 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.InvalidInput, result.Outcome);
            StringAssert.Contains("no promotion", result.Note);
        }

        [Test]
        public void NonFiniteMaskedChannel_IsTypedInvalidInput()
        {
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[5] = true; values[5] = float.NaN; // masked PIP is non-finite
            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });
            var result = fallback.TryBuildLayer(Measurement(values, mask), 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.InvalidInput, result.Outcome);
            StringAssert.Contains("non-finite", result.Note);
        }

        [Test]
        public void PipAbsent_SkipsPair_Typed()
        {
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[6] = false; // DIP absent AND PIP absent (unknown)
            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });
            var result = fallback.TryBuildLayer(Measurement(values, mask), 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.NothingToDo, result.Outcome);
            StringAssert.Contains("pip_absent_skipped", result.Note);
        }

        [Test]
        public void Recovery_MeasuredDipResume_StopsInference()
        {
            // Frame 1: DIP missing → inference produced.
            var valuesA = new float[Channels];
            var maskA = new bool[Channels];
            maskA[5] = true; valuesA[5] = 0.8f;
            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });
            var r1 = fallback.TryBuildLayer(Measurement(valuesA, maskA), 3, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.Produced, r1.Outcome);

            // Frame 2: DIP measurement RECOVERS → inference must stop, and
            // the older inferred value can never be reclassified as measured.
            var valuesB = new float[Channels];
            var maskB = new bool[Channels];
            maskB[5] = true; valuesB[5] = 0.8f;
            maskB[6] = true; valuesB[6] = 0.2f;
            var r2 = fallback.TryBuildLayer(Measurement(valuesB, maskB), 4, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.NothingToDo, r2.Outcome);
            StringAssert.Contains("dip_observed_respected", r2.Note);
            Assert.IsNull(r2.Layer, "recovery emits no new inference layer");
        }

        [Test]
        public void Determinism_SameInputs_SameResult()
        {
            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });
            // PIP measured, DIP absent: the producing path (not NothingToDo).
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[5] = true; values[5] = 0.8f;
            var r1 = fallback.TryBuildLayer(Measurement(values, mask), 7, "Left");
            var r2 = fallback.TryBuildLayer(Measurement(values, mask), 7, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.Produced, r1.Outcome);
            Assert.AreEqual(r1.Outcome, r2.Outcome);
            Assert.AreEqual(r1.Note, r2.Note);
            Assert.AreEqual(r1.Layer.Values[6], r2.Layer.Values[6], 1e-6f);
            Assert.AreEqual(r1.Layer.Name, r2.Layer.Name);
        }

        // ---- integration: composer + real Elena HandRigDriver ---------------

        [Test]
        public void ComposerToDriver_FallbackValueDrivesRealBone()
        {
            // Real Elena right-hand driver from the frozen prefab.
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            Assert.IsNotNull(prefab, "the frozen Elena prefab must resolve");

            var root = new GameObject("H02103FixtureRoot");
            try
            {
                var instance = UnityEngine.Object.Instantiate(prefab, root.transform);
                var driver = instance.GetComponentInChildren<HandRigDriver>(true);
                Assert.IsNotNull(driver, "the prefab must carry a HandRigDriver");
                driver.CacheBones();

                // Baseline: all-zero controls, record the index DIP bone rotation.
                var zero = new float[Channels];
                driver.SetControls(zero);
                Transform dipBone = FindBone(driver, "index_03");
                Assert.IsNotNull(dipBone, "the index DIP bone must exist in the rig");
                Quaternion baseline = dipBone.localRotation;

                // Measurement: PIP measured 1.0, DIP absent; ratio 0.5 → DIP 0.5.
                var values = new float[Channels];
                var mask = new bool[Channels];
                mask[5] = true; values[5] = 1f;
                var measured = Measurement(values, mask);

                var fallback = new DipFlexionFallback(new[]
                {
                    Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
                });
                var result = fallback.TryBuildLayer(measured, epoch: 1, "Right");
                Assert.AreEqual(DipFlexionFallback.Outcome.Produced, result.Outcome);

                // Compose both layers with the EXISTING composer.
                var composer = new JointCommandComposer(DefaultLimits());
                var composition = composer.Compose(new List<JointCommandLayer>
                {
                    measured, result.Layer,
                }, dt: 0.02f);
                Assert.IsTrue(composition.Valid, "composition must be drivable");
                Assert.AreEqual("DipFallback/Right/e1", composition.Winner[6],
                    "the inference layer wins the missing DIP channel");

                // Drive through the EXISTING SetControls and read the bone.
                driver.SetControls(composition.Controls);
                float angle = Quaternion.Angle(baseline, dipBone.localRotation);
                Assert.Greater(angle, 2f,
                    "the inferred DIP value must move the real Elena bone");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        static JointCommandLimits DefaultLimits()
        {
            var romMin = new float[Channels];
            var romMax = new float[Channels];
            var vmax = new float[Channels];
            var amax = new float[Channels];
            var dof = new JointDofKind[Channels];
            for (int i = 0; i < Channels; i++)
            {
                romMax[i] = 1f;
                vmax[i] = 1000f;
                amax[i] = 1000f;
                dof[i] = JointDofKind.Flexion;
            }
            dof[3] = JointDofKind.Spread; // opposition/spread family
            dof[7] = JointDofKind.Spread;
            dof[11] = JointDofKind.Spread;
            dof[15] = JointDofKind.Spread;
            dof[19] = JointDofKind.Spread;
            return new JointCommandLimits(romMin, romMax, vmax, amax, dof);
        }

        static Transform FindBone(HandRigDriver driver, string boneName)
        {
            foreach (Transform t in driver.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(boneName, StringComparison.OrdinalIgnoreCase))
                    return t;
            return null;
        }

        static void RecordLocalDelta(string side, string kind, string boneName,
                                     Quaternion baseline, Quaternion current)
        {
            Quaternion delta = (Quaternion.Inverse(baseline) * current).normalized;
            // q and -q encode the same rotation. Canonicalize before exposing
            // the local-axis receipt so independent readers obtain one answer.
            if (delta.w < 0f)
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            delta.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg > 180f)
            {
                angleDeg = 360f - angleDeg;
                axis = -axis;
            }
            TestContext.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "BONE_DELTA|side={0}|kind={1}|bone={2}|angle_deg={3:R}|axis=({4:R},{5:R},{6:R})",
                side, kind, boneName, angleDeg, axis.x, axis.y, axis.z));
        }

        // ---- r5 (hb-20261202-2119): identity gates, frozen pairs, 2x4 bones --

        [Test]
        public void R5_UnknownSideAndEpochZero_AreTypedRefusals()
        {
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[5] = true; values[5] = 0.8f;
            var measured = Measurement(values, mask);
            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });

            var unknown = fallback.TryBuildLayer(measured, epoch: 1, "Mid");
            Assert.AreEqual(DipFlexionFallback.Outcome.InvalidInput, unknown.Outcome,
                "an unknown side label is a typed refusal");
            Assert.IsNull(unknown.Layer, "no masked layer may leak for an unknown side");

            var missing = fallback.TryBuildLayer(measured, epoch: 1, null);
            Assert.AreEqual(DipFlexionFallback.Outcome.InvalidInput, missing.Outcome,
                "a missing side label is a typed refusal");
            Assert.IsNull(missing.Layer);

            var zeroEpoch = fallback.TryBuildLayer(measured, epoch: 0, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.InvalidInput, zeroEpoch.Outcome,
                "epoch 0 (missing epoch) is a typed refusal");
            Assert.IsNull(zeroEpoch.Layer);
        }

        [Test]
        public void R5_PublicPairsSurface_IsReadOnlyByConstruction()
        {
            var values = new float[Channels];
            var mask = new bool[Channels];
            mask[5] = true; values[5] = 0.8f;
            var measured = Measurement(values, mask);
            var fallback = new DipFlexionFallback(new[]
            {
                Cfg(true, 0.5f), Cfg(false, 0f), Cfg(false, 0f), Cfg(false, 0f),
            });

            // r2 (hb-20261203 review): the exposed pair surface must be
            // READ-ONLY by construction, not merely mutation-detected.
            Assert.IsNotInstanceOf<int[]>(DipFlexionFallback.Pairs,
                "the public pair surface must not expose the mutable array");

            // The old review attack (redirect DIP 6 -> MCP 4) cannot even
            // compile against the read-only view; the closest a caller can
            // do is mutate a COPY — which must leave the adapter untouched.
            var copy = new int[DipFlexionFallback.Pairs.Count];
            for (int i = 0; i < copy.Length; i++) copy[i] = DipFlexionFallback.Pairs[i];
            copy[1] = 4; // the attack, on a harmless copy

            var result = fallback.TryBuildLayer(measured, epoch: 1, "Left");
            Assert.AreEqual(DipFlexionFallback.Outcome.Produced, result.Outcome,
                "the adapter is unaffected by mutations of detached copies");
            int[] canonical = { 5, 6, 9, 10, 13, 14, 17, 18 };
            for (int i = 0; i < canonical.Length; i++)
                Assert.AreEqual(canonical[i], DipFlexionFallback.Pairs[i],
                    "the frozen table itself never changes");
        }

        [Test]
        public void R5_BothHands_2x4_RealElenaBones_NoCrosstalk()
        {
            var root = new GameObject("H02103Fixture2x4");
            try
            {
                foreach (var side in new[] { "R", "L" })
                {
                    // Per-hand temporal state is independent in production.
                    var composer = new JointCommandComposer(DefaultLimits());
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                        $"Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_{side}.prefab");
                    Assert.IsNotNull(prefab, $"ElenaHand_{side} must resolve");

                    var instance = UnityEngine.Object.Instantiate(prefab, root.transform);
                    var driver = instance.GetComponentInChildren<HandRigDriver>(true);
                    Assert.IsNotNull(driver, "the prefab must carry a HandRigDriver");
                    driver.CacheBones();

                    var zero = new float[Channels];
                    driver.SetControls(zero);

                    // All four DIP bones of THIS hand, baselined.
                    // (Elena rig naming: the little finger is "pinky".)
                    var names = new[]
                    { "index_03", "middle_03", "ring_03", "pinky_03" };
                    var bones = new Transform[4];
                    var baselines = new Quaternion[4];
                    for (int i = 0; i < 4; i++)
                    {
                        bones[i] = FindBone(driver, names[i]);
                        Assert.IsNotNull(bones[i], $"{side} {names[i]} must exist");
                        baselines[i] = bones[i].localRotation;
                    }

                    // PIP measured 1.0 for ALL four pairs, DIPs absent;
                    // ratio 0.5 → all four DIPs infer 0.5.
                    var values = new float[Channels];
                    var mask = new bool[Channels];
                    for (int p = 0; p < 4; p++)
                    {
                        mask[DipFlexionFallback.Pairs[p * 2]] = true;
                        values[DipFlexionFallback.Pairs[p * 2]] = 1f;
                    }
                    var measured = Measurement(values, mask);
                    var fallback = new DipFlexionFallback(new[]
                    {
                        Cfg(true, 0.5f), Cfg(true, 0.5f),
                        Cfg(true, 0.5f), Cfg(true, 0.5f),
                    });
                    var sideLabel = side == "R" ? "Right" : "Left";
                    var result = fallback.TryBuildLayer(measured, epoch: 2, sideLabel);
                    Assert.AreEqual(DipFlexionFallback.Outcome.Produced,
                        result.Outcome, result.Note);
                    int maskedDips = 0;
                    for (int p = 0; p < 4; p++)
                        if (result.Layer.Mask[DipFlexionFallback.Pairs[p * 2 + 1]])
                            maskedDips++;
                    Assert.AreEqual(4, maskedDips,
                        "exactly the four DIP channels are masked");

                    // dt is large enough that the temporal projector lands
                    // EXACTLY on target in one step (vmax/amax caps at 1000
                    // cover a 0.5-normalized step within dt=1), so the
                    // composed controls carry the literal inferred values.
                    var composition = composer.Compose(new List<JointCommandLayer>
                    {
                        measured, result.Layer,
                    }, dt: 1f);
                    Assert.IsTrue(composition.Valid, "composition must be drivable");
                    driver.SetControls(composition.Controls);

                    // Each DIP bone actually moved from the inference, and
                    // there is NO crosstalk: composing measurement-only vs
                    // measurement+inference must leave every PIP channel
                    // bit-identical (the inference layer masks DIPs only).
                    for (int i = 0; i < 4; i++)
                    {
                        Assert.Greater(
                            Quaternion.Angle(baselines[i], bones[i].localRotation),
                            2f, $"{side} {names[i]} must move from the inference");
                        RecordLocalDelta(side, "target-dip", names[i],
                            baselines[i], bones[i].localRotation);
                    }

                    // Crosstalk at the controls contract level: two FRESH
                    // composers isolate the inference contribution — the
                    // ONLY channel difference must be the four DIPs. The
                    // BONE-level proof follows below (r2 differential pose).
                    var composerA = new JointCommandComposer(DefaultLimits());
                    var measOnly = composerA.Compose(new List<JointCommandLayer>
                    {
                        measured,
                    }, dt: 1f);
                    Assert.IsTrue(measOnly.Valid);
                    for (int c = 0; c < Channels; c++)
                    {
                        bool isDip = c == 6 || c == 10 || c == 14 || c == 18;
                        if (isDip)
                            Assert.AreEqual(0.5f, composition.Controls[c], 0.01f,
                                $"DIP channel {c} carries the inferred value");
                        else
                            Assert.AreEqual(measOnly.Controls[c],
                                composition.Controls[c], 0.01f,
                                $"channel {c} must be untouched by the inference layer " +
                                "(the only expected deltas are the four DIP channels; " +
                                "sub-1e-3 wiggle is the projector's one-step temporal rounding)");
                    }

                    // r2 (hb-20261203 review): BONE-LEVEL crosstalk proof.
                    // Apply the measurement-only controls FIRST, snapshot
                    // every NON-TARGET bone's localRotation, then apply the
                    // full composition — each non-target bone must sit at
                    // exactly the same pose. This compares the actual Elena
                    // rig output (not control slots), so the driver's own
                    // aggregates cannot hide a crosstalk channel.
                    driver.SetControls(measOnly.Controls);
                    var nonTargetNames = new[]
                    {
                        "index_01", "middle_01", "ring_01", "pinky_01",
                        "index_02", "middle_02", "ring_02", "pinky_02",
                    };
                    var nonTarget = new Transform[nonTargetNames.Length];
                    var nonTargetPose = new Quaternion[nonTargetNames.Length];
                    for (int i = 0; i < nonTargetNames.Length; i++)
                    {
                        nonTarget[i] = FindBone(driver, nonTargetNames[i]);
                        Assert.IsNotNull(nonTarget[i],
                            $"{side} {nonTargetNames[i]} must exist");
                        nonTargetPose[i] = nonTarget[i].localRotation;
                    }
                    driver.SetControls(composition.Controls);
                    for (int i = 0; i < nonTargetNames.Length; i++)
                    {
                        Assert.Less(Quaternion.Angle(nonTargetPose[i],
                                        nonTarget[i].localRotation), 0.01f,
                            $"{side} non-target bone {nonTargetNames[i]} must be " +
                            "pose-identical under the inference (bone-level no-crosstalk)");
                        RecordLocalDelta(side, "non-target-mcp-pip",
                            nonTargetNames[i], nonTargetPose[i],
                            nonTarget[i].localRotation);
                    }

                    UnityEngine.Object.DestroyImmediate(instance);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
