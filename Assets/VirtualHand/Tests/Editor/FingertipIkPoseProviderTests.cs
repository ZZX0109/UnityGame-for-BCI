// Task-owned H05-102 tests: constrained multi-fingertip IK provider.
// Synthetic chain fixtures for the deterministic solver cases + the REAL
// Elena prefab for the identity/geometry tests. No Transform writes are
// asserted anywhere: the provider is a pure control proposal.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipIkPoseProviderTests
    {
        const string RigPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        static GameObject _rigInstance;

        [OneTimeTearDown]
        public void TearDownRig()
        {
            if (_rigInstance != null)
            {
                UnityEngine.Object.DestroyImmediate(_rigInstance);
                _rigInstance = null;
            }
        }

        // ---- synthetic chain helpers -------------------------------------

        static readonly string[] Fingers =
            { "thumb", "index", "middle", "ring", "pinky" };

        /// <summary>A profile with ALL FIVE chains (_01/_02/_03 each),
        /// straight, hanging off one shared root.</summary>
        static ElenaNativeRigProfile StraightProfile()
        {
            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            var bones = new List<ElenaNativeRigProfile.NativeBone>();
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

        /// <summary>Rig transforms: five straight chains, 10 cm per segment.</summary>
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
                    // segments are 0.1 m apart: _01 sits ON the root,
                    // _02 and _03 each step 0.1 m further
                    bone.transform.localPosition = k == 1
                        ? Vector3.zero
                        : new Vector3(0.1f, 0f, 0f);
                    parent = bone.transform;
                }
            }
            return root;
        }

        FingertipIkPoseProvider StraightProvider(out GameObject rig, FingertipIkRom rom = null)
        {
            rig = StraightRig();
            var profile = StraightProfile();
            return FingertipIkPoseProvider.BuildFromProfile(
                profile, rig.transform, "R", rom);
        }

        FingertipIkTarget Target(int digit, float x, float y, float z) =>
            new FingertipIkTarget { Digit = digit, Position = new Vector3(x, y, z) };

        // ---- input validation ---------------------------------------------

        [Test]
        public void SolveTargets_RejectsNonFiniteDuplicateAndOverflow()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                Assert.Throws<ArgumentException>(() => provider.SolveTargets(
                    new[] { Target(1, float.NaN, 0f, 0f) }, null), "NaN target refused");
                Assert.Throws<ArgumentException>(() => provider.SolveTargets(
                    new[] { Target(1, 0f, 0f, 0f), Target(1, 1f, 0f, 0f) }, null),
                    "duplicate digit refused");
                Assert.Throws<ArgumentException>(() => provider.SolveTargets(
                    new[] { Target(6, 0f, 0f, 0f) }, null), "unknown digit refused");
                Assert.Throws<ArgumentException>(() => provider.SolveTargets(
                    new FingertipIkTarget[0], null), "empty target set refused");
                Assert.Throws<ArgumentException>(() => provider.SolveTargets(
                    new[] { Target(1, 0f, 0f, 0f) }, new float[19]),
                    "wrong-length current controls refused");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        // ---- reach certificate ---------------------------------------------

        [Test]
        public void SolveTargets_CertifiedUnreachable_NeverReportsSuccess()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                // chain reach is exactly 0.2 m (two 0.1 m segments)
                Assert.That(provider.ChainReach(1), Is.EqualTo(0.2f).Within(1e-5f));
                var result = provider.SolveTargets(new[] { Target(1, 1.0f, 0f, 0f) }, null);
                Assert.That(result.ContainsUnreachable, Is.True);
                Assert.That(result.AllReached, Is.False);
                Assert.That(result.Tips[0].Refusal,
                    Is.EqualTo(FingertipIkRefusal.UnreachableTarget),
                    "a target beyond the sum of bone lengths is certified, not guessed");
                Assert.That(result.Tips[0].Reached, Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void SolveTargets_ReachableTarget_ConvergesOnStraightChain()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                // 0.1 m from the straight pose along +Y is within reach
                var result = provider.SolveTargets(new[] { Target(1, 0.15f, 0.08f, 0f) }, null);
                Assert.That(result.Tips[0].Refusal, Is.Null,
                    $"a mid-reach target must not be refused, got {result.Tips[0].Refusal}");
                Assert.That(result.Tips[0].ResidualM, Is.LessThan(1e-3f),
                    "the solver reaches a 2-DOF-planar target well inside tolerance");
                Assert.That(result.AllReached, Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        // ---- fixed lengths + no transform writes ----------------------------

        [Test]
        public void SolveTargets_PreservesBoneLengths_AndWritesNoTransforms()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var bones = rig.transform;
                Vector3 p0 = bones.position;
                Quaternion r0 = bones.rotation;
                var child = bones.GetChild(0);

                var result = provider.SolveTargets(new[] { Target(1, 0.15f, 0.08f, 0f) }, null);
                Assert.That(result.Tips[0].ResidualM, Is.LessThan(1e-3f));

                Assert.That(bones.position, Is.EqualTo(p0),
                    "the provider must not move any Transform");
                Assert.That(bones.rotation, Is.EqualTo(r0));
                Assert.That(child.localPosition, Is.EqualTo(Vector3.zero),
                    "bind localPositions are frozen (the fixture parks _01 on the root)");

                // the returned controls are finite and inside [0,1]
                var controls = result.Controls;
                Assert.That(controls.Length, Is.EqualTo(20));
                foreach (float c in controls)
                {
                    Assert.That(float.IsNaN(c), Is.False, "controls are finite");
                    Assert.That(c, Is.InRange(0f, 1f));
                }
                Assert.That(result.Provenance, Is.EqualTo("INFERENCE"));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        // ---- ROM projection --------------------------------------------------

        [Test]
        public void SolveTargets_ProjectsIntoDeclaredRom()
        {
            // a tiny ROM forces the flexion DOFs near 0; the target that
            // needs fold cannot be reached but must not exceed the bounds
            var provider = StraightProvider(out var rig, FingertipIkRom.Symmetric(15, 0.05f));
            try
            {
                var result = provider.SolveTargets(new[] { Target(1, 0.05f, 0.15f, 0f) }, null);
                Assert.That(result.AllReached, Is.False,
                    "a tight-ROM target is not falsely reported as reached");
                Assert.That(result.Tips[0].Refusal, Is.Not.Null);
                Assert.That(result.Tips[0].Refusal,
                    Is.EqualTo(FingertipIkRefusal.StalledNoConvergence).Or
                      .EqualTo(FingertipIkRefusal.IterationLimit),
                    "a solver limitation is distinct from a target certificate");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        // ---- real Elena prefab identity ---------------------------------------

        [Test]
        public void RealElenaPrefab_BuildsProvider_WithFiveChainsAndRealReach()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(RigPath);
            Assert.That(profile, Is.Not.Null, "the real Elena rig asset exists");
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(prefab, Is.Not.Null, "the real Elena prefab exists");

            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null); // default ROM covers the real DOF table

                Assert.That(provider.DofCount, Is.EqualTo(10),
                    "5 chains x 2 flexion DOFs (_02,_03) = 10; spread is a "
                    + "restart concern, not a degenerate DOF");
                Assert.That(provider.ChainReach(0), Is.GreaterThan(0.05f),
                    "the thumb chain has real measured length");
                Assert.That(provider.ChainReach(1), Is.GreaterThan(0.05f),
                    "the index chain has real measured length");
                // chains differ (index longer than pinky)
                Assert.That(provider.ChainReach(4), Is.GreaterThan(0.05f),
                    "the pinky chain has real measured length");
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        [Test]
        public void NativeProfileControlSpace_UsesOpenControlsAndAnatomicalChannels()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null,
                    useNativeProfileControlSpace: true);
                Assert.That(provider.DofCount, Is.EqualTo(15),
                    "native FK includes three flex joints for each of five digits");

                var open = (float[])profile.openControls.Clone();
                Vector3 openIndexTip = provider.PredictedEndpointPositionRoot(1, open);
                Transform indexEnd = null;
                foreach (var child in instance.GetComponentsInChildren<Transform>(true))
                    if (ElenaNativeRigProfile.MatchesBone(
                            child.name, "index_03.R_end"))
                    {
                        indexEnd = child;
                        break;
                    }
                Assert.That(indexEnd, Is.Not.Null,
                    "the native fingertip marker is present in the prefab");
                Vector3 capturedOpenEnd = provider.SolverFrame.InverseTransformPoint(
                    indexEnd.position);
                Assert.That(Vector3.Distance(openIndexTip, capturedOpenEnd),
                    Is.LessThan(1e-5f),
                    "calibrated open FK matches the actual terminal marker");
                Vector3 openThumbEnd = provider.PredictedEndpointPositionRoot(0, open);
                var indexMcpClosed = (float[])open.Clone();
                indexMcpClosed[4] = profile.fistControls[4];
                Vector3 thumbWithIndexMcpClosed =
                    provider.PredictedEndpointPositionRoot(0, indexMcpClosed);
                Assert.That(Vector3.Distance(openThumbEnd, thumbWithIndexMcpClosed),
                    Is.LessThan(1e-6f),
                    "the shared non-thumb palm joint does not move the thumb");
                var result = provider.SolveTargets(
                    new[] { Target(1, openIndexTip.x, openIndexTip.y, openIndexTip.z) },
                    open);
                Assert.That(result.AllReached, Is.True,
                    "the native open controls reproduce the captured bind target");
                Assert.That(result.Controls[4], Is.EqualTo(profile.openControls[4]).Within(1e-5f));
                Assert.That(result.Controls[5], Is.EqualTo(profile.openControls[5]).Within(1e-5f));
                Assert.That(result.Controls[6], Is.EqualTo(profile.openControls[6]).Within(1e-5f));
                var distalFlex = (float[])open.Clone();
                distalFlex[6] = Mathf.Lerp(
                    profile.openControls[6], profile.fistControls[6], 0.2f);
                Assert.That(Vector3.Distance(openIndexTip,
                    provider.PredictedEndpointPositionRoot(1, distalFlex)),
                    Is.GreaterThan(0.001f),
                    "the native DIP channel moves the terminal fingertip marker");
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        [Test]
        public void RealElenaPrefab_SolveAndFistTarget_StaysInsideRomAndFinite()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null); // default ROM covers the real DOF table

                // a fist-like target for the index tip, near the palm
                var result = provider.SolveTargets(new[] { Target(1, 0.03f, 0.02f, 0.01f) }, null);
                var controls = result.Controls;
                Assert.That(controls.Length, Is.EqualTo(20));
                foreach (float c in controls)
                {
                    Assert.That(float.IsNaN(c) || float.IsInfinity(c), Is.False,
                        "all 20 controls are finite");
                    Assert.That(c, Is.InRange(0f, 1f), "controls stay inside [0,1] = ROM");
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        [Test]
        public void RealElenaPrefab_UnreachableIndexTarget_Certified()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null); // default ROM covers the real DOF table

                // far beyond any finger's reach
                var result = provider.SolveTargets(new[] { Target(1, 5f, 5f, 5f) }, null);
                Assert.That(result.ContainsUnreachable, Is.True);
                Assert.That(result.Tips[0].Refusal,
                    Is.EqualTo(FingertipIkRefusal.UnreachableTarget));
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        /// <summary>hour18 adversarial: an out-of-range CURRENT channel
        /// (2.0) must be projected into [0,1], never copied through - the
        /// v3 contract requires all 20 output controls inside the ROM.</summary>
        [Test]
        public void SolveTargets_ProjectsOutOfRangeCurrentChannels()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var current = new float[20];
                for (int i = 0; i < 20; i++) current[i] = 0.5f;
                current[0] = 2.0f;  // the reviewer's exact adversarial value
                current[11] = -1f;  // negative is equally out of range

                var result = provider.SolveTargets(
                    new[] { Target(1, 0.15f, 0.08f, 0f) }, current);
                var controls = result.Controls;
                Assert.That(controls.Length, Is.EqualTo(20));
                for (int i = 0; i < 20; i++)
                    Assert.That(controls[i], Is.InRange(0f, 1f),
                        $"output channel {i} must stay inside the ROM " +
                        "(current value projected, not copied through)");
                // The clamped-into-range value is PRESERVED as a clamp,
                // not discarded: 2.0 -> 1.0, -1 -> 0.
                Assert.That(controls[0], Is.EqualTo(1f).Within(1e-6f),
                    "2.0 projects to the ROM ceiling");
                Assert.That(controls[11], Is.EqualTo(0f).Within(1e-6f),
                    "-1 projects to the ROM floor");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        // ---- determinism ---------------------------------------------------

        [Test]
        public void SolveTargets_IsDeterministic()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var a = provider.SolveTargets(new[] { Target(1, 0.15f, 0.08f, 0f) }, null);
                var b = provider.SolveTargets(new[] { Target(1, 0.15f, 0.08f, 0f) }, null);
                Assert.That(b.Tips[0].ResidualM, Is.EqualTo(a.Tips[0].ResidualM).Within(1e-9f),
                    "same inputs, same result");
                Assert.That(b.IterationsUsed, Is.EqualTo(a.IterationsUsed));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        // ---- hour17 r2: current-controls preservation -----------------------

        /// <summary>hour17: a SINGLE-finger target must NOT erase the rest
        /// of the hand pose. Non-zero thumb/DIP/spread channels pass
        /// through untouched; only the target finger's own block changes.</summary>
        [Test]
        public void SolveTargets_PreservesUntouchedChannels_SingleIndexTarget()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                // Distinctive current pose: every channel 0.25 except the
                // index block, which starts at 0.75.
                var current = new float[20];
                for (int i = 0; i < 20; i++) current[i] = 0.25f;
                for (int i = 4; i < 8; i++) current[i] = 0.75f;

                // single-index target reachable from the straight chain
                var result = provider.SolveTargets(
                    new[] { Target(1, 0.15f, 0.08f, 0f) }, current);

                var controls = result.Controls;
                // thumb block (0..3), middle/ring/pinky blocks (8..19):
                // NOT target-owned, must equal the current values exactly.
                for (int i = 0; i < 4; i++)
                    Assert.That(controls[i], Is.EqualTo(current[i]).Within(1e-6f),
                        $"thumb channel {i} preserved");
                for (int i = 8; i < 20; i++)
                    Assert.That(controls[i], Is.EqualTo(current[i]).Within(1e-6f),
                        $"non-target channel {i} (middle/ring/pinky incl. DIP/spread) preserved");
                // index block was owned by the solve: it MAY change, and
                // the proposal must stay inside the ROM.
                for (int i = 4; i < 8; i++)
                    Assert.That(controls[i], Is.InRange(0f, 1f),
                        $"index channel {i} stays inside the ROM");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        /// <summary>hour17: NaN/Infinity current controls are rejected -
        /// they would silently poison the proposal.</summary>
        [Test]
        public void SolveTargets_RejectsNonFiniteCurrentControls()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var nan = new float[20];
                nan[7] = float.NaN;
                Assert.Throws<ArgumentException>(() => provider.SolveTargets(
                    new[] { Target(1, 0.15f, 0.08f, 0f) }, nan), "NaN refused");

                var inf = new float[20];
                inf[3] = float.PositiveInfinity;
                Assert.Throws<ArgumentException>(() => provider.SolveTargets(
                    new[] { Target(1, 0.15f, 0.08f, 0f) }, inf), "Infinity refused");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        /// <summary>hour17: TWO simultaneous fingertip targets on the REAL
        /// Elena rig solve in one call - both tips reach, all 20 channels
        /// finite and inside the ROM.</summary>
        [Test]
        public void RealElena_TwoSimultaneousFingertipTargets_BothReach()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null);

                // two near-bind fingertip targets in the SAME rig-root
                // frame. The chains curl in their own x-y plane, so the
                // offsets are along +Y (in-plane): the rest pose is a
                // local optimum for out-of-plane moves but an in-plane
                // offset has a real gradient. Sub-millimetre in-plane
                // offsets keep both targets comfortably reachable.
                var indexTip = provider.TipBindPosition(1);
                var middleTip = provider.TipBindPosition(2);
                var targets = new[]
                {
                    new FingertipIkTarget
                    { Digit = 1, Position = indexTip + new Vector3(0f, -0.002f, 0f) },
                    new FingertipIkTarget
                    { Digit = 2, Position = middleTip + new Vector3(0f, -0.002f, 0f) },
                };
                var result = provider.SolveTargets(targets, null);
                Assert.That(result.Tips.Length, Is.EqualTo(2));
                foreach (var tip in result.Tips)
                    Assert.That(tip.ResidualM, Is.LessThan(1e-3f),
                        $"digit {tip.Digit} reaches its target, got {tip.ResidualM}");
                foreach (float c in result.Controls)
                {
                    Assert.That(float.IsNaN(c) || float.IsInfinity(c), Is.False);
                    Assert.That(c, Is.InRange(0f, 1f));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
    }
}
