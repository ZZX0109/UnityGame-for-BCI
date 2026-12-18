using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class HandContactReplayTests
    {
        [Serializable]
        sealed class Sample
        {
            public int frame;
            public double time;
            public string side;
            public Pose head;
            public bool[] valid;
            public Pose[] tracked;
            public Pose[] model;
            public bool modelVisible;
        }

        [UnityTest]
        public IEnumerator ReplayRecordedHandContact()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_REPLAY")))
                Assert.Ignore("No captured hand trace supplied.");
            yield return new EnterPlayMode();
            string input = Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_REPLAY");
            string output = Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_REPORT");
            string images = Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_CAPTURE");
            int begin = int.TryParse(Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_BEGIN"), out int first)
                ? first : 0;
            int end = int.TryParse(Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_END"), out int last)
                ? last : int.MaxValue;
            var samples = File.ReadLines(input).Select(JsonUtility.FromJson<Sample>)
                .GroupBy(sample => sample.frame).ToArray();
            Assert.That(samples.Length, Is.GreaterThan(200));
            EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var lab = Object.FindObjectOfType<BareHandFreedomLab>();
            lab.enabled = false;
            var head = Camera.main.transform;
            var poseDriver = head.GetComponents<Behaviour>().Single(c => c.GetType().Name == "TrackedPoseDriver");
            poseDriver.enabled = false;
            var body = lab.dualArms.GetComponent<FullBodyPoseController>();
            var leftSkin = Palm(body.leftWrist);
            var rightSkin = Palm(body.rightWrist);
            var preview = string.IsNullOrEmpty(images) ? null :
                new GameObject("Contact replay camera").AddComponent<Camera>();
            if (preview) preview.enabled = false;
            var left = new BareHandJointFrame();
            var right = new BareHandJointFrame();
            var bends = body.GetComponentsInChildren<UpperLimbWristSkinBend>();
            var bendUpdate = typeof(UpperLimbWristSkinBend).GetMethod("LateUpdate",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            int intersections = 0;
            bool previewOnly = Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_PREVIEW_ONLY") == "1";
            using (var costs = new StreamWriter(output + ".timing.csv"))
            using (var tracking = new StreamWriter(output + ".jsonl"))
            using (var report = new StreamWriter(output))
            {
                report.WriteLine("frame,side,index_middle,index_palm,max_change_from_recorded_model_m,index_rx,index_ry,index_rz,palm_x,palm_y,palm_z,thumb_tip_error_m,thumb_index_m,thumb_middle_m,thumb_contacts,skin_thumb_index_mm,skin_thumb_middle_mm,skin_thumb_tip_error_mm,skin_index_tip_error_mm");
                foreach (var group in samples)
                {
                    if (group.Key > end) break;
                    var l = group.Single(s => s.side == "Left");
                    var r = group.Single(s => s.side == "Right");
                    head.SetLocalPositionAndRotation(l.head.position, l.head.rotation);
                    SetFrame(left, l);
                    SetFrame(right, r);
                    double start = Time.realtimeSinceStartupAsDouble;
                    lab.dualArms.Apply(left, right);
                    double elapsed = (Time.realtimeSinceStartupAsDouble - start) * 1000;
                    costs.WriteLine(FormattableString.Invariant($"{group.Key},{elapsed:R}"));
                    lab.dualArms.WriteContactFrame(tracking, left, right, l.time, group.Key);
                    if (group.Key < begin) continue;
                    bool capture = group.Key == 651 || group.Key == 803 || group.Key == 1206 ||
                        group.Key == 1296 || group.Key == 1594;
                    if (previewOnly && !capture) continue;
                    foreach (var bend in bends) bendUpdate.Invoke(bend, null);
                    intersections += leftSkin.Write(report, l, head.parent, capture);
                    intersections += rightSkin.Write(report, r, head.parent, capture);
                    if (preview && capture)
                    {
                        // Each rendered capture needs a fresh Unity skinning pass.
                        yield return null;
                        Capture(preview, head.parent, group.Key == 803 ? r : l, images);
                    }
                }
            }
            leftSkin.Dispose();
            rightSkin.Dispose();
            if (Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_ASSERT_CLEAR") == "1")
                Assert.That(intersections, Is.Zero, "Recorded index–middle, index–palm or thumb intersections");
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator KnifeDisplayWithSyntheticJoints()
        {
            yield return new EnterPlayMode();
            EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var check=Object.FindObjectOfType<BareHandContactCheck>();
            var space=check.space;
            var rig=check.lab.dualArms;
            var head=rig.TrackingHead;
            var table=GameObject.CreatePrimitive(PrimitiveType.Cube);
            table.transform.localScale=new Vector3(.9f,.05f,.52f);
            table.transform.SetPositionAndRotation(space.TransformPoint(head.position+new Vector3(0,-.405f,.49f)),space.rotation);
            var desk=new TrackedTasks.TrackedDesk(table.GetComponent<BoxCollider>(),TextWriter.Null,1);
            var knife=desk.Suite.Knife;
            var palm=new BareHandJointFrame();
            var empty=new BareHandJointFrame();
            var baked=new Mesh();
            var points=new List<Vector3>();
            var camera=new GameObject("Knife witness").AddComponent<Camera>();
            camera.enabled=false;
            var centre=knife.Profile.colliders[1].transform.position;
            var output=Environment.GetEnvironmentVariable("NEURALIFE_R2_TEST_TRACES");
            rig.ShowShortWrists();
            float minimum=float.PositiveInfinity,worstHover=0;
            try
            {
                // Same right-hand joint stream in both passes. The control pass
                // provides unconstrained FK for comparison, with no prop writes.
                for(int jCase=0;jCase<6;jCase++)
                for(int pass=0;pass<2;pass++)
                {
                    bool left=(jCase&1)==1;
                    float mirror=left?-1:1;
                    bool bladeCase=jCase>=4;
                    var focus=knife.Profile.colliders[bladeCase?0:1].transform.position;
                    rig.Desk=pass==0?null:desk;
                    float grip=float.PositiveInfinity,blade=float.PositiveInfinity;
                    for(int t=0;t<=20;t++)
                    {
                        palm.BeginFrame(jCase*2+pass+t*.02);
                        var wrist=space.InverseTransformPoint(focus)+new Vector3(.023f*mirror,.054f-.002f*t,jCase==2 || jCase==3?-.127f:-.145f);
                        void Joint(int index,float x,float y,float z) =>
                            palm.SetJoint(XRHandJointIDUtility.FromIndex(index),new Pose(
                                wrist+new Vector3(mirror*x,y,z)*.001f,Quaternion.identity));
                        Joint(0,0,0,0); Joint(1,0,0,42);
                        for(int j=0;j<4;j++) Joint(2+j,-29-j*11,-7-j*3,20+19*j);
                        for(int f=0;f<4;f++)
                        for(int j=0;j<5;j++)
                            Joint(6+5*f+j,-23+22*f,0,j==0?30:82+(j-1)*(f==3?19:24));
                        rig.Apply(left?palm:empty,left?empty:palm,head);
                        var skin=rig.VisiblePalm(left);
                        Assert.True(skin,"Elena hand did not bind");
                        skin.BakeMesh(baked,true);
                        baked.GetVertices(points);
                        Assert.Greater(points.Count,100);
                        if(t==20)
                        {
                            // Cross-check the world-space witness against bind poses
                            // instead of trusting mesh scale or a camera projection.
                            var mesh=skin.sharedMesh;
                            var source=mesh.vertices;
                            var binds=mesh.bindposes;
                            var bones=skin.bones;
                            var weights=mesh.boneWeights;
                            float worst=0;
                            for(int i=0;i<points.Count;i+=13)
                            {
                                Vector3 Bind(int j)=>bones[j].localToWorldMatrix.MultiplyPoint3x4(
                                    binds[j].MultiplyPoint3x4(source[i]));
                                var w=weights[i];
                                var pos=Bind(w.boneIndex0)*w.weight0+Bind(w.boneIndex1)*w.weight1+
                                    Bind(w.boneIndex2)*w.weight2+Bind(w.boneIndex3)*w.weight3;
                                worst=Mathf.Max(worst,(skin.transform.TransformPoint(points[i])-pos).magnitude);
                            }
                            Debug.Log($"Knife scale {skin.transform.lossyScale:F3} max bind error {worst*1000:F4} mm");
                            Assert.Less(worst,.0001f);
                        }
                        float Gap(int part)=>BareHandContactCheck.SkinBoxGapMm(points,skin.transform,
                            (BoxCollider)knife.Profile.colliders[part]);
                        blade=Mathf.Min(blade,Gap(0));
                        grip=Mathf.Min(grip,Gap(1));
                    }
                    Debug.Log($"Knife skin case={jCase} pass={pass} blade={blade:F3} grip={grip:F3} mm");
                    if(jCase==0 && !string.IsNullOrEmpty(output))
                    {
                        Directory.CreateDirectory(output);
                        var offset=space.TransformDirection(new Vector3(.45f,.038f,.022f));
                        camera.transform.SetPositionAndRotation(centre+offset,Quaternion.LookRotation(-offset,space.up));
                        camera.clearFlags=CameraClearFlags.SolidColor;
                        camera.backgroundColor=new Color(.09f,.13f,.17f);
                        camera.orthographic=true;
                        camera.orthographicSize=.11f;
                        camera.nearClipPlane=.01f;
                        SaveFrame(camera,Path.Combine(output,"knife-"+pass+".png"));
                    }
                    if(pass==0) Assert.Less(Mathf.Min(grip,blade),0,"counterexample missed the tool");
                    else
                    {
                        minimum=Mathf.Min(minimum,Mathf.Min(grip,blade));
                        if(!bladeCase) worstHover=Mathf.Max(worstHover,grip);
                    }
                }
            }
            finally
            {
                rig.Desk=null;
                desk.Dispose();
                Object.Destroy(baked);
                Object.Destroy(table);
                Object.Destroy(camera.gameObject);
            }
            yield return new ExitPlayMode();
            Assert.GreaterOrEqual(minimum,-.5f,"visible vertex inside tool (mm)");
            Assert.LessOrEqual(worstHover,2f,"visible finger above handle (mm)");
        }

        static void Capture(Camera camera, Transform space, Sample sample, string prefix)
        {
            Vector3 Joint(XRHandJointID id) => space.TransformPoint(sample.tracked[id.ToIndex()].position);
            Vector3 wrist = Joint(XRHandJointID.Wrist);
            Vector3 knuckle = Joint(XRHandJointID.IndexProximal);
            Vector3 towardFingers = Joint(XRHandJointID.MiddleProximal) - wrist;
            Vector3 across = Joint(XRHandJointID.LittleProximal) - knuckle;
            Vector3 palmNormal = Vector3.Cross(towardFingers, across).normalized * (sample.side == "Left" ? 1 : -1);
            Vector3 focus = wrist + towardFingers * 0.94f;
            Vector3 offset = (palmNormal - across.normalized * 0.32f +
                towardFingers.normalized * 0.22f).normalized;
            camera.transform.SetPositionAndRotation(focus + offset * 0.35f,
                Quaternion.LookRotation(-offset, towardFingers));
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.046f, 0.074f, 0.115f);
            camera.orthographic = true;
            camera.orthographicSize = 0.116f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 1f;
            SaveFrame(camera,prefix+"-"+sample.frame+".png");
        }

        static void SaveFrame(Camera camera,string path)
        {
            var target = RenderTexture.GetTemporary(800, 600, 24);
            var image = new Texture2D(800, 600, TextureFormat.RGB24, false);
            var prior = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 800, 600), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = prior;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
            }
        }

        static Skin Palm(Transform wrist)
        {
            var hand = wrist.GetComponentInChildren<HandRigDriver>();
            return new Skin(hand.GetComponentInChildren<SkinnedMeshRenderer>(),
                            hand.GetComponentsInChildren<Transform>());
        }

        static void SetFrame(BareHandJointFrame frame, Sample sample)
        {
            frame.BeginFrame(sample.time);
            for (int i = 0; i < sample.valid.Length; i++)
                if (sample.valid[i])
                    frame.SetJoint(XRHandJointIDUtility.FromIndex(i), sample.tracked[i]);
        }

        sealed class Skin : IDisposable
        {
            struct Triangle
            {
                internal Vector3 A, B, C, Min, Max;
            }
            readonly SkinnedMeshRenderer renderer;
            readonly Transform[] joints;
            readonly Mesh mesh = new Mesh();
            readonly int[][] faces = new int[4][];
            readonly List<Vector3> vertices = new List<Vector3>();

            internal Skin(SkinnedMeshRenderer renderer, Transform[] hierarchy)
            {
                this.renderer = renderer;
                joints = Enumerable.Range(0, BareHandJointFrame.JointCount)
                    .Select(i => BareHandSkin.FindBone(hierarchy, XRHandJointIDUtility.FromIndex(i))).ToArray();
                var names = renderer.bones.Select(bone => bone ? bone.name : "").ToArray();
                var skin = renderer.sharedMesh;
                int[] zones = skin.boneWeights.Select(w => Zone(names[w.boneIndex0])).ToArray();
                int[] triangles = skin.triangles;
                for (int zone = 0; zone < faces.Length; zone++)
                {
                    var result = new List<int>();
                    for (int i = 0; i < triangles.Length; i += 3)
                        if (zones[triangles[i]] == zone && zones[triangles[i + 1]] == zone &&
                            zones[triangles[i + 2]] == zone)
                            result.AddRange(new[] { triangles[i], triangles[i + 1], triangles[i + 2] });
                    Assert.That(result.Count, Is.GreaterThan(0), "Skin region " + zone);
                    faces[zone] = result.ToArray();
                }
            }

            static int Zone(string bone)
            {
                if (bone.StartsWith("index_0", StringComparison.Ordinal)) return 0;
                if (bone.StartsWith("middle_0", StringComparison.Ordinal)) return 1;
                if (bone.StartsWith("thumb_0", StringComparison.Ordinal)) return 3;
                if (bone.StartsWith("hand.", StringComparison.Ordinal) || bone.Contains("_base.R_")) return 2;
                return -1;
            }

            internal int Write(TextWriter output, Sample sample, Transform tracking, bool measureGaps)
            {
                if (!sample.modelVisible || !renderer.enabled) return 0;
                renderer.BakeMesh(mesh, true);
                mesh.GetVertices(vertices);
                var matrix = renderer.localToWorldMatrix;
                for (int i = 0; i < vertices.Count; i++) vertices[i] = matrix.MultiplyPoint3x4(vertices[i]);
                float error = 0;
                for (int i = 0; i < joints.Length; i++)
                    error = Mathf.Max(error, Vector3.Distance(tracking.InverseTransformPoint(joints[i].position),
                                                            sample.model[i].position));
                var turn = joints[XRHandJointID.IndexIntermediate.ToIndex()].localEulerAngles;
                int middleHits = CountIntersections(faces[0], faces[1], out _);
                int palmHits = CountIntersections(faces[0], faces[2], out Vector3 point);
                int thumbHits = CountIntersections(faces[3], faces[0], out _) + CountIntersections(faces[3], faces[1], out _);
                point = tracking.InverseTransformPoint(point);
                string location = palmHits > 0
                    ? FormattableString.Invariant($"{point.x:R},{point.y:R},{point.z:R}") : ",,";
                int thumbTip = XRHandJointID.ThumbTip.ToIndex();
                Vector3 thumb = joints[thumbTip].position;
                float thumbError = Vector3.Distance(tracking.InverseTransformPoint(thumb), sample.tracked[thumbTip].position);
                float thumbIndex = FingerDistance(thumb, XRHandJointID.IndexProximal);
                float thumbMiddle = FingerDistance(thumb, XRHandJointID.MiddleProximal);
                string gaps = ",,,";
                if (measureGaps)
                {
                    float a = VertexDistance(3, 0), b = VertexDistance(3, 1);
                    float c = NearestTip(3, tracking.TransformPoint(sample.tracked[thumbTip].position));
                    float d = NearestTip(0, tracking.TransformPoint(sample.tracked[XRHandJointID.IndexTip.ToIndex()].position));
                    gaps = FormattableString.Invariant($"{a:F3},{b:F3},{c:F3},{d:F3}");
                }
                output.WriteLine(FormattableString.Invariant(
                    $"{sample.frame},{sample.side},{middleHits},{palmHits},{error:R},{turn.x:R},{turn.y:R},{turn.z:R},{location},{thumbError:R},{thumbIndex:R},{thumbMiddle:R},{thumbHits},{gaps}"));
                return middleHits + palmHits + thumbHits;
            }

            // Vertex distances bound the gap from above. Use triangle crossings,
            // not this distance, to distinguish penetration from close contact.
            float VertexDistance(int a, int b)
            {
                int[] target = faces[b].Distinct().ToArray();
                float best = float.PositiveInfinity;
                foreach (int i in faces[a].Distinct())
                {
                    Vector3 p = vertices[i];
                    foreach (int j in target)
                    {
                        Vector3 v = vertices[j];
                        if ((v.x-p.x)*(v.x-p.x) >= best) continue;
                        best = Mathf.Min(best, (p-v).sqrMagnitude);
                    }
                }
                return Mathf.Sqrt(best) * 1000f;
            }

            float NearestTip(int zone, Vector3 tip) =>
                faces[zone].Min(index => Vector3.Distance(vertices[index], tip)) * 1000f;

            float FingerDistance(Vector3 point, XRHandJointID proximal)
            {
                int first = proximal.ToIndex();
                return Mathf.Min(Vector3.Distance(point, joints[first].position),
                    Vector3.Distance(point, joints[first + 1].position),
                    Vector3.Distance(point, joints[first + 2].position));
            }

            int CountIntersections(int[] index, int[] other, out Vector3 firstPoint)
            {
                int hits = 0;
                firstPoint = Vector3.zero;
                var targets = new Triangle[other.Length / 3];
                float widest = 0;
                for (int j = 0; j < targets.Length; j++)
                {
                    Vector3 a = vertices[other[3*j]], b = vertices[other[3*j+1]], c = vertices[other[3*j+2]];
                    targets[j] = new Triangle { A = a, B = b, C = c,
                        Min = Vector3.Min(a, Vector3.Min(b, c)), Max = Vector3.Max(a, Vector3.Max(b, c)) };
                    widest = Mathf.Max(widest, targets[j].Max.x - targets[j].Min.x);
                }
                Array.Sort(targets, (first, second) => first.Min.x.CompareTo(second.Min.x));
                for (int i = 0; i < index.Length; i += 3)
                {
                    Vector3 a = vertices[index[i]], b = vertices[index[i + 1]], c = vertices[index[i + 2]];
                    Vector3 low = Vector3.Min(a, Vector3.Min(b, c)), high = Vector3.Max(a, Vector3.Max(b, c));
                    int lower = 0, upper = targets.Length;
                    while (lower < upper)
                    {
                        int middle = (lower + upper) / 2;
                        if (targets[middle].Min.x < low.x - widest - 0.000001f) lower = middle + 1;
                        else upper = middle;
                    }
                    for (int j = lower; j < targets.Length && targets[j].Min.x <= high.x; j++)
                    {
                        var target = targets[j];
                        Vector3 min = target.Min, max = target.Max;
                        if (high.x < min.x || max.x < low.x || high.y < min.y || max.y < low.y ||
                            high.z < min.z || max.z < low.z) continue;
                        Vector3 d = target.A, e = target.B, f = target.C;
                        if (Edge(a, b, d, e, f, out var hit) || Edge(b, c, d, e, f, out hit) ||
                            Edge(c, a, d, e, f, out hit) || Edge(d, e, a, b, c, out hit) ||
                            Edge(e, f, a, b, c, out hit) || Edge(f, d, a, b, c, out hit))
                        {
                            if (hits == 0) firstPoint = hit;
                            hits++;
                        }
                    }
                }
                return hits;
            }

            static bool Edge(Vector3 start, Vector3 end, Vector3 a, Vector3 b, Vector3 c, out Vector3 hit)
            {
                hit = Vector3.zero;
                Vector3 ray = end - start, ab = b - a, ac = c - a;
                Vector3 p = Vector3.Cross(ray, ac);
                float det = Vector3.Dot(ab, p);
                if (Mathf.Abs(det) < 1e-12f) return false;
                Vector3 t = start - a;
                float u = Vector3.Dot(t, p) / det;
                if (u <= 0 || u >= 1) return false;
                Vector3 q = Vector3.Cross(t, ab);
                float v = Vector3.Dot(ray, q) / det;
                float distance = Vector3.Dot(ac, q) / det;
                if (v <= 0 || u + v >= 1 || distance <= 0 || distance >= 1) return false;
                hit = start + ray * distance;
                return true;
            }

            public void Dispose() => Object.Destroy(mesh);
        }
    }
}
