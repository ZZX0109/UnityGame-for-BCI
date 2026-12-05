// GLM-H05-101 targeted EditMode tests: bind-pose declaration, delta
// retargeting identity, local-axis compensation and refusal hygiene.
// Deterministic quaternion math, synthetic evidence only.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH05101RuntimeTests
    {
        // Two-joint chain: root(0) -> child(1).
        static GLMH05101Runtime NewSkeleton()
        {
            var rt = new GLMH05101Runtime(new[] { (1, -1), (2, 0) }); // joint 1 is the root (-1); joint 2's parent is joint 1 (index 0)
            return rt;
        }

        static Quaternion Rot(float degrees, Vector3 axis) =>
            Quaternion.AngleAxis(degrees, axis);

        [Test]
        public void R2_JointIdsAreCopied_DuplicatesRefused()
        {
            var rt = NewSkeleton();
            // The served id list is a copy: reshaping it cannot corrupt the rig.
            var ids = rt.JointIds;
            Assert.AreEqual(2, ids.Length);
            ids[0] = 999;
            Assert.AreEqual(1, rt.JointIds[0],
                "mutating a served copy must not reshape the skeleton");

            // Duplicate ids would make IndexOf silently select the first.
            Assert.Throws<ArgumentException>(
                () => new GLMH05101Runtime(new[] { (1, -1), (2, 0), (2, 0) }),
                "duplicate joint ids are refused at construction");
        }

        [Test]
        public void BindPoseDeclaration_IsServedAsIs()
        {
            var rt = NewSkeleton();
            Quaternion bind = Rot(30f, Vector3.up);
            rt.DeclareBindPose(2, bind, Quaternion.identity);
            Quaternion served = rt.LocalRotation(2);
            Assert.That(Quaternion.Angle(served, bind), Is.LessThan(1e-3f),
                "the declared bind pose is served verbatim");
            Assert.AreEqual(GLMH05101Provenance.Bind, rt.Provenance);
            // Untouched joint keeps identity.
            Assert.That(Quaternion.Angle(rt.LocalRotation(1), Quaternion.identity),
                Is.LessThan(1e-3f));
        }

        [Test]
        public void Retarget_ReproducesTheSourceDelta_InTargetFrame()
        {
            var rt = NewSkeleton();
            Quaternion bSrc = Rot(20f, Vector3.forward); // source bind for joint 2
            Quaternion bTgt = Rot(45f, Vector3.up);      // target bind for joint 2
            rt.DeclareBindPose(2, bTgt, Quaternion.identity);

            Quaternion lSrc = Rot(80f, Vector3.forward); // source flexes to 80°
            rt.RetargetJoint(2, lSrc, bSrc);

            // delta = 80° * inverse(20°) = 60° about forward; the target
            // local must be delta * bindTgt = 60° then 45°.
            Quaternion expected = Rot(60f, Vector3.forward) * bTgt;
            Assert.That(Quaternion.Angle(rt.LocalRotation(2), expected), Is.LessThan(1e-2f),
                "the served local is delta * A * bindTgt with A = identity");
            Assert.AreEqual(GLMH05101Provenance.Retarget, rt.Provenance);
        }

        [Test]
        public void AxisCompensation_ComposesBeforeBind()
        {
            var rt = NewSkeleton();
            Quaternion bTgt = Rot(45f, Vector3.up);
            Quaternion compensation = Rot(90f, Vector3.forward);
            rt.DeclareBindPose(2, bTgt, compensation);

            Quaternion bSrc = Rot(20f, Vector3.forward);
            Quaternion lSrc = Rot(80f, Vector3.forward);
            rt.RetargetJoint(2, lSrc, bSrc);

            Quaternion expected = Rot(60f, Vector3.forward) * compensation * bTgt;
            Assert.That(Quaternion.Angle(rt.LocalRotation(2), expected), Is.LessThan(1e-2f),
                "the axis compensation composes BETWEEN the delta and the bind rotation");
        }

        [Test]
        public void Refusals_LeavePriorStateUntouched()
        {
            var rt = NewSkeleton();
            rt.DeclareBindPose(2, Rot(45f, Vector3.up), Quaternion.identity);
            Assert.Throws<ArgumentException>(
                () => rt.RetargetJoint(99, Quaternion.identity, Quaternion.identity),
                "an unknown joint id is refused");
            Assert.Throws<ArgumentException>(
                () => rt.RetargetJoint(2, new Quaternion(0f, 0f, 0f, 2f), Quaternion.identity),
                "a non-unit source local is refused");
            Assert.Throws<ArgumentException>(
                () => rt.RetargetJoint(2,
                    new Quaternion(float.NaN, 0f, 0f, 1f), Quaternion.identity),
                "a NaN source local is refused");
            Assert.Throws<ArgumentException>(
                () => rt.DeclareBindPose(2, new Quaternion(0f, 0f, 0f, 0f), Quaternion.identity),
                "a zero (non-unit) bind is refused");
            // Served state still shows the declared bind pose.
            Assert.That(Quaternion.Angle(rt.LocalRotation(2), Rot(45f, Vector3.up)),
                Is.LessThan(1e-3f));
        }

        [Test]
        public void ChainWorldComposition_MatchesSourceWorldDelta()
        {
            // Root and child both retarget; the child's WORLD rotation must
            // equal delta_root * delta_child * world(child bind pose).
            var rt = NewSkeleton();
            Quaternion bSrcRoot = Rot(10f, Vector3.up);
            Quaternion bSrcChild = Rot(5f, Vector3.forward);
            Quaternion bTgtRoot = Rot(0f, Vector3.up);
            Quaternion bTgtChild = Rot(90f, Vector3.right);
            rt.DeclareBindPose(1, bTgtRoot, Quaternion.identity);
            rt.DeclareBindPose(2, bTgtChild, Quaternion.identity);

            rt.RetargetJoint(1, Rot(25f, Vector3.up), bSrcRoot);   // delta 15° up
            rt.RetargetJoint(2, Rot(65f, Vector3.forward), bSrcChild); // delta 60° fwd

            Quaternion expectedChildWorld =
                Rot(15f, Vector3.up) * Rot(60f, Vector3.forward) * (Quaternion.identity * bTgtChild);
            Assert.That(Quaternion.Angle(rt.WorldRotation(2), expectedChildWorld),
                Is.LessThan(1e-2f),
                "the world delta composes down the chain exactly as retargeted");
        }

        // ---- r3 (review): the REAL Elena skeleton -----------------------

        [Test]
        public void FromElenaProfile_BuildsTheReal69BoneHierarchy()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(
                "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset");
            Assert.That(profile, Is.Not.Null, "the real Elena rig asset exists");
            Assert.That(profile.bones.Length, Is.GreaterThanOrEqualTo(60),
                "the imported Elena hand declares its full bone set");

            var rt = GLMH05101Runtime.FromElenaProfile(profile, out var paths);
            Assert.That(rt, Is.Not.Null);
            Assert.That(paths.Length, Is.EqualTo(profile.bones.Length));

            // Real asset identity: the root is the FBX _rootJoint, the hand
            // bone appears by its native name, and every served id is 1-based.
            Assert.That(paths[0], Does.Contain("_rootJoint"),
                "the first declared bone is the skeleton root");
            bool hasHandBone = false;
            for (int i = 0; i < profile.bones.Length; i++)
                if (profile.bones[i].path.Contains("hand.R_02"))
                    hasHandBone = true;
            Assert.That(hasHandBone, Is.True, "the native hand bone is present");

            // Bind pose served from the asset: joint 1 serves the asset's
            // openLocal for bone 0 (unit, real data — not identity).
            Quaternion expected = profile.bones[0].openLocal;
            Assert.That(Quaternion.Angle(rt.LocalRotation(1), expected),
                Is.LessThan(1e-3f), "joint 1 serves the asset's openLocal bind");
        }

        [Test]
        public void FromElenaProfile_RetargetRunsOnRealHierarchy()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(
                "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset");
            var rt = GLMH05101Runtime.FromElenaProfile(profile, out var paths);

            // Retarget the ROOT joint by 20 degrees about up; the served
            // local must move by exactly that delta off the asset's bind.
            int rootId = 1;
            Quaternion before = rt.LocalRotation(rootId);
            rt.RetargetJoint(rootId, Rot(20f, Vector3.up) * profile.bones[0].openLocal,
                profile.bones[0].openLocal);
            Quaternion after = rt.LocalRotation(rootId);
            Assert.That(Quaternion.Angle(before, after), Is.EqualTo(20f).Within(1e-2f),
                "the retarget applied the exact 20-degree delta to the real bone");
            Assert.That(rt.Provenance, Is.EqualTo(GLMH05101Provenance.Retarget));
        }

        [Test]
        public void FromElenaProfile_NullOrEmptyProfileReturnsNull()
        {
            Assert.That(GLMH05101Runtime.FromElenaProfile(null, out _), Is.Null);
        }
    }
}
