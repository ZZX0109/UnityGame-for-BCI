#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class R24BareForearmScenePlayModeTests
    {
        private const float SeamToleranceM = 0.0005f;
        private const string CaptureDirectoryVariable = "NEURALIFE_R24_BARE_WRIST_EVIDENCE";

        [UnityTest]
        public IEnumerator BothSceneViewsShowJoinedWristsDuringBilateralFingerMotion()
        {
            EditorSceneManager.LoadSceneInPlayMode(CODEXH12005ScenePlayModeTests.ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 8; i++) yield return null;

            var lab = Object.FindObjectOfType<IntegratedDexterousInputLabDriver>();
            var contacts = Object.FindObjectOfType<HostContactBatchRouter>();
            var pair = Object.FindObjectOfType<ControllerHandPair>();
            Assert.That(lab.SoftwareReplayContactAuthorized, Is.True, lab.SoftwareReplayContactRefusal);
            Assert.That(pair.GetComponentsInChildren<Transform>(true).Any(
                node => node.name.EndsWith("Woven wrist cuff", StringComparison.Ordinal)), Is.False);

            var left = lab.softwarePoseSource.left;
            var right = lab.softwarePoseSource.right;
            var leftWrist = pair.leftWrist.transform;
            var rightWrist = pair.rightWrist.transform;
            var leftSampler = contacts.handSamplers.Single(s => s.hand == FingerContactHand.Left);
            var rightSampler = contacts.handSamplers.Single(s => s.hand == FingerContactHand.Right);
            const FingerContactFinger leftFinger = FingerContactFinger.Middle;
            const FingerContactFinger rightFinger = FingerContactFinger.Index;
            Assert.That(leftSampler.TryGetTipTransform(leftFinger, out Transform leftTip, out _), Is.True);
            Assert.That(rightSampler.TryGetTipTransform(rightFinger, out Transform rightTip, out _), Is.True);

            var scratch = new Mesh();
            try
            {
                var leftSeam = new Seam(pair, "L", leftSampler.skinRenderer, scratch);
                var rightSeam = new Seam(pair, "R", rightSampler.skinRenderer, scratch);
                Assert.That(leftSeam.Arm.sharedMaterial, Is.SameAs(rightSeam.Arm.sharedMaterial));

                var leftNeutral = left.wristLocalEuler;
                var rightNeutral = right.wristLocalEuler;
                float[] leftRestCurl = ReadCurl(left, leftFinger);
                float[] rightRestCurl = ReadCurl(right, rightFinger);

                foreach (bool firstPerson in new[] { true, false })
                {
                    lab.SetView(firstPerson);
                    Camera camera = firstPerson ? lab.firstPersonCamera : lab.externalCamera;
                    Assert.That(camera.isActiveAndEnabled, Is.True);
                    string view = firstPerson ? "first-person" : "third-person";

                    left.wristLocalEuler = leftNeutral;
                    right.wristLocalEuler = rightNeutral;
                    ApplyCurl(left, leftFinger, leftRestCurl, 0f);
                    ApplyCurl(right, rightFinger, rightRestCurl, 0f);
                    yield return new WaitForSeconds(.2f);
                    Vector3 leftRestTip = InWrist(leftWrist, leftTip);
                    Vector3 rightRestTip = InWrist(rightWrist, rightTip);
                    Quaternion leftRestRotation = leftWrist.rotation;
                    Quaternion rightRestRotation = rightWrist.rotation;

                    Capture(camera, view + "-rest");
                    float leftGap = leftSeam.CheckInView(camera);
                    float rightGap = rightSeam.CheckInView(camera);
                    for (int i = 1; i <= 5; i++)
                    {
                        float motion = i / 5f;
                        left.wristLocalEuler = leftNeutral + new Vector3(-12f, 0f, 0f) * motion;
                        right.wristLocalEuler = rightNeutral + new Vector3(12f, 0f, 0f) * motion;
                        ApplyCurl(left, leftFinger, leftRestCurl, motion);
                        ApplyCurl(right, rightFinger, rightRestCurl, motion);
                        for (int frame = 0; frame < 3; frame++)
                        {
                            yield return null;
                            leftGap = Mathf.Max(leftGap, leftSeam.CheckInView(camera));
                            rightGap = Mathf.Max(rightGap, rightSeam.CheckInView(camera));
                        }
                    }

                    float leftMotion = Vector3.Distance(leftRestTip, InWrist(leftWrist, leftTip));
                    float rightMotion = Vector3.Distance(rightRestTip, InWrist(rightWrist, rightTip));
                    float leftWristMotion = Quaternion.Angle(leftRestRotation, leftWrist.rotation);
                    float rightWristMotion = Quaternion.Angle(rightRestRotation, rightWrist.rotation);
                    Debug.Log(FormattableString.Invariant(
                        $"[R24 bare forearms] {view} gaps_m={leftGap:R}/{rightGap:R} tips_m={leftMotion:R}/{rightMotion:R} wrists_deg={leftWristMotion:R}/{rightWristMotion:R}"));
                    Assert.That(leftMotion, Is.GreaterThan(.01f), view + " left middle finger");
                    Assert.That(rightMotion, Is.GreaterThan(.01f), view + " right index finger");
                    Assert.That(leftWristMotion, Is.GreaterThan(5f), view + " left wrist");
                    Assert.That(rightWristMotion, Is.GreaterThan(5f), view + " right wrist");
                    Capture(camera, view + "-flexed");
                }
            }
            finally { Object.Destroy(scratch); }
        }

        private static Vector3 InWrist(Transform wrist, Transform tip) =>
            Quaternion.Inverse(wrist.rotation) * (tip.position - wrist.position);

        private static float[] ReadCurl(InteractiveHandPoseController.HandControls hand,
            FingerContactFinger finger) =>
            Enumerable.Range(0, 3).Select(joint => hand.JointCurl((int)finger, joint)).ToArray();

        private static void ApplyCurl(InteractiveHandPoseController.HandControls hand,
            FingerContactFinger finger, float[] rest, float motion)
        {
            for (int joint = 0; joint < rest.Length; joint++)
                hand.SetJointCurl((int)finger, joint, Mathf.Lerp(rest[joint], .45f, motion));
        }

        // UV3 marks the exact Elena boundary on the graft. Pair those points at rest,
        // then measure the same pairs on the skinned meshes throughout the motion.
        private sealed class Seam
        {
            public SkinnedMeshRenderer Arm { get; }
            private readonly SkinnedMeshRenderer palm;
            private readonly Mesh scratch;
            private readonly (int arm, int palm)[] pairs;

            public Seam(ControllerHandPair pair, string side, SkinnedMeshRenderer palm, Mesh scratch)
            {
                this.palm = palm;
                this.scratch = scratch;
                Arm = pair.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Single(renderer => renderer.name == "Bare forearm skin " + side);
                Assert.That(Arm.sharedMaterial, Is.SameAs(palm.sharedMaterial), Arm.name);
                Vector2[] markers = Arm.sharedMesh.uv3;
                Vector3[] armPoints = World(Arm);
                Vector3[] palmPoints = World(palm);
                int[] active = palm.sharedMesh.triangles.Distinct().ToArray();
                pairs = Enumerable.Range(0, markers.Length).Where(i => markers[i] == Vector2.up)
                    .Select(i => (i, NearestActiveVertex(armPoints[i], palmPoints, active))).ToArray();
                Assert.That(pairs.Length, Is.GreaterThan(24), Arm.name);
            }

            private static int NearestActiveVertex(Vector3 point, Vector3[] palmPoints, int[] active)
            {
                int nearest = active[0];
                float nearestDistance = float.PositiveInfinity;
                foreach (int vertex in active)
                {
                    float distance = (point - palmPoints[vertex]).sqrMagnitude;
                    if (distance >= nearestDistance) continue;
                    nearest = vertex;
                    nearestDistance = distance;
                }
                return nearest;
            }

            public float CheckInView(Camera camera)
            {
                Assert.That(Arm.enabled && Arm.gameObject.activeInHierarchy &&
                    palm.enabled && palm.gameObject.activeInHierarchy, Is.True, Arm.name);
                Assert.That(camera.cullingMask & (1 << Arm.gameObject.layer), Is.Not.Zero, Arm.name);
                Vector3[] armPoints = World(Arm);
                Vector3[] palmPoints = World(palm);
                Vector3 center = Vector3.zero;
                float gap = 0f;
                foreach (var pair in pairs)
                {
                    center += armPoints[pair.arm];
                    gap = Mathf.Max(gap, Vector3.Distance(armPoints[pair.arm], palmPoints[pair.palm]));
                }
                Assert.That(gap, Is.LessThan(SeamToleranceM), camera.name + " " + Arm.name);
                Vector3 uv = camera.WorldToViewportPoint(center / pairs.Length);
                Assert.That(uv.z > camera.nearClipPlane && uv.z < camera.farClipPlane &&
                    uv.x > 0f && uv.x < 1f && uv.y > 0f && uv.y < 1f, Is.True,
                    camera.name + " does not frame " + Arm.name);
                return gap;
            }

            private Vector3[] World(SkinnedMeshRenderer renderer)
            {
                // Use the same scale-aware bake as ElenaSkinContactSampler, including the mirrored hand.
                renderer.BakeMesh(scratch, true);
                return Array.ConvertAll(scratch.vertices, renderer.transform.localToWorldMatrix.MultiplyPoint3x4);
            }
        }

        private static void Capture(Camera camera, string name)
        {
            string directory = Environment.GetEnvironmentVariable(CaptureDirectoryVariable);
            if (string.IsNullOrEmpty(directory) ||
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            Directory.CreateDirectory(directory);

            const int width = 1280, height = 800;
            var target = RenderTexture.GetTemporary(width, height, 24);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            float oldAspect = camera.aspect;
            try
            {
                camera.targetTexture = target;
                camera.aspect = width / (float)height;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = oldTarget;
                camera.aspect = oldAspect;
                RenderTexture.active = oldActive;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
            }
        }
    }
}
#endif
