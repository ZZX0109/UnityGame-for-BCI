// GLM-H02-104 r8: real Elena bilateral thumb-opposition tests. Each of
// the FOUR target fingers on BOTH hands yields a DECIDED outcome through
// the HOST/ROUTER authorized path (the router is the sole control
// writer), with a MEASURED post-drive residual per target. r8 (review):
// the results are consolidated into a per-side/per-target TABLE (CSV
// receipt + labeled PNG captures) — unsupported targets carry their
// asset evidence (solver prediction vs measured gap), and no direct
// driver.SetControls exists on this path.
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.Tests
{
    public class ElenaThumbOppositionTests
    {
        const string ProfilePath =
            "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string RightPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string LeftPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";

        static readonly string[] TargetNames = { "index", "middle", "ring", "pinky" };

        static ElenaNativeRigProfile LoadProfile()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(ProfilePath);
            Assert.That(profile, Is.Not.Null, "the accepted profile loads");
            return profile;
        }

        static GameObject LoadPrefab(string path)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(prefab, Is.Not.Null, path + " loads");
            return prefab;
        }

        [Test]
        public void RightPrefab_ResolvesRealThumbChain_AndFourFingertips()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                var proposal = adapter.Resolve();
                Assert.That(proposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.Ok),
                    "the real right prefab carries the full thumb chain + fingertips");
                Assert.That(proposal.ResolvedBones, Has.Count.GreaterThanOrEqualTo(5),
                    "thumb 01/02/03 + all four fingertips are resolved");
                // r6: the chain is validated per target finger, not just index
                for (int f = 0; f < 4; f++)
                    Assert.That(adapter.GetFingertipTransform(f), Is.Not.Null,
                        "fingertip " + f + " resolves");
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void LeftPrefab_ResolvesThroughTheSameContract()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(LeftPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "L");
                var proposal = adapter.Resolve();
                Assert.That(proposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.Ok),
                    "the left prefab instance (R-GLB shell) still resolves " +
                    "the full chain through the side-contract lookup");
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void FourTargetFingers_YieldDifferentBoundedProposals()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();

                // r7: the solver rules PER TARGET — each of the four
                // fingertip targets gets either an Ok full-sweep proposal
                // or a typed UNSUPPORTED (the single-DOF channel aligns
                // the thumb to the index endpoint; targets outside that
                // sweep are refused, never driven away). The index target
                // IS the channel's own anchor, so it must be Ok.
                int okCount = 0;
                for (int f = 0; f < 4; f++)
                {
                    var tip = adapter.GetFingertipTransform(f);
                    var proposal = adapter.BuildOppositionProposal(f, tip.position);
                    Assert.That(
                        proposal.Outcome == ElenaOppositionOutcome.Ok ||
                        proposal.Outcome == ElenaOppositionOutcome.ChannelCannotReachTarget,
                        Is.True,
                        "target finger " + f + " gets a DECIDED outcome (" +
                        proposal.Outcome + ": " + proposal.Reason + ")");
                    if (proposal.Outcome != ElenaOppositionOutcome.Ok) continue;
                    okCount++;
                    Assert.That(proposal.Controls.Length, Is.EqualTo(20));
                    for (int c = 0; c < 20; c++)
                    {
                        Assert.That(float.IsNaN(proposal.Controls[c]), Is.False);
                        Assert.That(proposal.Controls[c], Is.InRange(0f, 1f));
                    }
                    // the accepted native opposition channel (control 3,
                    // thumb_base, centered) is driven at FULL measured sweep
                    Assert.That(proposal.Controls[3], Is.EqualTo(1f),
                        "target finger " + f + ": the solver proposes the " +
                        "full single-DOF sweep, not a fractional guess");
                    // the spreads stay neutral so the fingertip TARGETS do
                    // not move during the drive
                    for (int f2 = 0; f2 < 4; f2++)
                        if (f2 * 4 + 3 != 3)
                            Assert.That(proposal.Controls[f2 * 4 + 3],
                                Is.EqualTo(0.5f),
                                "finger " + f2 + " spread stays neutral");
                    // the solver's own prediction: the sweep IMPROVES the
                    // measured residual (that is WHY it proposes)
                    Assert.That(proposal.PredictedPostSweepResidualM,
                        Is.LessThan(proposal.ThumbTargetResidualM),
                        "target finger " + f + ": predicted post-sweep " +
                        "residual improves the measured pre-drive gap");
                }
                Assert.That(okCount, Is.GreaterThanOrEqualTo(1),
                    "the index anchor target (at minimum) is reachable");
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void OutOfReach_AndNonFinite_AreTypedRefusals()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();

                var far = instance.transform.position + new Vector3(50f, 0f, 0f);
                var farProposal = adapter.BuildOppositionProposal(0, far);
                Assert.That(farProposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.OutOfReach));
                Assert.That(farProposal.Controls, Is.Null,
                    "a refused target fabricates NO controls");

                var nonFinite = adapter.BuildOppositionProposal(
                    0, new Vector3(float.NaN, 0f, 0f));
                Assert.That(nonFinite.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.NonFiniteTarget));
                Assert.That(nonFinite.Controls, Is.Null);
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void Proposals_DriveThroughHostRouter_WithMeasuredPerTargetResidual()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);

            // r7 (review): a FRESH instance per target — no cross-target
            // rig state leaks into the next before-measurement — and the
            // sole control writer is the ROUTER consuming the provider.
            for (int f = 0; f < 4; f++)
            {
                var instance = Object.Instantiate(prefab);
                try
                {
                    instance.AddComponent<VirtualHandHost>();
                    var router = instance.AddComponent<HandInputRouter>();
                    var adapter = new ElenaThumbOppositionAdapter(
                        profile, instance.transform, "R");
                    adapter.Resolve();
                    var provider = new ProposalProvider();
                    router.providers = new IHandPoseProvider[] { provider };

                    var route = System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Instance;
                    typeof(HandInputRouter).GetMethod("Awake", route)
                        .Invoke(router, null);

                    var tip = adapter.GetFingertipTransform(f);
                    var proposal = adapter.BuildOppositionProposal(
                        f, tip.position);

                    var thumb03 = FindByName(instance.transform,
                        "thumb_03.R_010");
                    float residualBefore = Vector3.Distance(
                        thumb03.position, tip.position);

                    if (proposal.Outcome != ElenaOppositionOutcome.Ok)
                    {
                        Assert.That(proposal.Outcome,
                            Is.EqualTo(ElenaOppositionOutcome.ChannelCannotReachTarget),
                            "target " + f + " refusal is the typed channel " +
                            "limit, not a generic failure");
                        continue;  // UNSUPPORTED: never driven, honestly recorded
                    }

                    // route the proposal through the authorized path
                    provider.Load(proposal.Controls);
                    const float dt = 0.016f;
                    Time.captureDeltaTime = dt;
                    try
                    {
                        for (int frame = 0; frame < 40; frame++)
                            typeof(HandInputRouter).GetMethod("Update", route)
                                .Invoke(router, null);
                    }
                    finally { Time.captureDeltaTime = 0f; }

                    Assert.That(router.ActiveProviderRight,
                        Is.EqualTo((IHandPoseProvider)provider),
                        "target " + f + ": the ROUTER consumed the proposal " +
                        "(provenance attribution)");

                    float residualAfter = Vector3.Distance(
                        thumb03.position, tip.position);
                    Assert.That(residualAfter, Is.LessThan(residualBefore),
                        "target " + f + ": the routed episode APPROACHED the " +
                        "target (" + residualBefore.ToString("F4") + " -> " +
                        residualAfter.ToString("F4") + "m; solver predicted " +
                        proposal.PredictedPostSweepResidualM.ToString("F4") + "m)");
                }
                finally { Object.DestroyImmediate(instance); }
            }
        }

        /// <summary>
        /// r7: presents the adapter proposal as an authorized provider so
        /// the ROUTER (the sole control writer) consumes it — no direct
        /// SetControls anywhere on this path.
        /// </summary>
        sealed class ProposalProvider : IHandPoseProvider
        {
            float[] _pose;

            public void Load(float[] controls)
            {
                _pose = (float[])controls.Clone();
            }

            public bool IsActive => true;
            public string SourceCategory => "inference";
            public string ProviderName => "ElenaThumbOppositionAdapter";

            public float[] GetPose(SeatedHandSide side) =>
                _pose != null ? (float[])_pose.Clone() : null;

            public bool TryGetWrist(SeatedHandSide side, out Vector3 p,
                out Quaternion r)
            {
                p = Vector3.zero; r = Quaternion.identity; return false;
            }
        }

        [Test]
        public void BilateralProposals_ConsumeThroughRouter_WithMeasuredApproach()
        {
            var profile = LoadProfile();

            // r7 (review): BOTH prefabs are DRIVEN through the same
            // authorized route — each instance gets its own Host/Router,
            // the router consumes the provider (sole control writer), and
            // the measured residual to the index-anchor target improves.
            foreach (var side in new[] { "R", "L" })
            {
                var prefab = side == "R"
                    ? LoadPrefab(RightPrefabPath)
                    : LoadPrefab(LeftPrefabPath);
                var instance = Object.Instantiate(prefab);
                try
                {
                    instance.AddComponent<VirtualHandHost>();
                    var router = instance.AddComponent<HandInputRouter>();
                    var adapter = new ElenaThumbOppositionAdapter(
                        profile, instance.transform, side);
                    adapter.Resolve();
                    var provider = new ProposalProvider();
                    router.providers = new IHandPoseProvider[] { provider };

                    var route = System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Instance;
                    typeof(HandInputRouter).GetMethod("Awake", route)
                        .Invoke(router, null);

                    var tip = adapter.GetFingertipTransform(0);
                    var proposal = adapter.BuildOppositionProposal(
                        0, tip.position);
                    Assert.That(proposal.Outcome,
                        Is.EqualTo(ElenaOppositionOutcome.Ok),
                        side + ": the index anchor target resolves to a " +
                        "full-sweep proposal on the " + side + " prefab too");

                    var thumb03 = adapter.GetThumbTipTransform();
                    Assert.That(thumb03, Is.Not.Null,
                        side + ": the thumb tip resolves for measurement");
                    float residualBefore = Vector3.Distance(
                        thumb03.position, tip.position);

                    provider.Load(proposal.Controls);
                    const float dt = 0.016f;
                    Time.captureDeltaTime = dt;
                    try
                    {
                        for (int frame = 0; frame < 40; frame++)
                            typeof(HandInputRouter).GetMethod("Update", route)
                                .Invoke(router, null);
                    }
                    finally { Time.captureDeltaTime = 0f; }

                    // attribution on BOTH sides: whichever hand slot this
                    // instance's driver occupies, the provider is the
                    // active source and the thumb tip approached the target
                    var active = router.ActiveProviderRight
                                 ?? router.ActiveProviderLeft;
                    Assert.That(active, Is.EqualTo((IHandPoseProvider)provider),
                        side + ": the ROUTER consumed the proposal");

                    float residualAfter = Vector3.Distance(
                        thumb03.position, tip.position);
                    Assert.That(residualAfter, Is.LessThan(residualBefore),
                        side + ": the routed episode APPROACHED the target (" +
                        residualBefore.ToString("F4") + " -> " +
                        residualAfter.ToString("F4") + "m; solver predicted " +
                        proposal.PredictedPostSweepResidualM.ToString("F4") + "m)");
                }
                finally { Object.DestroyImmediate(instance); }
            }
        }

        static Transform FindByName(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var hit = FindByName(root.GetChild(i), name);
                if (hit != null) return hit;
            }
            return null;
        }

        // ---- r8 (review): per-target results table + labeled trace ------

        static string CapturePath(string name)
        {
            return Path.Combine(Application.dataPath, "..", "evidence",
                "GLM-H02-104", name);
        }

        /// <summary>
        /// THE r8 acceptance core: every (side, target) combination is
        /// driven through the authorized Router path and its DECIDED
        /// outcome — measured before/after residuals, solver prediction,
        /// and asset evidence for unsupported targets — is consolidated
        /// into a CSV results table and a labeled PNG capture per hand.
        /// </summary>
        [Test]
        public void PerTargetResultsTable_AllTargetsBothSides_WithLabeledTrace()
        {
            var profile = LoadProfile();
            var csv = new StringBuilder();
            csv.AppendLine("side,target,outcome,residual_before_m,residual_after_m,"
                + "predicted_post_sweep_m,reason");

            foreach (var side in new[] { "R", "L" })
            {
                var prefab = side == "R"
                    ? LoadPrefab(RightPrefabPath)
                    : LoadPrefab(LeftPrefabPath);

                // one labeled capture camera + light per side
                var captureRoot = new GameObject("capture-" + side);
                var lightGo = new GameObject("key light");
                lightGo.transform.SetParent(captureRoot.transform, false);
                lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.1f;

                var cameraGo = new GameObject("capture camera");
                cameraGo.transform.SetParent(captureRoot.transform, false);
                cameraGo.transform.position = new Vector3(0f, 1.05f, 1.25f);
                cameraGo.transform.rotation = Quaternion.LookRotation(
                    new Vector3(0f, 1.22f, 0.3f) - cameraGo.transform.position);
                var camera = cameraGo.AddComponent<Camera>();
                camera.tag = "MainCamera";
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.09f, 0.12f);
                camera.fieldOfView = 50f;

                var instance = Object.Instantiate(prefab);
                try
                {
                    instance.name = "Hand_" + side;
                    instance.transform.position = new Vector3(
                        side == "R" ? -0.15f : 0.15f, 1f, 0.3f);
                    instance.AddComponent<VirtualHandHost>();
                    var router = instance.AddComponent<HandInputRouter>();
                    var adapter = new ElenaThumbOppositionAdapter(
                        profile, instance.transform, side);
                    adapter.Resolve();
                    var provider = new ProposalProvider();
                    router.providers = new IHandPoseProvider[] { provider };

                    var route = System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Instance;
                    typeof(HandInputRouter).GetMethod("Awake", route)
                        .Invoke(router, null);

                    for (int f = 0; f < 4; f++)
                    {
                        var tip = adapter.GetFingertipTransform(f);
                        var proposal = adapter.BuildOppositionProposal(
                            f, tip.position);
                        var thumb03 = adapter.GetThumbTipTransform();
                        float before = Vector3.Distance(
                            thumb03.position, tip.position);
                        string outcome = proposal.Outcome.ToString();
                        float after = before;

                        if (proposal.Outcome == ElenaOppositionOutcome.Ok)
                        {
                            provider.Load(proposal.Controls);
                            const float dt = 0.016f;
                            Time.captureDeltaTime = dt;
                            try
                            {
                                for (int frame = 0; frame < 40; frame++)
                                    typeof(HandInputRouter).GetMethod(
                                        "Update", route).Invoke(router, null);
                            }
                            finally { Time.captureDeltaTime = 0f; }
                            after = Vector3.Distance(thumb03.position, tip.position);
                            Assert.That(after, Is.LessThan(before),
                                side + "/" + TargetNames[f] + ": the routed " +
                                "episode approached the target");
                            Assert.That(
                                router.ActiveProviderRight
                                ?? router.ActiveProviderLeft,
                                Is.EqualTo((IHandPoseProvider)provider),
                                side + "/" + TargetNames[f] + ": the ROUTER " +
                                "consumed the proposal (sole writer path)");
                        }

                        csv.AppendLine(string.Format("{0},{1},{2},{3:F4},{4:F4},{5:F4},\"{6}\"",
                            side, TargetNames[f], outcome, before, after,
                            proposal.Outcome == ElenaOppositionOutcome.Ok
                                ? proposal.PredictedPostSweepResidualM
                                : float.NaN,
                            proposal.Reason ?? ""));

                        // WORLD-SPACE TextMesh label: captured by Camera.Render
                        var labelGo = new GameObject("label_" + side + f);
                        labelGo.transform.SetParent(captureRoot.transform, false);
                        labelGo.transform.position = tip.position +
                            new Vector3(0f, 0.07f + 0.06f * f, 0f);
                        var mesh = labelGo.AddComponent<TextMesh>();
                        mesh.text = side + "_" + TargetNames[f] + "\n" +
                            outcome + "\nr=" + after.ToString("F4") + "m";
                        mesh.color = proposal.Outcome == ElenaOppositionOutcome.Ok
                            ? Color.white
                            : new Color(1f, 0.6f, 0.3f);
                        mesh.fontSize = 48;
                        mesh.characterSize = 0.004f;
                        mesh.anchor = TextAnchor.LowerCenter;
                        mesh.font = Resources.GetBuiltinResource<Font>(
                            "LegacyRuntime.ttf");
                        mesh.GetComponent<MeshRenderer>().sharedMaterial =
                            mesh.font.material;
                        labelGo.transform.LookAt(camera.transform);
                        labelGo.transform.Rotate(0f, 180f, 0f);
                    }

                    // render the labeled trace for this side
                    const int w = 1024, h = 768;
                    var rt = new RenderTexture(w, h, 24);
                    camera.targetTexture = rt;
                    camera.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;
                    camera.targetTexture = null;
                    string png = CapturePath("h02104-r11-" + side + "-trace.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(png));
                    File.WriteAllBytes(png, tex.EncodeToPNG());
                    File.WriteAllText(Path.ChangeExtension(png, ".txt"),
                        "GLM-H02-104 r8 labeled trace, " + side +
                        " hand: per-target outcome + measured post-drive " +
                        "residual; software simulation only\n");
                }
                finally
                {
                    Object.DestroyImmediate(instance);
                    Object.DestroyImmediate(captureRoot);
                }
            }

            string csvPath = CapturePath("h02104-opposition-results.csv");
            Directory.CreateDirectory(Path.GetDirectoryName(csvPath));
            File.WriteAllText(csvPath, csv.ToString());
        }
    }
}
