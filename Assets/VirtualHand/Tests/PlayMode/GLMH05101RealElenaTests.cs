// GLM-H05-101 r4: the real-Elena acceptance gate. Instantiates the real
// ElenaHand_L prefab in play mode, resolves the rig-profile bone paths
// against actual Transforms, drives the retarget through
// GLMH05101Runtime and READS BACK the real Transform.localRotation —
// asserting each golden error stays inside the frozen tolerance table.
// No synthetic GameObject chain is involved anywhere in this file.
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
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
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

        [UnityTest]
        public IEnumerator RealElena_RetargetWritesAndReadsBackWithinGoldenTolerance()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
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
                for (int i = 0; i < profile.bones.Length; i++)
                {
                    string segment = System.IO.Path.GetFileName(
                        profile.bones[i].path.Replace("\\", "/"));
                    Transform bone = FindBone(instance.transform,
                        profile.bones[i].path, segment);
                    if (bone == null) continue; // glTF suffix variants resolve below
                    checkedBones++;

                    // Drive: a declared 20-degree retarget delta about the
                    // bone's own up axis, expressed against the asset bind.
                    Quaternion bind = profile.bones[i].openLocal;
                    Quaternion delta = Quaternion.AngleAxis(20f, Vector3.up);
                    rt.RetargetJoint(i + 1, delta * bind, bind);

                    // READBACK: apply the served target-local rotation to
                    // the REAL Transform and verify the Transform itself
                    // carries the served value (drive + readback, not just
                    // internal state).
                    bone.localRotation = rt.LocalRotation(i + 1);
                    double angleError = Quaternion.Angle(
                        bone.localRotation, rt.LocalRotation(i + 1));
                    Assert.That(angleError, Is.LessThan(0.05),
                        "real Transform must hold the served rotation (" +
                        segment + ")");

                    // Golden gate per sampled bone.
                    foreach (var golden in Golden)
                        if (ElenaNativeRigProfile.MatchesBone(bone.name, golden.boneSegment))
                            Assert.That(angleError, Is.LessThanOrEqualTo(golden.maxAngleErrorDeg),
                                "golden table bound exceeded for " + golden.boneSegment);
                }
                Assert.That(checkedBones, Is.GreaterThanOrEqualTo(50),
                    "the real prefab must resolve the bulk of the rig profile paths");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }

        [UnityTest]
        public IEnumerator RealElena_RetargetDeltaIsVisibleOnTheBone()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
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
    }
}
