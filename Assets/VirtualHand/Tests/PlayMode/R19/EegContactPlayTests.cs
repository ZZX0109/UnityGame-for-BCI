#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests.R19
{
    public sealed class EegContactPlayTests
    {
        const string Scene = "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        const SeatedHandSide Right = SeatedHandSide.Right;
        const string Close = "{\"schema\":\"eeg-hand/1\",\"source\":\"prediction\",\"dataset\":\"Fixture\"," +
            "\"subject\":\"S02\",\"session\":\"ME\",\"run\":9,\"trial_id\":\"009-001\",\"seq\":1," +
            "\"time_s\":0.10,\"duration_s\":2.0,\"side\":\"R\",\"mode\":\"class\",\"action\":\"CLOSE\",\"score\":0.3}";

        [UnityTest]
        public IEnumerator RightCloseRetainsSkinLimitsWithoutClaimingTheYellowSphere()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(Scene, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.That(lab.StartManualMode(), Is.True);
            yield return new WaitForSeconds(1.1f);
            Assert.That(lab.ManualContactReady, Is.True);
            var arms = lab.ManualArms;
            var host = lab.contactDriver.ActiveGraspHost;
            var hand = host.GetHand(Right);
            var sampler = hand.GetComponent<ElenaSkinContactSampler>();
            var ball = UnityEngine.Object.FindObjectsOfType<GraspGeometryTarget>().Single(t => t.objectId == 405);
            var playback = lab.GetComponent<EegHandPlayback>();
            playback.enabled = true;
            string path = Path.Combine(Application.temporaryCachePath, "eeg-contact-" + Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                File.WriteAllText(path, Close);
                Assert.That(lab.TrySetManualGripPose(Right, ball.objectId, null), Is.True);
                yield return new WaitForSeconds(0.5f);
                var open = (float[])hand.LastControls.Clone();
                Assert.That(sampler.TryReadBakedSkin(out var vertices, out _), Is.True);
                var openSkin = vertices.ToArray();

                Assert.That(playback.LoadFile(path), Is.True, playback.Status);
                Assert.That(playback.Play(), Is.True, playback.Status);
                yield return new WaitForSeconds(0.85f);
                Assert.That(playback.HasControl, Is.True, playback.Status);
                var free = (float[])hand.LastControls.Clone();
                Assert.That(MaxDifference(open, free), Is.GreaterThan(0.15f), "Free hand must visibly close.");
                Assert.That(sampler.TryReadBakedSkin(out vertices, out _), Is.True);
                var closedSkin = vertices.ToArray();
                playback.StopPlayback();
                EegPlaybackTests.CopyTrace(playback, "contact-free");
                yield return new WaitForSeconds(0.5f);
                Assert.That(MaxDifference(open, hand.LastControls), Is.LessThan(0.02f), "Restore manual open pose.");

                // Arrange an unheld dynamic prop on the tabletop before playback.
                // This isolates finger contact from the arm's IK reachability.
                Vector3 offset = FindApproach(ball, openSkin, closedSkin);
                var body = ball.GetComponent<Rigidbody>();
                body.position -= offset;
                body.WakeUp();
                yield return new WaitForSeconds(0.5f);
                var start = ball.transform.position;
                Assert.That(sampler.MeasurePropClearance(new[] { ball }, Matrix4x4.identity), Is.Positive);
                Assert.That(host.TryGetGraspOwner(ball.objectId, out _), Is.False);
                var wrist = arms.bodyController.rightWrist;
                var before = wrist.position;
                var left = (float[])host.GetHand(SeatedHandSide.Left).LastControls.Clone();
                Assert.That(playback.LoadFile(path), Is.True, playback.Status);
                Assert.That(playback.Play(), Is.True, playback.Status);
                yield return new WaitForSeconds(0.85f);
                Assert.That(playback.HasControl, Is.True, playback.Status);
                var requested = Enumerable.Range(0, 20).Select(i => arms.GetHandControlValue(Right, i)).ToArray();
                float gap = sampler.MeasurePropClearance(new[] { ball }, Matrix4x4.identity);
                float error = MaxDifference(requested, hand.LastControls);
                Debug.Log($"EEG T07 offset={offset:F4} clearanceM={gap:F6} maxError={error:F4} trace={playback.LogDirectory}");
                Assert.That(MaxDifference(requested, PoseLibrary.FistPose(hand)), Is.LessThan(0.0001f));
                Assert.That(gap, Is.InRange(-0.0006f, 0.0012f), "Baked right skin must stop at the sphere.");
                Assert.That(error, Is.GreaterThan(0.02f), "The requested fist would enter the sphere.");
                Assert.That(MaxDifference(free, hand.LastControls), Is.GreaterThan(0.02f));
                Assert.That(MaxDifference(left, host.GetHand(SeatedHandSide.Left).LastControls), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(wrist.position, before), Is.LessThan(0.001f));
                Assert.That(Vector3.Distance(ball.transform.position, start), Is.LessThan(0.001f));
                Assert.That(host.TryGetGraspOwner(ball.objectId, out _), Is.False);
                Assert.That(lab.executor.ActiveBindingCount, Is.Zero);
                Assert.That(lab.TryGetManualGraspFeedback(ball.objectId, out var feedback), Is.True);
                Assert.That(feedback.State, Is.EqualTo(ManualGraspState.Unheld));
                playback.StopPlayback();
                EegPlaybackTests.CopyTrace(playback, "contact-blocked");
            }
            finally
            {
                if (playback) playback.StopPlayback();
                File.Delete(path);
            }
        }

        static float MaxDifference(float[] a, float[] b) =>
            a.Zip(b, (x, y) => Mathf.Abs(x - y)).Max();

        // Find the shortest forward reach with 5 mm of room for the open
        // hand and at least 5 mm of predicted overlap for the free fist.
        static Vector3 FindApproach(GraspGeometryTarget ball, Vector3[] open, Vector3[] closed)
        {
            var best = Vector3.zero;
            float bestLength = float.PositiveInfinity;
            for (int right = -100; right <= 80; right++)
            {
                var offset = new Vector3(right, 0, 0f) * 0.002f;
                var center = ball.transform.position - offset;
                float reach = FirstForwardHit(closed, center, ball.sphereRadiusM - 0.005f);
                if (reach <= 0f || reach > 0.25f ||
                    reach >= FirstForwardHit(open, center, ball.sphereRadiusM + 0.005f)) continue;
                offset.z = reach;
                if (offset.sqrMagnitude >= bestLength) continue;
                best = offset;
                bestLength = offset.sqrMagnitude;
            }
            Assert.That(best.z, Is.Positive, "No unobstructed manual approach for this hand and sphere.");
            return best;
        }

        static float FirstForwardHit(IReadOnlyList<Vector3> skin, Vector3 center, float radius)
        {
            float first = float.PositiveInfinity;
            for (int i = 0; i < skin.Count; i++)
            {
                Vector3 d = center - skin[i];
                float zSquared = radius * radius - d.x * d.x - d.y * d.y;
                if (zSquared < 0f) continue;
                float halfChord = Mathf.Sqrt(zSquared);
                if (d.z + halfChord >= 0f) first = Mathf.Min(first, d.z - halfChord);
            }
            return first;
        }
    }
}
#endif
