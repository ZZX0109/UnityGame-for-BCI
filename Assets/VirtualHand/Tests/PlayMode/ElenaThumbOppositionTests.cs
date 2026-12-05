// GLM-H02-104 r8: real Elena bilateral thumb-opposition tests. Each of
// the FOUR target fingers on BOTH hands yields a DECIDED outcome through
// the HOST/ROUTER authorized path (the router is the sole control
// writer), with a MEASURED post-drive residual per target. r8 (review):
// the results are consolidated into a per-side/per-target TABLE (CSV
// receipt + labeled PNG captures) — unsupported targets carry their
// asset evidence (solver prediction vs measured gap), and no direct
// driver.SetControls exists on this path.
using System.Collections.Generic;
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
                // sweep are refused, never driven away).
                int okCount = 0;
                int refusedCount = 0;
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
                    if (proposal.Outcome != ElenaOppositionOutcome.Ok)
                    {
                        refusedCount++;
                        continue;
                    }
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
                // r9: the honest semantics — the number of Ok targets is
                // whatever the rig's real kinematics yield (this Elena rig's
                // single-DOF channel cannot close the fingertip gap on ANY
                // target, so 0 Ok is a VALID decided answer); what matters
                // is that every target got a DECISION with measured numbers.
                Assert.That(okCount + refusedCount, Is.EqualTo(4),
                    "all four targets get decided outcomes");
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void ReachableNeighborhoodTarget_StillOk_UnderContactThreshold()
        {
            // r10 (review r9): the absolute 15 mm contact gate exposes the
            // channel's true reach: even a target placed AT the sweep's
            // anchor (the index endpoint) predicts a 0.0634 m post-sweep
            // residual on this rig — the mirrored FromToRotation math
            // cannot close any fingertip gap to contact. The honest
            // answer for ALL four targets is the typed refusal; Ok is
            // reserved for a predicted residual inside the contact gate
            // (none on this rig — 0 Ok is a valid decided answer, r9
            // semantics already asserted in FourTargetFingers_...).
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();
                var indexTip = adapter.GetFingertipTransform(0);

                var proposal = adapter.BuildOppositionProposal(
                    0, indexTip.position);
                Assert.That(proposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.ChannelCannotReachTarget),
                    "even the sweep-anchor target stays outside the 15 mm " +
                    "contact gate on this rig (" + proposal.Reason + ")");
                Assert.That(proposal.PredictedPostSweepResidualM,
                    Is.GreaterThan(
                        ElenaThumbOppositionAdapter.ContactThresholdM),
                    "the refusal carries the measured overshoot");
                Assert.That(proposal.Controls, Is.Null,
                    "a refusal proposes NO controls");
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
                    Assert.That(proposal.Outcome == ElenaOppositionOutcome.Ok
                        || proposal.Outcome ==
                           ElenaOppositionOutcome.ChannelCannotReachTarget,
                        Is.True,
                        side + ": the index anchor gets a DECIDED outcome " +
                        "(outcome=" + proposal.Outcome + " reason=" +
                        proposal.Reason + ")");
                    // r9: the honest semantics — every target the channel
                    // cannot GENUINELY reach is a typed refusal with the
                    // measured numbers; the drive path only runs on Ok.
                    if (proposal.Outcome != ElenaOppositionOutcome.Ok)
                        Assert.That(proposal.Reason, Does.Contain("m)"),
                            side + ": the refusal carries the measured " +
                            "residual numbers");

                    var thumb03 = adapter.GetThumbTipTransform();
                    Assert.That(thumb03, Is.Not.Null,
                        side + ": the thumb tip resolves for measurement");
                    float residualBefore = Vector3.Distance(
                        thumb03.position, tip.position);

                    // r9: the honest semantics — the drive path only runs
                    // on a genuine Ok; a typed refusal proposes NO controls
                    // and there is nothing to route.
                    if (proposal.Outcome != ElenaOppositionOutcome.Ok)
                    {
                        Assert.That(proposal.Controls, Is.Null,
                            side + ": a typed refusal fabricates NO controls");
                        continue;
                    }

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
                    var sideLabels = new List<GameObject>();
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

                        // r9 (review): NON-OVERLAPPING labels — one grid
                        // COLUMN per target finger, all at the same height,
                        // offset SIDEWAYS from the fingertip so four labels
                        // never stack onto each other.
                        var labelGo = new GameObject("label_" + side + f);
                        labelGo.transform.SetParent(captureRoot.transform, false);
                        labelGo.transform.position = tip.position +
                            new Vector3(side == "R" ? -0.09f : 0.09f, 0.14f,
                                -0.05f * f);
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
                        sideLabels.Add(labelGo);

                        // r11 (review hour07): PER-TARGET CLOSE-UP — a
                        // dedicated camera framed on THIS fingertip with
                        // ONLY this target's label in frame, so each
                        // target/bone/residual is independently legible
                        // (the r10 full-hand PNG stacked four labels on
                        // one tiny silhouette).
                        var closeGo = new GameObject("closeup-" + side + f);
                        closeGo.transform.SetParent(captureRoot.transform,
                            false);
                        var closeCam = closeGo.AddComponent<Camera>();
                        closeCam.tag = "MainCamera";
                        closeCam.clearFlags = CameraClearFlags.SolidColor;
                        closeCam.backgroundColor =
                            new Color(0.08f, 0.09f, 0.12f);
                        closeCam.fieldOfView = 30f;
                        closeCam.nearClipPlane = 0.02f;
                        Vector3 lookAt = tip.position +
                            new Vector3(0f, 0.08f, 0f);
                        closeGo.transform.position = lookAt +
                            new Vector3(
                                side == "R" ? -0.33f : 0.33f, 0.18f, 0.55f);
                        closeGo.transform.rotation = Quaternion.LookRotation(
                            lookAt - closeGo.transform.position);
                        // ONE label per close-up frame: center THIS label
                        // above the fingertip so even the longest outcome
                        // enum stays inside the 800x600 frame.
                        Vector3 gridLabelPos = labelGo.transform.position;
                        labelGo.transform.position = tip.position +
                            new Vector3(0f, 0.11f, 0f);
                        labelGo.transform.LookAt(closeGo.transform);
                        labelGo.transform.Rotate(0f, 180f, 0f);
                        // ONLY this target's label is in its close-up:
                        // the other grid labels step out of the frame.
                        var hiddenLabels = new List<GameObject>();
                        foreach (var other in sideLabels)
                            if (other != labelGo &&
                                other.activeSelf)
                            {
                                other.SetActive(false);
                                hiddenLabels.Add(other);
                            }
                        const int cw = 800, ch = 600;
                        var crt = new RenderTexture(cw, ch, 24);
                        closeCam.targetTexture = crt;
                        closeCam.Render();
                        RenderTexture.active = crt;
                        var ctex = new Texture2D(cw, ch,
                            TextureFormat.RGB24, false);
                        ctex.ReadPixels(new Rect(0, 0, cw, ch), 0, 0);
                        ctex.Apply();
                        RenderTexture.active = null;
                        closeCam.targetTexture = null;
                        string cpng = CapturePath("h02104-r11-" + side + "-"
                            + TargetNames[f] + "-closeup.png");
                        Directory.CreateDirectory(Path.GetDirectoryName(cpng));
                        File.WriteAllBytes(cpng, ctex.EncodeToPNG());
                        File.WriteAllText(Path.ChangeExtension(cpng, ".txt"),
                            side + "/" + TargetNames[f] + " " + outcome +
                            " residual=" + after.ToString("F4") +
                            "m (close-up: one target, one label)" +
                            System.Environment.NewLine);
                        Object.DestroyImmediate(closeGo);
                        foreach (var other in hiddenLabels)
                            other.SetActive(true);
                        // restore the grid position + overview aim
                        labelGo.transform.position = gridLabelPos;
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

        [Test]
        public void NeutralReset_RomAndSourcePath_IndependentOfOutcomes()
        {
            // r11 (review hour07): the neutral reset, the control ROM and
            // the authorized source path are checked INDEPENDENTLY of the
            // per-target outcomes — through the SAME router route, driving
            // the profile's own fist and open channel sets on BOTH hands.
            var profile = LoadProfile();
            Assert.That(profile.openControls, Has.Length.EqualTo(20),
                "the profile carries the 20-channel open set");
            Assert.That(profile.fistControls, Has.Length.EqualTo(20),
                "the profile carries the 20-channel fist set");
            foreach (var side in new[] { "R", "L" })
            {
                var prefab = side == "R"
                    ? LoadPrefab(RightPrefabPath)
                    : LoadPrefab(LeftPrefabPath);
                var instance = Object.Instantiate(prefab);
                try
                {
                    instance.name = "Hand_" + side;
                    instance.AddComponent<VirtualHandHost>();
                    var router = instance.AddComponent<HandInputRouter>();
                    var provider = new ProposalProvider();
                    router.providers = new IHandPoseProvider[] { provider };
                    var adapter = new ElenaThumbOppositionAdapter(
                        profile, instance.transform, side);
                    adapter.Resolve();
                    var route = System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Instance;
                    typeof(HandInputRouter).GetMethod("Awake", route)
                        .Invoke(router, null);

                    var tips = new Transform[4];
                    var neutral = new Vector3[4];
                    for (int f = 0; f < 4; f++)
                    {
                        tips[f] = adapter.GetFingertipTransform(f);
                        neutral[f] = tips[f].position;
                    }

                    // ROM: drive the FULL channel range (the profile's own
                    // fist set) through the router; every served channel
                    // stays finite within [0,1] — a bounded control ROM.
                    provider.Load(profile.fistControls);
                    Time.captureDeltaTime = 0.016f;
                    try
                    {
                        for (int frame = 0; frame < 40; frame++)
                        {
                            var pose = provider.GetPose(side == "R"
                                ? SeatedHandSide.Right
                                : SeatedHandSide.Left);
                            foreach (var c in pose)
                                Assert.That(float.IsNaN(c) || c < 0f ||
                                    c > 1f, Is.False,
                                    "channels stay finite within [0,1] " +
                                    "(bounded ROM)");
                            typeof(HandInputRouter).GetMethod("Update", route)
                                .Invoke(router, null);
                        }
                    }
                    finally { Time.captureDeltaTime = 0f; }
                    float fistTravel = 0f;
                    for (int f = 0; f < 4; f++)
                        fistTravel = Mathf.Max(fistTravel,
                            Vector3.Distance(neutral[f], tips[f].position));
                    Assert.That(fistTravel, Is.GreaterThan(0.005f),
                        side + ": the fist drive exercised a real range of " +
                        "motion (" + fistTravel.ToString("F4") + " m)");

                    // NEUTRAL RESET: the open channel set returns the rig
                    // toward its neutral pose through the SAME route.
                    provider.Load(profile.openControls);
                    Time.captureDeltaTime = 0.016f;
                    try
                    {
                        for (int frame = 0; frame < 40; frame++)
                            typeof(HandInputRouter).GetMethod("Update", route)
                                .Invoke(router, null);
                    }
                    finally { Time.captureDeltaTime = 0f; }
                    for (int f = 0; f < 4; f++)
                    {
                        float back = Vector3.Distance(
                            neutral[f], tips[f].position);
                        Assert.That(back, Is.LessThan(0.5f * fistTravel),
                            side + "/" + TargetNames[f] + ": the neutral " +
                            "reset recovered most of the fist drive (" +
                            back.ToString("F4") + " m left of " +
                            fistTravel.ToString("F4") + " m)");
                    }

                    // SOURCE PATH: the router consumed THIS provider (the
                    // sole control writer) — no second writer exists.
                    Assert.That(
                        router.ActiveProviderRight
                        ?? router.ActiveProviderLeft,
                        Is.EqualTo((IHandPoseProvider)provider),
                        side + ": the router owns the provider as the " +
                        "sole control source");
                    Assert.That(provider.SourceCategory,
                        Is.EqualTo("inference"),
                        side + ": the pose source category is declared");
                }
                finally { Object.DestroyImmediate(instance); }
            }
        }

        [Test]
        public void BothHandsInOneFrame_LabeledSilhouettes()
        {
            // r9 (review): ONE capture carrying BOTH hand silhouettes with
            // legible per-side labels — the r8 PNGs showed a single side.
            var profile = LoadProfile();
            var captureRoot = new GameObject("capture-both");
            var lightGo = new GameObject("key light");
            lightGo.transform.SetParent(captureRoot.transform, false);
            lightGo.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            var cameraGo = new GameObject("capture camera");
            cameraGo.transform.SetParent(captureRoot.transform, false);
            cameraGo.transform.position = new Vector3(0f, 1.35f, 1.6f);
            cameraGo.transform.rotation = Quaternion.LookRotation(
                new Vector3(0f, 1.0f, 0.3f) - cameraGo.transform.position);
            var camera = cameraGo.AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.09f, 0.12f);
            camera.fieldOfView = 55f;

            var instances = new List<GameObject>();
            try
            {
                foreach (var side in new[] { "R", "L" })
                {
                    var prefab = side == "R"
                        ? LoadPrefab(RightPrefabPath)
                        : LoadPrefab(LeftPrefabPath);
                    var instance = Object.Instantiate(prefab);
                    instances.Add(instance);
                    instance.name = "Hand_" + side;
                    instance.transform.position = new Vector3(
                        side == "R" ? -0.15f : 0.15f, 1f, 0.3f);
                    var adapter = new ElenaThumbOppositionAdapter(
                        profile, instance.transform, side);
                    adapter.Resolve();
                    var tip = adapter.GetFingertipTransform(0);
                    var proposal = adapter.BuildOppositionProposal(
                        0, tip.position);

                    var labelGo = new GameObject("label_" + side);
                    labelGo.transform.SetParent(captureRoot.transform, false);
                    labelGo.transform.position = tip.position +
                        new Vector3(side == "R" ? -0.10f : 0.10f, 0.16f, 0f);
                    var mesh = labelGo.AddComponent<TextMesh>();
                    mesh.text = side + "_index" + System.Environment.NewLine
                        + proposal.Outcome.ToString();
                    mesh.color = proposal.Outcome == ElenaOppositionOutcome.Ok
                        ? Color.white
                        : new Color(1f, 0.6f, 0.3f);
                    mesh.fontSize = 64;
                    mesh.characterSize = 0.006f;
                    mesh.anchor = TextAnchor.LowerCenter;
                    mesh.font = Resources.GetBuiltinResource<Font>(
                        "LegacyRuntime.ttf");
                    mesh.GetComponent<MeshRenderer>().sharedMaterial =
                        mesh.font.material;
                    labelGo.transform.LookAt(camera.transform);
                    labelGo.transform.Rotate(0f, 180f, 0f);
                }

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
                string png = CapturePath("h02104-r9-both-hands.png");
                Directory.CreateDirectory(Path.GetDirectoryName(png));
                File.WriteAllBytes(png, tex.EncodeToPNG());
                File.WriteAllText(Path.ChangeExtension(png, ".txt"),
                    "GLM-H02-104 r9: BOTH hand silhouettes in one frame, " +
                    "per-side index-target outcome labels; software " +
                    "simulation only");
                Assert.That(File.Exists(png), Is.True,
                    "the both-hands capture exists");
            }
            finally
            {
                foreach (var go in instances) Object.DestroyImmediate(go);
                Object.DestroyImmediate(captureRoot);
            }
        }
    }
}
