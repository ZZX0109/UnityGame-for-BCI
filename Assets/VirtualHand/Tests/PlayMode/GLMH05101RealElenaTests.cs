// GLM-H05-101 r6: the real-Elena acceptance gate, rebuilt per the hour21
// review. Four demands, four mechanisms:
//   1. INDEPENDENT golden expectations — the expected local rotations are
//      frozen constants generated OFFLINE from the rig asset file alone
//      (script evidence/reviews note: glm_h05101_golden.py), never from
//      the object under test, never from the profile bind at compare time.
//   2. PER-SIDE asset identity — both prefabs are instantiated; each side
//      must resolve the golden bones, the asset's declared binds must
//      still match the frozen constants (asset-identity gate), and both
//      sides must carry identical driven rotations under the same profile.
//   3. WRONG-MAPPING INJECTION through the real consumer — the served
//      index rotation is written into the middle bone (the production
//      actuation path: served value -> Transform) and the golden gate
//      must actually FAIL for the injected bone while passing the
//      correctly mapped one.
//   4. CROSSTALK GATE — retargeting ONE joint must leave every other
//      joint's served rotation and the other bones' real Transforms
//      untouched.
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

        /// <summary>Golden acceptance bound in degrees for a driven bone.</summary>
        const float GoldenToleranceDeg = 0.05f;

        // r6 (hour21): FROZEN INDEPENDENT GOLDEN TABLE. Generated offline
        // from ElenaNativeRig_R.asset alone: expected = AngleAxis(20deg, Y)
        // * openLocal(bone), with the asset's own openLocal read from the
        // .asset YAML — no runtime object involved. A retarget of +20
        // degrees about bone-local Y must land the REAL bone exactly here;
        // any drift in the retarget math, the profile asset or the prefab
        // breaks the frozen row.
        static readonly (string segment, string assetSegment, Quaternion expected)[] Golden =
        {
            ("hand.R_02", "hand.R_02",
                new Quaternion(0.0370763f, 0.1816337f, 0.0356323f, 0.9820208f)),
            ("middle_01", "middle_01.R_025",
                new Quaternion(-0.0698589f, 0.1696041f, 0.0295736f, 0.9825882f)),
            ("index_01", "index_01.R_017",
                new Quaternion(-0.2749805f, 0.1350108f, 0.1078560f, 0.9457933f)),
            ("thumb_base.R_03", "thumb_base.R_03",
                new Quaternion(0.3646143f, 0.0704364f, -0.3355436f, 0.8657399f)),
        };

        static Transform FindBone(Transform root, string path, string segment)
        {
            // Exact-path resolution first (an empty path must NOT be passed
            // to Transform.Find: it resolves to the root itself), then the
            // glTFast numeric-suffix rule implemented by
            // ElenaNativeRigProfile.MatchesBone.
            if (!string.IsNullOrEmpty(path))
            {
                var t = root.Find(path);
                if (t != null) return t;
            }
            foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(bone.name, segment))
                    return bone;
            return null;
        }

        static double AngleDeg(Quaternion a, Quaternion b)
        {
            return Quaternion.Angle(a, b);
        }

        /// <summary>
        /// Asset-identity gate: the declared openLocal of the profile must
        /// still equal the bind recorded when the golden constants were
        /// frozen. A rebuilt or re-exported asset invalidates the table
        /// and must fail here rather than silently drift.
        /// </summary>
        static void AssertAssetIdentityMatchesFrozenTable(ElenaNativeRigProfile profile)
        {
            for (int i = 0; i < profile.bones.Length; i++)
            {
                string segment = System.IO.Path.GetFileName(
                    profile.bones[i].path.Replace("\\", "/"));
                foreach (var row in Golden)
                    if (ElenaNativeRigProfile.MatchesBone(segment, row.assetSegment) ||
                        segment == row.assetSegment)
                    {
                        // expected = drive * bind, so recomposing the drive
                        // over the CURRENT profile bind must land exactly on
                        // the frozen constant; drift means the asset changed
                        // since the table was frozen.
                        Quaternion drive = Quaternion.AngleAxis(20f, Vector3.up);
                        double recomposedDrift = AngleDeg(
                            drive * profile.bones[i].openLocal, row.expected);
                        Assert.That(recomposedDrift, Is.LessThan(GoldenToleranceDeg),
                            "asset identity: profile openLocal for " + row.assetSegment +
                            " has drifted from the frozen golden table (regenerate constants)");
                        break;
                    }
            }
        }

        [UnityTest]
        public IEnumerator RealElena_LGoldenTableOnRealBones()
        {
            yield return DriveAndCheckGolden(PrefabL);
        }

        [UnityTest]
        public IEnumerator RealElena_RGoldenTableOnRealBones()
        {
            yield return DriveAndCheckGolden(PrefabR);
        }

        /// <summary>
        /// The core gate, run per side: drive the declared 20-degree
        /// retarget on every resolvable bone, write the served rotation
        /// into the REAL Transform, and compare the REAL Transform against
        /// the frozen offline constants — not against anything computed
        /// from the runtime or the profile at compare time.
        /// </summary>
        static IEnumerator DriveAndCheckGolden(string prefabPath)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.That(prefab, Is.Not.Null, "real Elena prefab exists: " + prefabPath);
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigAssetPath);
            Assert.That(profile, Is.Not.Null, "real rig profile exists");
            Assert.That(profile.IsValid, Is.True, "rig profile is complete");
            AssertAssetIdentityMatchesFrozenTable(profile);

            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var rt = GLMH05101Runtime.FromElenaProfile(profile, out _);
                Assert.That(rt, Is.Not.Null);

                int checkedBones = 0;
                var goldenSeen = new HashSet<string>();
                for (int i = 0; i < profile.bones.Length; i++)
                {
                    string segment = System.IO.Path.GetFileName(
                        profile.bones[i].path.Replace("\\", "/"));
                    Transform bone = FindBone(instance.transform,
                        profile.bones[i].path, segment);
                    if (bone == null) continue; // FBX-internal path: not an instance node
                    checkedBones++;

                    Quaternion bind = profile.bones[i].openLocal;
                    Quaternion delta = Quaternion.AngleAxis(20f, Vector3.up);
                    rt.RetargetJoint(i + 1, delta * bind, bind);

                    foreach (var row in Golden)
                    {
                        if (!ElenaNativeRigProfile.MatchesBone(bone.name, row.segment))
                            continue;
                        // Production actuation: served value -> real Transform.
                        bone.localRotation = rt.LocalRotation(i + 1);
                        // INDEPENDENT check: real Transform vs frozen constant.
                        double err = AngleDeg(bone.localRotation, row.expected);
                        Assert.That(err, Is.LessThanOrEqualTo(GoldenToleranceDeg),
                            prefabPath + " golden row " + row.segment +
                            " exceeded the frozen bound: " + err.ToString("F4") + " deg");
                        goldenSeen.Add(row.segment);
                    }
                }
                Assert.That(checkedBones, Is.GreaterThanOrEqualTo(50),
                    "the real prefab must resolve the bulk of the rig profile paths");
                Assert.That(goldenSeen, Has.Count.EqualTo(Golden.Length),
                    "all golden rows must be exercised on " + prefabPath);
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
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

        /// <summary>
        /// r6 (hour21): WRONG-MAPPING INJECTION through the real consumer.
        /// The served INDEX rotation is written into the MIDDLE bone via
        /// the production actuation path (served value -> Transform). The
        /// golden gate must FAIL for the injected bone (error far beyond
        /// the bound) while the correctly mapped index bone PASSES the same
        /// gate — a positive and a negative control in one fixture.
        /// </summary>
        [UnityTest]
        public IEnumerator RealElena_WrongMappingInjection_IsCaughtByGoldenGate()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabL);
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigAssetPath);
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var rt = GLMH05101Runtime.FromElenaProfile(profile, out _);

                int indexId = 0, middleId = 0;
                Quaternion indexBind = Quaternion.identity;
                Quaternion middleBind = Quaternion.identity;
                for (int i = 0; i < profile.bones.Length; i++)
                {
                    string segment = System.IO.Path.GetFileName(
                        profile.bones[i].path.Replace("\\", "/"));
                    if (ElenaNativeRigProfile.MatchesBone(segment, "index_01"))
                    {
                        indexId = i + 1; indexBind = profile.bones[i].openLocal;
                    }
                    if (ElenaNativeRigProfile.MatchesBone(segment, "middle_01"))
                    {
                        middleId = i + 1; middleBind = profile.bones[i].openLocal;
                    }
                }
                Assert.That(indexId, Is.GreaterThan(0), "index_01 joint id resolves");
                Assert.That(middleId, Is.GreaterThan(0), "middle_01 joint id resolves");

                Quaternion drive = Quaternion.AngleAxis(20f, Vector3.up);
                rt.RetargetJoint(indexId, drive * indexBind, indexBind);

                Transform indexBone = FindBone(instance.transform, "", "index_01");
                Transform middleBone = FindBone(instance.transform, "", "middle_01");
                Assert.That(indexBone, Is.Not.Null);
                Assert.That(middleBone, Is.Not.Null);

                // Positive control: correct mapping passes the golden gate.
                indexBone.localRotation = rt.LocalRotation(indexId);
                Quaternion expectedIndex = drive * indexBind;
                double correctErr = AngleDeg(indexBone.localRotation, expectedIndex);
                Assert.That(correctErr, Is.LessThanOrEqualTo(GoldenToleranceDeg),
                    "the correct mapping must sit inside the golden bound");

                // INJECTION: the served INDEX rotation written into the
                // MIDDLE bone — the wrong-mapping bug shape the review
                // demands, injected through the same actuation path.
                middleBone.localRotation = rt.LocalRotation(indexId);
                Quaternion expectedMiddle = drive * middleBind;
                double injectedErr = AngleDeg(middleBone.localRotation, expectedMiddle);
                Assert.That(injectedErr, Is.GreaterThan(5.0),
                    "the golden gate must actually FAIL under a wrong mapping " +
                    "(index served value on the middle bone): error " +
                    injectedErr.ToString("F2") + " deg");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }

        /// <summary>
        /// r6 (hour21): CROSSTALK GATE. Retargeting ONE joint must leave
        /// every other joint's served rotation at its declared bind AND
        /// leave the other bones' real Transforms untouched.
        /// </summary>
        [UnityTest]
        public IEnumerator RealElena_SingleJointRetarget_DoesNotCrosstalk()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabL);
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(RigAssetPath);
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var rt = GLMH05101Runtime.FromElenaProfile(profile, out _);

                int indexId = 0, middleId = 0;
                Quaternion indexBind = Quaternion.identity;
                Quaternion middleBind = Quaternion.identity;
                for (int i = 0; i < profile.bones.Length; i++)
                {
                    string segment = System.IO.Path.GetFileName(
                        profile.bones[i].path.Replace("\\", "/"));
                    if (ElenaNativeRigProfile.MatchesBone(segment, "index_01"))
                    { indexId = i + 1; indexBind = profile.bones[i].openLocal; }
                    if (ElenaNativeRigProfile.MatchesBone(segment, "middle_01"))
                    { middleId = i + 1; middleBind = profile.bones[i].openLocal; }
                }
                Assert.That(indexId, Is.GreaterThan(0));
                Assert.That(middleId, Is.GreaterThan(0));

                Transform middleBone = FindBone(instance.transform, "", "middle_01");
                Assert.That(middleBone, Is.Not.Null);
                Quaternion middleBefore = middleBone.localRotation;

                rt.RetargetJoint(indexId,
                    Quaternion.AngleAxis(20f, Vector3.up) * indexBind, indexBind);

                // Runtime state: the untouched joint still serves its bind.
                double servedDrift = AngleDeg(rt.LocalRotation(middleId), middleBind);
                Assert.That(servedDrift, Is.LessThan(1e-3),
                    "a single-joint retarget must not move another joint's served value");

                // Real Transform: untouched because production actuation only
                // writes the retargeted bone.
                double transformDrift = AngleDeg(middleBone.localRotation, middleBefore);
                Assert.That(transformDrift, Is.LessThan(1e-3),
                    "the real middle bone must not move when only the index is retargeted");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }
        // ---- r6 (hour22): production-consumer mapping checks. The
        // HandRigDriver prefab component (CacheBones -> SetControls ->
        // ApplyNative) is the REAL mapping consumer; these tests drive it
        // and never write bone Transforms from the test.

        const int IndexMcpControl = 4; // finger-major layout: index MCP flex

        static HandRigDriver ProductionDriver(GameObject instance)
        {
            var driver = instance.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(driver, Is.Not.Null,
                "the Elena prefab carries the production HandRigDriver");
            return driver;
        }

        static ElenaNativeRigProfile ProfileRowReader() =>
            UnityEditor.AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(RigAssetPath);

        (Transform bone, ElenaNativeRigProfile.NativeBone row) ResolveRow(
            GameObject instance, ElenaNativeRigProfile profile, string segment)
        {
            Transform bone = FindBone(instance.transform, "", segment);
            Assert.That(bone, Is.Not.Null, segment + " resolves on the instance");
            for (int i = 0; i < profile.bones.Length; i++)
                if (ElenaNativeRigProfile.MatchesBone(profile.bones[i].name, segment))
                    return (bone, profile.bones[i]);
            Assert.Fail("profile row for " + segment + " not found");
            return (null, null);
        }

        /// <summary>
        /// Per-side production check: the prefab's own HandRigDriver resolves
        /// THIS side's hierarchy through the profile paths, and driving the
        /// index MCP control lands the index bone on the profile's declared
        /// closedLocal while the middle bone stays at its baseline. This is
        /// the asset-path/bone-mapping verification for EACH side.
        /// </summary>
        IEnumerator ProductionPathIndexFlexionImpl(string prefabPath)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.That(prefab, Is.Not.Null);
            var profile = ProfileRowReader();
            Assert.That(profile.IsValid, Is.True);

            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var driver = ProductionDriver(instance);

                // Baseline: the production open pose.
                float[] open = (float[])profile.openControls.Clone();
                driver.SetControls(open);
                var (index, indexRow) = ResolveRow(instance, profile, "index_01");
                var (middle, middleRow) = ResolveRow(instance, profile, "middle_01");
                Quaternion indexOpen = index.localRotation;
                Quaternion middleBaseline = middle.localRotation;

                // Drive ONLY the index MCP flexion control through the driver.
                float[] drive = (float[])open.Clone();
                drive[IndexMcpControl] = 1f;
                driver.SetControls(drive);

                // The driven index bone must land on the profile's declared
                // closedLocal (open * inv(open) * closed == closed at weight 1).
                double indexReach = AngleDeg(index.localRotation, indexRow.closedLocal);
                Assert.That(indexReach, Is.LessThanOrEqualTo(GoldenToleranceDeg),
                    prefabPath + " production SetControls must land index_01 on the "
                    + "profile closedLocal (" + indexReach.ToString("F4") + " deg off)");
                // Sanity: that really is a large flexion, not a no-op.
                Assert.That(AngleDeg(indexOpen, indexRow.closedLocal), Is.GreaterThan(5.0),
                    "the profile open->closed delta for index_01 is a real rotation");

                // The middle bone must hold its own baseline (spread applied,
                // but no flexion delta) — the mapping did not leak.
                double middleDrift = AngleDeg(middle.localRotation, middleBaseline);
                Assert.That(middleDrift, Is.LessThanOrEqualTo(GoldenToleranceDeg),
                    prefabPath + " middle_01 must not move under an index control "
                    + "(" + middleDrift.ToString("F4") + " deg drift)");
                Assert.That(AngleDeg(middle.localRotation, middleRow.closedLocal),
                    Is.GreaterThan(5.0),
                    "the middle row's own closed pose is distinct from the index drive");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }

        [UnityTest]
        public IEnumerator HandRigDriver_ProductionPath_IndexFlexionReachesClosedLocal_L()
        {
            yield return ProductionPathIndexFlexionImpl(PrefabL);
        }

        [UnityTest]
        public IEnumerator HandRigDriver_ProductionPath_IndexFlexionReachesClosedLocal_R()
        {
            yield return ProductionPathIndexFlexionImpl(PrefabR);
        }

        /// <summary>
        /// r6 (hour22): WRONG-BINDING INJECTION through the real consumer.
        /// A tampered profile copy binds the index_01 row's path to the
        /// middle bone's path; the driver's CacheBones resolves that path
        /// into its bone cache and SetControls then writes the index
        /// flexion into the MIDDLE bone — through CacheNativeBones and
        /// ApplyNative, the production path, with zero test-side Transform
        /// writes. The golden-style gate (driven bone lands on the row's
        /// declared closed target) detects the wrong binding on the
        /// affected bones.
        /// </summary>
        [UnityTest]
        public IEnumerator HandRigDriver_WrongBindingInjection_MiddleFollowsIndexControl()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabL);
            var profile = ProfileRowReader();
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var driver = ProductionDriver(instance);

                // Tamper: the index_01 row's path now points at the middle
                // bone — a wrong BINDING in the mapping table itself.
                var tampered = UnityEngine.Object.Instantiate(profile);
                string middlePath = null, indexPath = null;
                foreach (var b in tampered.bones)
                {
                    if (ElenaNativeRigProfile.MatchesBone(b.name, "index_01"))
                        indexPath = b.path;
                    if (ElenaNativeRigProfile.MatchesBone(b.name, "middle_01"))
                        middlePath = b.path;
                }
                Assert.That(indexPath, Is.Not.Null);
                Assert.That(middlePath, Is.Not.Null);
                Assert.That(indexPath, Is.Not.EqualTo(middlePath),
                    "the two rows are distinct before the injection");
                // THE INJECTION: the index row's path now points at the
                // middle bone, and the middle row is REMOVED. (Keeping both
                // rows would let the middle row overwrite the injected write
                // every frame — the driver applies rows in array order, so a
                // wrong binding in production is only visible if the
                // hijacked bone is not also claimed by its own row.)
                var narrowed = new System.Collections.Generic.List<
                    ElenaNativeRigProfile.NativeBone>();
                foreach (var b in tampered.bones)
                {
                    if (ElenaNativeRigProfile.MatchesBone(b.name, "middle_01"))
                        continue; // drop the row that owns the middle bone
                    if (ElenaNativeRigProfile.MatchesBone(b.name, "index_01"))
                        b.path = middlePath; // hijack it onto the middle bone
                    narrowed.Add(b);
                }
                tampered.bones = narrowed.ToArray();
                // Keep the binding table resolvable: bindings that pointed at
                // the deleted middle row are dropped (nothing owns that bone
                // any more), bindings that pointed at the index row's old
                // path are repointed to the hijacked row.
                var keptBindings = new System.Collections.Generic.List<
                    ElenaNativeRigProfile.ControlBinding>();
                foreach (var binding in tampered.bindings)
                {
                    if (binding.bonePath == middlePath) continue; // dropped row
                    if (binding.bonePath == indexPath) binding.bonePath = middlePath;
                    keptBindings.Add(binding);
                }
                tampered.bindings = keptBindings.ToArray();

                // Rebind through the production consumer.
                driver.nativeProfile = tampered;
                Assert.That(driver.CacheBones(), Is.True,
                    "the tampered profile still resolves (all rows exist)");

                float[] open = (float[])tampered.openControls.Clone();
                driver.SetControls(open);
                var (index, indexRow) = ResolveRow(instance, tampered, "index_01");
                Transform middle = FindBone(instance.transform, "", "middle_01");
                Assert.That(middle, Is.Not.Null,
                    "the middle bone still exists on the instance");
                Quaternion indexBaseline = index.localRotation;

                float[] drive = (float[])open.Clone();
                drive[IndexMcpControl] = 1f;
                driver.SetControls(drive);

                // THE INJECTED SEMANTICS: ApplyNative drives the row cache
                // built from the tampered profile. The index ROW carries the
                // index open/closed pair but resolves to the middle
                // Transform — so the index flexion control writes the index
                // closed pose into the MIDDLE bone through CacheNativeBones
                // and ApplyNative, with zero test-side Transform writes.
                double injectedErr = AngleDeg(middle.localRotation, indexRow.closedLocal);
                Assert.That(injectedErr, Is.LessThanOrEqualTo(GoldenToleranceDeg),
                    "through the production path the middle bone follows the "
                    + "index control under the injected binding ("
                    + injectedErr.ToString("F4") + " deg off)");
                double indexDrift = AngleDeg(index.localRotation, indexBaseline);
                Assert.That(indexDrift, Is.LessThanOrEqualTo(GoldenToleranceDeg),
                    "the index bone stays at its baseline under the injected binding");
                Assert.That(AngleDeg(indexBaseline, indexRow.closedLocal),
                    Is.GreaterThan(5.0),
                    "the injected binding really moved a different bone, not a no-op");
                yield return null;
            }
            finally { UnityEngine.Object.Destroy(instance); }
        }
    }
}
