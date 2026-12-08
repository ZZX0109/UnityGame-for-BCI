using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class BareForearmSkinPlayModeTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
        const string PairPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        const string EvidenceVariable = "NEURALIFE_BARE_WRIST_EVIDENCE";
        const float MaxSeamM = .0005f;
        static readonly SeatedHandSide Left = SeatedHandSide.Left;
        static readonly SeatedHandSide Right = SeatedHandSide.Right;

        [Serializable]
        sealed class Receipt
        {
            public string provenance = "SIMULATED";
            public string unit = "m";
            public int measuredFrames;
            public float standaloneLeftPalmMaxM, standaloneRightPalmMaxM;
            public float maxLeftPalmM, maxRightPalmM, maxLeftForearmM, maxRightForearmM;
            public float leftIndexMotionM, rightIndexMotionM, maximumInactiveWristDriftM;
            public float maximumScaleDrift;
            public List<string> reached = new List<string>();
        }

        [UnityTest]
        public IEnumerator SavedSkinStaysJoinedDuringAuthorizedBilateralMotion()
        {
            var receipt = new Receipt();
            string evidence = Environment.GetEnvironmentVariable(EvidenceVariable);
            bool capture = !string.IsNullOrEmpty(evidence) && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            if (capture) Directory.CreateDirectory(evidence);
            CheckPair(receipt);
            yield return EditorSceneManager.LoadSceneInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            var motion = Object.FindObjectOfType<BilateralUpperLimbController>();
            Assert.That(motion, Is.Not.Null);
            float deadline = Time.realtimeSinceStartup + 12f;
            while (!motion.IsReady && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(motion.IsReady, Is.True);
            Assert.That(Object.FindObjectsOfType<HandInputRouter>().Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<VirtualHandHost>().Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<HandRigDriver>().Length, Is.EqualTo(2));
            Assert.That(Object.FindObjectsOfType<FullBodyPoseController>().Length, Is.EqualTo(1));

            var body = motion.bodyController;
            NoCuffs(body.gameObject);
            Assert.That(body.transform.Find("BodyRoot/Visuals/Torso garment").GetComponent<SkinnedMeshRenderer>().enabled);
            Assert.That(body.GetComponentsInChildren<SkinnedMeshRenderer>()
                .Any(r => r.enabled && r.sharedMesh.name == "Human.cortu_cargo_pants"), Is.True);
            var donor = body.transform.Find("BodyRoot/Visuals/Body").GetComponent<SkinnedMeshRenderer>();
            var leftWrist = body.leftWrist;
            var rightWrist = body.rightWrist;
            var camera = Object.FindObjectOfType<UpperLimbLabCamera>();
            using (var leftSkin = new SkinReadback(Forearm(body.transform, true), Palm(leftWrist), donor))
            using (var rightSkin = new SkinReadback(Forearm(body.transform, false), Palm(rightWrist), donor))
            {
                Assert.That(leftSkin.Arm.sharedMaterial, Is.SameAs(rightSkin.Arm.sharedMaterial));
                Assert.That(Palm(leftWrist).sharedMaterial, Is.SameAs(leftSkin.Arm.sharedMaterial));
                Assert.That(Palm(rightWrist).sharedMaterial, Is.SameAs(rightSkin.Arm.sharedMaterial));
                Assert.That(leftSkin.Arm.bones[0], Is.SameAs(body.leftElbow));
                Assert.That(rightSkin.Arm.bones[0], Is.SameAs(body.rightElbow));
                Assert.That(leftSkin.Arm.bones.Skip(1).All(b => b.IsChildOf(leftWrist)), Is.True);
                Assert.That(rightSkin.Arm.bones.Skip(1).All(b => b.IsChildOf(rightWrist)), Is.True);
                Vector3 leftScale = leftWrist.lossyScale, rightScale = rightWrist.lossyScale;

                var neutral = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = 47f, shoulderAbductionDeg = 12f, elbowFlexionDeg = 72f
                };
                foreach (string stage in new[] { "neutral", "flexion", "extension", "deviation-in",
                                                 "deviation-out", "pronation", "supination", "mirrored", "fingers" })
                {
                    var lt = neutral;
                    var rt = neutral;
                    switch (stage)
                    {
                        case "flexion": lt.wristFlexionDeg = 40f; break;
                        case "extension": lt.wristFlexionDeg = -38f; break;
                        case "deviation-in": rt.wristDeviationDeg = 17f; break;
                        case "deviation-out": rt.wristDeviationDeg = -17f; break;
                        case "pronation": lt.forearmPronationDeg = rt.forearmPronationDeg = 55f; break;
                        case "supination": lt.forearmPronationDeg = rt.forearmPronationDeg = -55f; break;
                        case "mirrored":
                            lt.wristFlexionDeg = -24f;
                            lt.wristDeviationDeg = 16f;
                            rt.wristFlexionDeg = 25f;
                            rt.wristDeviationDeg = -16f;
                            break;
                        case "fingers":
                            lt.wristFlexionDeg = 25f; lt.forearmPronationDeg = -25f;
                            rt.wristFlexionDeg = -22f; rt.forearmPronationDeg = 25f;
                            break;
                    }
                    Transform leftIndex = Fingertip(leftWrist), rightIndex = Fingertip(rightWrist);
                    Vector3 leftIndexBefore = leftWrist.InverseTransformPoint(leftIndex.position) * leftWrist.lossyScale.x;
                    Vector3 rightIndexBefore = rightWrist.InverseTransformPoint(rightIndex.position) * rightWrist.lossyScale.x;

                    bool leftOnly = stage == "flexion" || stage == "extension";
                    bool rightOnly = stage == "deviation-out";
                    Transform idle = leftOnly ? rightWrist : rightOnly ? leftWrist : null;
                    Vector3 idlePosition = idle ? idle.position : Vector3.zero;
                    bool admitted = leftOnly ? motion.TrySetJointAngles(Left,lt,out _,out _) :
                        rightOnly ? motion.TrySetJointAngles(Right,rt,out _,out _) :
                        motion.TrySetBilateralJointAngles(lt,rt,out _,out _);
                    Assert.That(admitted, Is.True, stage);
                    if (stage == "fingers")
                    {
                        var flex = new float[20];
                        // Index proximal, intermediate and distal flexion in the existing 20-channel layout.
                        flex[5] = .8f; flex[6] = .75f; flex[7] = .65f;
                        Assert.That(motion.TrySetHandControls(Left,flex), Is.True);
                        Assert.That(motion.TrySetHandControls(Right,flex), Is.True);
                    }

                    deadline = Time.realtimeSinceStartup + 8f;
                    float nextCapture = 0;
                    bool settled = false;
                    while (Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                        leftSkin.Measure(out float leftPalm, out float leftForearm);
                        rightSkin.Measure(out float rightPalm, out float rightForearm);
                        receipt.maxLeftPalmM = Mathf.Max(leftPalm, receipt.maxLeftPalmM);
                        receipt.maxRightPalmM = Mathf.Max(rightPalm, receipt.maxRightPalmM);
                        receipt.maxLeftForearmM = Mathf.Max(leftForearm, receipt.maxLeftForearmM);
                        receipt.maxRightForearmM = Mathf.Max(rightForearm, receipt.maxRightForearmM);
                        receipt.maximumScaleDrift = Mathf.Max(receipt.maximumScaleDrift,
                            Vector3.Distance(leftWrist.lossyScale,leftScale)/leftScale.magnitude,
                            Vector3.Distance(rightWrist.lossyScale,rightScale)/rightScale.magnitude);
                        if (idle) receipt.maximumInactiveWristDriftM = Mathf.Max(receipt.maximumInactiveWristDriftM,
                            Vector3.Distance(idlePosition,idle.position));
                        receipt.measuredFrames++;
                        if (capture && stage != "neutral" && Time.realtimeSinceStartup > nextCapture)
                        {
                            nextCapture = Time.realtimeSinceStartup + .10f;
                            Closeup(camera.controlledCamera,leftWrist,body.leftElbow,true,false,
                                Path.Combine(evidence,"motion-" + receipt.measuredFrames.ToString("D05") + ".png"), 720, 480);
                        }

                        settled = motion.LeftCurrent.ApproximatelyEquals(lt,.08f) &&
                            motion.RightCurrent.ApproximatelyEquals(rt,.08f);
                        if (settled) break;
                    }
                    Assert.That(settled, Is.True, $"{stage}: left={motion.LeftCurrent.wristFlexionDeg:F1} flex, " +
                        $"{motion.LeftCurrent.forearmPronationDeg:F1} roll; right={motion.RightCurrent.wristDeviationDeg:F1} devi.");
                    Assert.That(motion.LeftHandInputAccepted && motion.RightHandInputAccepted, Is.True, stage);
                    receipt.reached.Add(stage);
                    if (stage == "fingers")
                    {
                        receipt.leftIndexMotionM = Vector3.Distance(leftIndexBefore,
                            leftWrist.InverseTransformPoint(leftIndex.position) * leftWrist.lossyScale.x);
                        receipt.rightIndexMotionM = Vector3.Distance(rightIndexBefore,
                            rightWrist.InverseTransformPoint(rightIndex.position) * rightWrist.lossyScale.x);
                    }
                    if (capture)
                    {
                        Closeup(camera.controlledCamera,leftWrist,body.leftElbow,true,false,
                            Path.Combine(evidence,stage + "-left-a.png"));
                        Closeup(camera.controlledCamera,rightWrist,body.rightElbow,false,false,
                            Path.Combine(evidence,stage + "-right-a.png"));
                        if (stage == "neutral" || stage == "fingers")
                        {
                            Closeup(camera.controlledCamera,leftWrist,body.leftElbow,true,true,
                                Path.Combine(evidence,stage + "-left-b.png"));
                            Closeup(camera.controlledCamera,rightWrist,body.rightElbow,false,true,
                                Path.Combine(evidence,stage + "-right-b.png"));
                        }
                        if (stage == "neutral")
                        {
                            camera.SetView(false);
                            Capture(camera.controlledCamera,Path.Combine(evidence,"third-person.png"),1280,800);
                            camera.SetView(true);
                            Assert.That(body.GetComponent<FirstPersonVisibility>().FirstPersonActive);
                            foreach (Transform wrist in new[] { leftWrist,rightWrist })
                            {
                                Vector3 uv = camera.controlledCamera.WorldToViewportPoint(wrist.position);
                                Assert.That(uv.x, Is.InRange(.03f,.97f));
                                Assert.That(uv.y, Is.InRange(.03f,.97f));
                                Assert.That(uv.z, Is.GreaterThan(.03f));
                            }
                            Capture(camera.controlledCamera,Path.Combine(evidence,"first-person.png"),1280,800);
                            camera.SetView(false);
                        }
                    }
                }
            }
            if (!string.IsNullOrEmpty(evidence))
            {
                Directory.CreateDirectory(evidence);
                File.WriteAllText(Path.Combine(evidence,"motion.json"),JsonUtility.ToJson(receipt,true));
            }
            Assert.That(receipt.maxLeftPalmM, Is.LessThan(MaxSeamM));
            Assert.That(receipt.maxRightPalmM, Is.LessThan(MaxSeamM));
            Assert.That(receipt.maxLeftForearmM, Is.LessThan(MaxSeamM));
            Assert.That(receipt.maxRightForearmM, Is.LessThan(MaxSeamM));
            Assert.That(receipt.leftIndexMotionM, Is.GreaterThan(.006f));
            Assert.That(receipt.rightIndexMotionM, Is.GreaterThan(.006f));
            Assert.That(receipt.maximumInactiveWristDriftM, Is.LessThan(.002f));
            Assert.That(receipt.maximumScaleDrift, Is.LessThan(.0001f));
        }

        static void CheckPair(Receipt receipt)
        {
            var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PairPath));
            try
            {
                NoCuffs(root);
                var pair = root.GetComponent<ControllerHandPair>();
                Assert.That(root.GetComponent<HandInputRouter>(), Is.SameAs(pair.inputRouter));
                Assert.That(root.GetComponent<VirtualHandHost>().inputRouter, Is.SameAs(pair.inputRouter));
                using (var left = new SkinReadback(Forearm(root.transform,true),Palm(pair.leftWrist.transform),null))
                using (var right = new SkinReadback(Forearm(root.transform,false),Palm(pair.rightWrist.transform),null))
                {
                    Assert.That(left.Arm.sharedMaterial, Is.SameAs(right.Arm.sharedMaterial));
                    left.Measure(out receipt.standaloneLeftPalmMaxM,out _);
                    right.Measure(out receipt.standaloneRightPalmMaxM,out _);
                    Assert.That(receipt.standaloneLeftPalmMaxM, Is.LessThan(MaxSeamM));
                    Assert.That(receipt.standaloneRightPalmMaxM, Is.LessThan(MaxSeamM));
                }
            }
            finally { Object.DestroyImmediate(root); }
        }

        static void NoCuffs(GameObject root)
        {
            Assert.That(root.GetComponentsInChildren<Transform>(true)
                .Any(t => t.name == "Woven wrist cuff"), Is.False);
            Assert.That(root.GetComponentsInChildren<Renderer>(true)
                .SelectMany(r => r.sharedMaterials).Any(m => m && m.name == "First Person Woven Cuff"), Is.False);
        }

        static SkinnedMeshRenderer Forearm(Transform root,bool left) =>
            root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(r => r.name == (left ? "Bare forearm skin L" : "Bare forearm skin R"));

        static SkinnedMeshRenderer Palm(Transform wrist) =>
            wrist.GetComponentInChildren<HandRigDriver>(true).GetComponentInChildren<SkinnedMeshRenderer>(true);

        static Transform Fingertip(Transform wrist) => wrist.GetComponentsInChildren<Transform>(true)
            .Single(t => ElenaNativeRigProfile.MatchesBone(t.name,"index_03.R_end"));

        sealed class SkinReadback : IDisposable
        {
            public SkinnedMeshRenderer Arm { get; }
            readonly SkinnedMeshRenderer palm, donor;
            readonly Mesh scratch = new Mesh();
            readonly List<Vector3> vertices = new List<Vector3>();
            readonly (int arm,int neighbor)[] palmJoin, donorJoin;

            public SkinReadback(SkinnedMeshRenderer arm, SkinnedMeshRenderer palm, SkinnedMeshRenderer donor)
            {
                Arm = arm;
                this.palm = palm;
                this.donor = donor;
                var markers = arm.sharedMesh.uv3;
                var points = World(arm);
                palmJoin = Match(points,markers,Vector2.up,palm);
                donorJoin = donor ? Match(points,markers,Vector2.right,donor) : Array.Empty<(int,int)>();
            }

            (int,int)[] Match(Vector3[] arm, Vector2[] markers,Vector2 role,SkinnedMeshRenderer neighbor)
            {
                int[] activeVertices = neighbor.sharedMesh.triangles.Distinct().ToArray();
                var adjacent = World(neighbor);
                var matched = new List<(int,int)>();
                for (int i = 0; i < markers.Length; i++)
                {
                    if (markers[i] != role) continue;
                    float best = float.PositiveInfinity;
                    int bestIndex = -1;
                    foreach (int v in activeVertices)
                    {
                        float d = (arm[i] - adjacent[v]).sqrMagnitude;
                        if (d >= best) continue;
                        best = d;
                        bestIndex = v;
                    }
                    matched.Add((i,bestIndex));
                    Assert.That(Mathf.Sqrt(best), Is.LessThan(MaxSeamM), Arm.name + " " + role + " " + i);
                }
                Assert.That(matched.Count, Is.GreaterThan(24));
                return matched.ToArray();
            }

            Vector3[] World(SkinnedMeshRenderer renderer)
            {
                renderer.BakeMesh(scratch,true);
                scratch.GetVertices(vertices);
                var matrix = renderer.transform.localToWorldMatrix;
                return vertices.Select(matrix.MultiplyPoint3x4).ToArray();
            }

            public void Measure(out float palmGap,out float forearmGap)
            {
                Assert.That(Arm.enabled && Arm.gameObject.activeInHierarchy, Is.True);
                Vector3[] skin = World(Arm);
                palmGap = Gap(skin,World(palm),palmJoin);
                forearmGap = donor ? Gap(skin,World(donor),donorJoin) : 0;
            }

            static float Gap(Vector3[] skin,Vector3[] neighbor,(int arm,int neighbor)[] map)
            {
                float gap = 0;
                foreach (var index in map)
                    gap = Mathf.Max(gap,(skin[index.arm] - neighbor[index.neighbor]).sqrMagnitude);
                return Mathf.Sqrt(gap);
            }

            public void Dispose() => Object.DestroyImmediate(scratch);

        }

        static void Closeup(Camera source, Transform wrist, Transform elbow, bool left, bool back,
            string path, int width = 1000, int height = 680)
        {
            Transform finger = Fingertip(wrist);
            var hand = wrist.GetComponentInChildren<HandRigDriver>();
            Transform[] anatomy = hand.GetComponentsInChildren<Transform>();
            Vector3 pivot = anatomy.Single(t => t.name == "hand.R_02").position;
            Vector3 middle = anatomy.Single(t => t.name == "middle_01.R_025").position;
            Vector3 index = anatomy.Single(t => t.name == "index_01.R_017").position;
            Vector3 pinky = anatomy.Single(t => t.name == "pinky_01.R_041").position;
            Vector3 longitudinal = (middle-pivot).normalized;
            Vector3 view = Vector3.Cross(longitudinal,index-pinky).normalized * (left ? 1 : -1);
            if (back) view = -view;
            Vector3 aim = Vector3.Lerp(elbow.position,finger.position,.56f);

            var subject = new GameObject("Wrist evidence camera");
            var camera = subject.AddComponent<Camera>();
            camera.enabled = false;
            camera.CopyFrom(source);
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.13f,.15f,.17f);
            camera.orthographic = true;
            camera.orthographicSize = .17f;
            camera.nearClipPlane = .03f;
            camera.farClipPlane = .78f;
            camera.transform.position = aim + (view + longitudinal*(back ? .38f : .12f)).normalized * .56f;
            camera.transform.rotation = Quaternion.LookRotation(aim-camera.transform.position,
                Vector3.Cross(view,(finger.position-elbow.position).normalized));
            try { Capture(camera,path,width,height); }
            finally { Object.DestroyImmediate(subject); }
        }

        static void Capture(Camera camera,string path,int width,int height)
        {
            var rt = new RenderTexture(width,height,24,RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var image = new Texture2D(width,height,TextureFormat.RGB24,false);
            var previous = RenderTexture.active;
            var target = camera.targetTexture;
            try
            {
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0,0,width,height),0,0,false);
                image.Apply(false,false);
                Color32 background = image.GetPixel(0,0);
                int foreground = image.GetPixels32().Where((_,i) => i % 63 == 0).Count(p =>
                    Mathf.Abs(p.r-background.r) + Mathf.Abs(p.g-background.g) + Mathf.Abs(p.b-background.b) > 24);
                Assert.That(foreground,Is.GreaterThan(115),"Capture is empty: " + Path.GetFileName(path));
                File.WriteAllBytes(path,image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = target;
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(rt);
            }
        }
    }
}
