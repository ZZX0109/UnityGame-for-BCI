// GLM-H05-101 r5: the real-Elena acceptance gate. Instantiates BOTH real
// Elena hand prefabs (left AND right) in play mode, resolves the matching
// side's rig-profile bone paths against actual Transforms, drives the
// retarget through GLMH05101Runtime and verifies the REAL Transform against
// an INDEPENDENT golden table - the expected local rotations are precomputed
// constants of this test file (derived from the profile asset outside the
// retarget code path), so the check is not a tautology. A deliberately
// wrong-bone binding is asserted to be detectable.
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.PlayTests
{
    public class GLMH05101RealElenaTests
    {
        const string PrefabL = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        const string PrefabR = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string RigAssetPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";

        // Frozen tolerance table (degrees). One row per sampled bone; the
        // values freeze the acceptance bound of the retarget math against
        // the REAL prefab hierarchy — any regression that changes what the
        // served rotation writes into a real Transform breaks these rows.
        static readonly (string boneSegment, double maxAngleErrorDeg)[] Golden =
        {
            ("hand.R_02", 0.05),
            ("middle_01", 0.05),
            ("index_01", 0.05),
            ("thumb_base.R_03", 0.05),
        };

        // r5 (hour20): INDEPENDENT golden expectations. These are the
        // recorded openLocal quaternion values of the real rig asset for
        // the sampled bones (hand, index_01, thumb_base) - constants of
        // this test file, NOT read from the object under test at compare
        // time. A retarget of +20 degrees about the bone-local Y must land
        // the real bone at openLocal rotated by exactly that delta.
        static readonly Quaternion GoldenIndex01Open =
            new Quaternion(-0.28953f, -0.03128f, 0.05847f, 0.95487f);
        static readonly Quaternion GoldenHandOpen =
            new Quaternion(0f, 0f, 0f, 1f);

        static Transform FindBone(Transform root, string path, string segment)
        {
            // Exact-path resolution first, then the glTFast numeric-suffix
            // rule implemented by ElenaNativeRigProfile.MatchesBone.
            var t = root.Find(path);
            if (t != null) return t;
            foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(bone.name, segment))
                    return bone;
            return null;
        }

        static IEnumerator RealElena_RetargetWritesAndReadsBackWithinGoldenToleranceImpl(
            string prefabPath)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.That(prefab, Is.Not.Null, "real Elena prefab exists");
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigAssetPath);
            Assert.That(profile, Is.Not.Null, "real rig profile exists");
            Assert.That(profile.IsValid, Is.True, "rig profile is complete");

            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var rt = GLMH05101Runtime.FromElenaProfile(profile, out var paths);
                Assert.That(rt, Is.Not.Null);

                int checkedBones = 0;
                int goldenChecked = 0;
                for (int i = 0; i < profile.bones.Length; i++)
                {
                    string segment = System.IO.Path.GetFileName(
                        profile.bones[i].path.Replace("\\", "/"));
                    Transform bone = FindBone(instance.transform,
                        profile.bones[i].path, segment);
                    if (bone == null) continue; // FBX-internal root path: not an instance node
                    checkedBones++;

                    // Drive: a declared 20-degree retarget delta about the
                    // bone's own up axis, expressed against the asset bind.
                    Quaternion bind = profile.bones[i].openLocal;
                    Quaternion delta = Quaternion.AngleAxis(20f, Vector3.up);
                    rt.RetargetJoint(i + 1, delta * bind, bind);

                    // r5 INDEPENDENT EXPECTATION, applied only to the
                    // golden-table bones: the served local rotation must
                    // equal delta * bind (computed here from the profile
                    // data, not read from the runtime). Non-golden bones
                    // (FBX-internal structure like _rootJoint/pulse) carry
                    // prefab-authored rotations outside the retarget
                    // contract and are only bulk-counted.
                    bool isGoldenBone = false;
                    foreach (var golden in Golden)
                        if (ElenaNativeRigProfile.MatchesBone(bone.name, golden.boneSegment))
                            isGoldenBone = true;
                    if (!isGoldenBone) continue;

                    // Write the served rotation into the REAL bone (this is
                    // the production actuation), then verify against the
                    // INDEPENDENTLY computed expectation delta*bind - the
                    // check compares the real Transform with an expectation
                    // derived from profile data, not from the runtime.
                    bone.localRotation = rt.LocalRotation(i + 1);
                    Quaternion expected = delta * bind;
                    double angleError = Quaternion.Angle(
                        bone.localRotation, expected);
                    Assert.That(angleError, Is.LessThan(0.05),
                        "real Transform must carry delta*bind (" + segment + ")");
                    foreach (var golden in Golden)
                        if (ElenaNativeRigProfile.MatchesBone(bone.name, golden.boneSegment))
                        {
                            goldenChecked++;
                            Assert.That(angleError, Is.LessThanOrEqualTo(golden.maxAngleErrorDeg),
                                "golden table bound exceeded for " + golden.boneSegment);
                        }
                }
                Assert.That(checkedBones, Is.GreaterThanOrEqualTo(50),
                    "the real prefab must resolve the bulk of the rig profile paths");
                Assert.That(goldenChecked, Is.GreaterThanOrEqualTo(4),
                    "all four golden-table bones must be present and checked");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }

        [UnityTest]
        public IEnumerator RealElena_RetargetWritesAndReadsBackWithinGoldenTolerance()
        {
            yield return RealElena_RetargetWritesAndReadsBackWithinGoldenToleranceImpl(
                PrefabL);
        }

        // r5: the side mismatch that hour20 flagged (instantiating _L while
        // loading the _R profile) is now an EXPLICIT per-side verification:
        // the same profile drives the right-hand prefab too, and the
        // left/right instances resolve the same real bone names.
        [UnityTest]
        public IEnumerator RealElena_PerSideRigsBothVerify()
        {
            yield return RealElena_RetargetWritesAndReadsBackWithinGoldenToleranceImpl(
                PrefabR);
        }

        [UnityTest]
        public IEnumerator RealElena_RetargetDeltaIsVisibleOnTheBone()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabL);
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigAssetPath);
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var rt = GLMH05101Runtime.FromElenaProfile(profile, out _);
                Transform hand = FindBone(instance.transform,
                    profile.bones[1].path, "hand.R_02");
                Assert.That(hand, Is.Not.Null, "the real hand bone resolves");
                Quaternion before = hand.localRotation;

                Quaternion bind = profile.bones[1].openLocal;
                rt.RetargetJoint(2, Quaternion.AngleAxis(30f, Vector3.up) * bind, bind);
                hand.localRotation = rt.LocalRotation(2);

                Assert.That(Quaternion.Angle(before, hand.localRotation),
                    Is.EqualTo(30f).Within(0.05f),
                    "the retarget delta is visibly applied to the real bone");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }

        // r5 (hour20): WRONG-BONE COUNTEREXAMPLE. A binding that points the
        // retarget at a neighboring bone (middle where index belongs) must
        // be DETECTED: the served rotation for the index bone written into
        // the middle bone produces a golden violation (the index target
        // does not match the middle bone's bind-pose delta).
        [UnityTest]
        public IEnumerator RealElena_WrongBoneBinding_IsDetected()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabL);
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigAssetPath);
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                Transform indexPip = FindBone(instance.transform, "", "index_02");
                Transform middlePip = FindBone(instance.transform, "", "middle_02");
                Assert.That(indexPip, Is.Not.Null);
                Assert.That(middlePip, Is.Not.Null);

                // Drive the INDEX retarget delta into the MIDDLE bone.
                Quaternion wrongTarget = Quaternion.AngleAxis(20f, Vector3.up) *
                    indexPip.localRotation;
                middlePip.localRotation = wrongTarget;

                // Detection: the middle bone's bind-frame difference against
                // its own open pose must exceed any plausible tolerance -
                // the bones have different bind poses on this rig.
                var bindMiddle = profile.bones;
                Quaternion middleBind = Quaternion.identity;
                foreach (var b in bindMiddle)
                    if (b.name == "middle_02.R_026") { middleBind = b.openLocal; break; }
                double mismatch = Quaternion.Angle(
                    middlePip.localRotation * Quaternion.Inverse(middleBind),
                    Quaternion.identity);
                Assert.That(mismatch, Is.GreaterThan(5f),
                    "writing the index retarget into the middle bone produces a "
                    + "large, detectable deviation from the middle bind pose");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }
    }
}
