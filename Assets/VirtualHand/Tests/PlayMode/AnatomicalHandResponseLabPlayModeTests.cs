using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class AnatomicalHandResponseLabPlayModeTests
    {
        const string LabScene = "Assets/VirtualHand/Experiments/AnatomicalHandControl/AnatomicalHandLab.unity";

        [UnityTest]
        public IEnumerator LabCapturesRoutedElenaResponseWithoutAddingAWriter()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                LabScene, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;

            var lab = UnityEngine.Object.FindObjectOfType<AnatomicalHandResponseLab>(true);
            float readyDeadline = Time.realtimeSinceStartup + 20f;
            while ((lab == null || !lab.IsReady) && Time.realtimeSinceStartup < readyDeadline)
                yield return null;

            Assert.That(lab, Is.Not.Null, "the independent lab scene contains the readback panel");
            Assert.That(lab.IsReady, Is.True, lab.Status);
            Assert.That(UnityEngine.Object.FindObjectOfType<Neuralife.VirtualHand.Experiments.PhysicalGrasp.NeuralifeDemoController>(true), Is.Null,
                "the independent scene must not enter through the DemoController mode-switch path");
            Assert.That(UnityEngine.Object.FindObjectsByType<VirtualHandHost>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandInputRouter>(FindObjectsSortMode.None).Length, Is.EqualTo(1));
            Assert.That(UnityEngine.Object.FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None).Length, Is.EqualTo(2));

            var host = UnityEngine.Object.FindObjectOfType<VirtualHandHost>(true);
            yield return WaitUntil(() => HasRoutedManual(host, SeatedHandSide.Left) &&
                                         HasRoutedManual(host, SeatedHandSide.Right), 5f);
            Assert.That(HasRoutedManual(host, SeatedHandSide.Left), Is.True,
                lab.Status + " | " + DescribeRoute(host, SeatedHandSide.Left));
            Assert.That(HasRoutedManual(host, SeatedHandSide.Right), Is.True,
                lab.Status + " | " + DescribeRoute(host, SeatedHandSide.Right));

            Assert.That(lab.TryCaptureBaseline(out string baselinePath), Is.True, lab.Status);
            Assert.That(File.Exists(baselinePath), Is.True);
            var baseline = JsonUtility.FromJson<AnatomicalHandResponseLab.CaptureBundle>(
                File.ReadAllText(baselinePath));
            TestContext.WriteLine("BASELINE_JSON=" + baselinePath);
            Assert.That(baseline.role, Is.EqualTo("baseline"));
            Assert.That(baseline.sides.Length, Is.EqualTo(2));
            Assert.That(baseline.sides.All(side => side.mesh.metricsValid), Is.True);

            HandRigDriver leftDriver = host.GetHand(SeatedHandSide.Left);
            HandRigDriver rightDriver = host.GetHand(SeatedHandSide.Right);
            float originalLeft = leftDriver.nativeProfile.openControls[0];
            float targetLeft = originalLeft < 0.5f ? 1f : 0f;
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, float.NaN), Is.False,
                "non-finite joint values must be rejected");
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, 1.1f), Is.False,
                "out-of-range normalized joint values must be rejected");
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, targetLeft), Is.True, lab.Status);
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, targetLeft) &&
                                         HasRoutedManual(host, SeatedHandSide.Left), 6f);
            Assert.That(HasAcceptedControl(lab, SeatedHandSide.Left, 0, targetLeft), Is.True,
                "the Host-accepted cache must advance when the Host admits the draft");
            Assert.That(lab.SaveCurrentPose(SeatedHandSide.Left), Is.True, lab.Status);
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, originalLeft), Is.True, lab.Status);
            Assert.That(lab.RestoreSavedPose(SeatedHandSide.Left), Is.True, lab.Status);
            Assert.That(lab.TryGetControl(SeatedHandSide.Left, 0, out float restoredDraft), Is.True);
            Assert.That(restoredDraft, Is.EqualTo(targetLeft).Within(0.001f));

            yield return WaitUntil(() => Mathf.Abs(leftDriver.LastControls[0] - targetLeft) < 0.03f, 6f);
            Assert.That(Mathf.Abs(leftDriver.LastControls[0] - targetLeft), Is.LessThan(0.03f));

            Assert.That(lab.TryCapturePose(out string posePath), Is.True, lab.Status);
            Assert.That(File.Exists(posePath), Is.True);
            var pose = JsonUtility.FromJson<AnatomicalHandResponseLab.CaptureBundle>(File.ReadAllText(posePath));
            Assert.That(pose.role, Is.EqualTo("pose"));
            Assert.That(pose.evidenceGrade, Is.EqualTo("SOFTWARE_REAL_ELENA_SCENE"));
            Assert.That(pose.sides.Length, Is.EqualTo(2));

            var left = pose.sides.Single(side => side.side == "Left");
            var right = pose.sides.Single(side => side.side == "Right");
            Assert.That(left.input.selectedSource, Is.EqualTo(AuthorizedHandInputSource.Manual.ToString()));
            Assert.That(left.input.selectedSourceId, Is.EqualTo("anatomical-hand-lab.manual"));
            Assert.That(left.appliedControls20[0], Is.EqualTo(targetLeft).Within(0.03f));
            Assert.That(left.bones.Any(bone => bone.angleFromBaselineDeg > 0.1f), Is.True,
                "a real Elena profile bone should report an angular response to channel 0");
            Assert.That(left.mesh.vertexCount, Is.GreaterThan(10000));
            var leftRenderer = leftDriver.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(renderer => renderer && renderer.sharedMesh != null)
                .OrderByDescending(renderer => renderer.sharedMesh.vertexCount)
                .First();
            Assert.That(left.mesh.triangleCount,
                Is.EqualTo(leftRenderer.sharedMesh.triangles.Length / 3),
                "the capture topology must match the actual Elena SkinnedMeshRenderer");
            Assert.That(left.mesh.triangleCount, Is.GreaterThan(25000));
            Assert.That(left.mesh.displacementRmsM, Is.GreaterThan(1e-6f),
                "a routed thumb control should deform the actual Elena skinned mesh");
            Assert.That(left.rawMeshSha256, Has.Length.EqualTo(64));
            Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(posePath), left.rawMeshFile)), Is.True);
            Assert.That(right.appliedControls20[0], Is.EqualTo(baseline.sides.Single(side => side.side == "Right").appliedControls20[0]).Within(0.001f),
                "left-only manual input must leave the right hand's applied channel unchanged");
            Assert.That(Mathf.Abs(rightDriver.LastControls[0] - originalLeft), Is.LessThan(0.03f),
                "left-only MANUAL control must leave right applied control unchanged");
            Assert.That(right.bones.Max(bone => bone.angleFromBaselineDeg), Is.LessThan(0.2f),
                "left-only input must not rotate the right profile bones");
            Assert.That(left.mesh.metricsValid, Is.True);
            Assert.That(right.mesh.metricsValid, Is.True);
            Assert.That(right.mesh.displacementRmsM, Is.LessThan(1e-6f),
                "left-only control must leave the right actual mesh at baseline");
            Assert.That(left.mesh.geometrySha256, Has.Length.EqualTo(64));
            TestContext.WriteLine("POSE_JSON=" + posePath);
            TestContext.WriteLine("LEFT_RAW_MESH=" + left.rawMeshFile + " SHA256=" + left.rawMeshSha256 +
                                  " vertices=" + left.mesh.vertexCount + " triangles=" + left.mesh.triangleCount +
                                  " displacementRmsM=" + left.mesh.displacementRmsM +
                                  " edgeStrainP95=" + left.mesh.edgeStrainAbsP95);
            TestContext.WriteLine("RIGHT_RAW_MESH=" + right.rawMeshFile + " SHA256=" + right.rawMeshSha256 +
                                  " vertices=" + right.mesh.vertexCount + " triangles=" + right.mesh.triangleCount +
                                  " displacementRmsM=" + right.mesh.displacementRmsM);

            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long acceptedRevision), Is.True);
            float refusedDraft = 0.37f;
            host.inputRouter.enabled = false;
            Assert.That(lab.TrySetControl(SeatedHandSide.Left, 0, refusedDraft), Is.True, lab.Status);
            Assert.That(lab.TryGetAcceptedControl(SeatedHandSide.Left, 0, out float acceptedBeforeRefusal), Is.True);
            Assert.That(acceptedBeforeRefusal, Is.EqualTo(targetLeft).Within(0.001f),
                "editing a draft must not pre-write the Host-accepted cache");
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionBeforeRefusal), Is.True);
            Assert.That(revisionBeforeRefusal, Is.EqualTo(acceptedRevision));
            Assert.That(lab.TryGetAppliedControl(SeatedHandSide.Left, 0, out float appliedBeforeRefusal), Is.True);
            Assert.That(appliedBeforeRefusal, Is.EqualTo(targetLeft).Within(0.03f),
                "editing an unaccepted draft must not pre-write applied rig state");
            yield return WaitUntil(() => lab.Status.Contains("HostDisabled"), 4f);
            Assert.That(lab.Status.Contains("HostDisabled"), Is.True, lab.Status);
            Assert.That(lab.TryGetAcceptedControl(SeatedHandSide.Left, 0, out float acceptedAfterRefusal), Is.True);
            Assert.That(acceptedAfterRefusal, Is.EqualTo(targetLeft).Within(0.001f),
                "a refused frame must leave the accepted cache unchanged");
            Assert.That(lab.TryGetAcceptedRevision(SeatedHandSide.Left, out long revisionAfterRefusal), Is.True);
            Assert.That(revisionAfterRefusal, Is.EqualTo(acceptedRevision),
                "a refused frame must not advance the accepted revision");

            host.inputRouter.enabled = true;
            yield return WaitUntil(() => HasAcceptedControl(lab, SeatedHandSide.Left, 0, refusedDraft) &&
                                         HasRoutedManual(host, SeatedHandSide.Left), 10f);
            Assert.That(HasAcceptedControl(lab, SeatedHandSide.Left, 0, refusedDraft), Is.True,
                "the retained draft must be admitted after the router recovers");
            yield return WaitUntil(() => Mathf.Abs(leftDriver.LastControls[0] - refusedDraft) < 0.03f, 6f);
            Assert.That(Mathf.Abs(leftDriver.LastControls[0] - refusedDraft), Is.LessThan(0.03f));

            yield return null;
        }

        static bool HasAcceptedControl(AnatomicalHandResponseLab lab, SeatedHandSide side,
                                       int controlIndex, float expected)
        {
            return lab != null && lab.TryGetAcceptedControl(side, controlIndex, out float value) &&
                   Mathf.Abs(value - expected) < 0.001f;
        }

        static bool HasRoutedManual(VirtualHandHost host, SeatedHandSide side)
        {
            return host != null && host.TryGetAuthorizedInputSnapshot(side, out var snapshot) &&
                   snapshot.Active && snapshot.Source == AuthorizedHandInputSource.Manual &&
                   snapshot.Epoch == snapshot.RoutedEpoch && snapshot.Revision == snapshot.RoutedRevision;
        }

        static string DescribeRoute(VirtualHandHost host, SeatedHandSide side)
        {
            if (host == null || !host.TryGetAuthorizedInputSnapshot(side, out var snapshot))
                return side + " snapshot unavailable";
            string[] lanes = (snapshot.Lanes ?? Array.Empty<AuthorizedHandInputLaneSnapshot>())
                .Select(lane => lane.Source + ":active=" + lane.Active + ":epoch=" + lane.Epoch +
                                ":revision=" + lane.Revision + ":routed=" +
                                lane.RoutedEpoch + "/" + lane.RoutedRevision +
                                ":accepted=" + lane.AcceptedFrames + ":rejected=" + lane.RejectedFrames)
                .ToArray();
            return side + " active=" + snapshot.Active + " source=" + snapshot.Source +
                   " sourceId=" + snapshot.SourceId + " epoch=" + snapshot.Epoch +
                   " revision=" + snapshot.Revision + " routed=" + snapshot.RoutedEpoch +
                   "/" + snapshot.RoutedRevision + " refusal=" + snapshot.LastRefusal +
                   " lanes=[" + string.Join("; ", lanes) + "]";
        }

        static IEnumerator WaitUntil(Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                yield return null;
        }
    }
}
