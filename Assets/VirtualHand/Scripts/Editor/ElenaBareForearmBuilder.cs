using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Body;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>Fits the saved MPFB arm skin to the Elena palm on the existing avatar rig.</summary>
    public static class ElenaBareForearmBuilder
    {
        const string FullBodyPath = "Assets/VirtualHand/Prefabs/FirstPersonFullBody.prefab";
        const string ElenaPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string FullBodyModels = "Assets/VirtualHand/Models/FullBody/";
        const string Folder = "Assets/VirtualHand/Models/ElenaFF/Generated/BareForearms";
        const string PalmAssetPath = Folder + "/ElenaPalms.asset";
        const string SweaterMesh = "Human.toigo_fisherman_sweater";
        const float DonorCutM = -.085f;
        const float PalmCutM = .007f;
        const int SectionResolution = 64;

        [MenuItem("Neuralife/VirtualHand/Refresh Bare Forearms on Saved Prefabs")]
        public static void Refresh()
        {
            EditPrefab(FirstPersonHandPrefabBuilder.PrefabPath, ApplyToPair);
            EditPrefab(FullBodyPath, ApplyToBody);
            AssetDatabase.SaveAssets();
        }

        static void EditPrefab(string path, Action<GameObject> edit)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                edit(root);
                PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
                if (!saved) throw new InvalidOperationException("Could not save bare forearms to " + path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        internal static void ApplyToPair(GameObject root)
        {
            var donor = PrefabUtility.LoadPrefabContents(FullBodyPath);
            try { Apply(donor, root.GetComponent<ControllerHandPair>()); }
            finally { PrefabUtility.UnloadPrefabContents(donor); }
        }

        internal static void ApplyToBody(GameObject root) => Apply(root, null);

        static void Apply(GameObject avatar, ControllerHandPair pair)
        {
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(Folder).Replace('\\','/'), Path.GetFileName(Folder));

            var pose = avatar.GetComponent<FullBodyPoseController>();
            var visuals = avatar.transform.Find("BodyRoot/Visuals");
            var body = visuals.Find("Body").GetComponent<SkinnedMeshRenderer>();
            var donorMesh = AssetDatabase.LoadAssetAtPath<Mesh>(FullBodyModels + "Generated/Human_Body.asset");
            var handSource = AssetDatabase.LoadAssetAtPath<GameObject>(ElenaPath)
                .GetComponentInChildren<SkinnedMeshRenderer>(true);
            var originalHand = handSource.sharedMesh;
            Mesh savedPalm = AssetDatabase.LoadAssetAtPath<Mesh>(PalmAssetPath);
            if (pair || !savedPalm)
            {
                // Cut once in the authored right-hand pose. All attached instances must read
                // their exact seam from this same trimmed topology and native bind pose.
                HandRigDriver reference = pair ? pair.rightHand : pose.rightWrist.GetComponentInChildren<HandRigDriver>(true);
                var canonical = new SkinMeshSlice(reference.GetComponentInChildren<SkinnedMeshRenderer>(true),originalHand);
                canonical.Cut(new ArmFrame(reference,false).PlaneAt(PalmCutM),true);
                savedPalm = SaveMesh(PalmAssetPath,"Elena palms · original finger skin",mesh =>
                {
                    canonical.WriteMesh(mesh);
                    mesh.colors32 = Enumerable.Repeat(new Color32(255,255,255,255),mesh.vertexCount).ToArray();
                });
            }
            var material = MaterialForArms(handSource.sharedMaterial,body.sharedMaterial);
            var skinTexture = new Texture2D(2,2);
            string skinPath = AssetDatabase.GetAssetPath(handSource.sharedMaterial.GetTexture("baseColorTexture"));
            try
            {
                if (!skinTexture.LoadImage(File.ReadAllBytes(skinPath)))
                    throw new InvalidOperationException("Could not sample Elena's skin texture.");
                BuildSections(avatar,pair,body,donorMesh,pose,visuals,originalHand,savedPalm,material,skinTexture);
            }
            finally { Object.DestroyImmediate(skinTexture); }
        }

        static void BuildSections(GameObject avatar,ControllerHandPair pair,SkinnedMeshRenderer body,Mesh donorMesh,
            FullBodyPoseController pose,Transform visuals,Mesh originalHand,Mesh savedPalm,Material material,Texture2D skinTexture)
        {
            foreach (bool left in new[] { false, true })
            {
                Transform elbow = left ? pose.leftElbow : pose.rightElbow;
                Transform wrist = left ? pose.leftWrist : pose.rightWrist;
                var donorHand = wrist.GetComponentInChildren<HandRigDriver>(true);
                var donorFrame = new ArmFrame(donorHand, left, (wrist.position - elbow.position).normalized);
                HandRigDriver hand = pair ? (left ? pair.leftHand : pair.rightHand) : donorHand;
                var native = hand.GetComponentInChildren<SkinnedMeshRenderer>(true);

                var palmSlice = new SkinMeshSlice(native, savedPalm);
                var palmEdges = palmSlice.CutBoundary(originalHand.vertexCount);
                var destination = pair ? new ArmFrame(hand,left) : donorFrame;
                // A graft vertex shares the Elena deformation when its bind-space point,
                // bind matrices and skin weights agree with those of the cut palm.
                Transform nativePalm = native.bones.Single(b => b.name == "hand.R_02");
                Matrix4x4 nativeBindToWorld = nativePalm.localToWorldMatrix *
                    originalHand.bindposes[Array.IndexOf(native.bones,nativePalm)];
                var palm = new Rim(palmSlice,palmEdges,destination,nativeBindToWorld);
                native.sharedMaterial = material;
                PrefabUtility.RecordPrefabInstancePropertyModifications(native);

                var donorSkin = new SkinMeshSlice(body, donorMesh);
                Rim start = GetDonorRim(donorSkin, donorFrame, DonorCutM);
                string side = left ? "L" : "R";
                Transform parent = pair ? hand.transform.parent : visuals;
                string name = "Bare forearm skin " + side;
                Transform child = parent.Find(name);
                if (!child)
                {
                    child = new GameObject(name).transform;
                    child.SetParent(parent, false);
                }
                child.gameObject.layer = native.gameObject.layer;
                var arm = child.GetComponent<SkinnedMeshRenderer>();
                if (!arm) arm = child.gameObject.AddComponent<SkinnedMeshRenderer>();
                arm.sharedMaterial = material;
                arm.quality = SkinQuality.Bone4;
                arm.updateWhenOffscreen = true;
                BuildMesh(arm, donorSkin, start, palm, donorFrame, destination, pair != null,
                    Folder + (pair ? "/ElenaForearmFirstPerson_" : "/ElenaForearmAvatar_") + side + ".asset",
                    pair ? parent : elbow, native.bones, originalHand.bindposes, nativeBindToWorld, skinTexture);

                if (pair)
                {
                    Transform cuff = hand.transform.Find(FirstPersonWristCuffBuilder.CuffObjectName);
                    if (cuff) Object.DestroyImmediate(cuff.gameObject);
                }
            }

            if (!pair)
            {
                var bodySkin = new SkinMeshSlice(body, donorMesh);
                Vector3 across = (pose.rightUpperArm.position - pose.leftUpperArm.position).normalized;
                foreach (bool left in new[] { false, true })
                {
                    Transform elbow = left ? pose.leftElbow : pose.rightElbow;
                    Transform wrist = left ? pose.leftWrist : pose.rightWrist;
                    var frame = new ArmFrame(wrist.GetComponentInChildren<HandRigDriver>(true), left,
                        (wrist.position - elbow.position).normalized);
                    Vector3 outward = left ? -across : across;
                    bodySkin.Cut(frame.PlaneAt(DonorCutM), false,
                        center => Vector3.Dot(center - elbow.position,outward) > -.018f);
                }
                body.sharedMesh = SaveMesh(Folder + "/AvatarBody.asset","Avatar body with Elena wrist joins",bodySkin.WriteMesh);
                TrimSweater(visuals, pose);

                var appearance = avatar.GetComponent<FullBodyAppearanceController>();
                appearance.BodyRenderers = appearance.BodyRenderers
                    .Concat(visuals.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                        .Where(r => r.name.StartsWith("Bare forearm skin ", StringComparison.Ordinal)))
                    .Distinct().ToArray();
            }
        }

        static void TrimSweater(Transform visuals, FullBodyPoseController pose)
        {
            var sweater = visuals.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(r => r.sharedMaterial && r.sharedMaterial.name == SweaterMesh);
            var original = AssetDatabase.LoadAllAssetsAtPath(FullBodyModels + "neutral_adult_avatar.fbx")
                .OfType<Mesh>().Single(m => m.name == SweaterMesh);
            var garment = new SkinMeshSlice(sweater, original);
            // The importer gives the torso and sleeves one cloth submesh. Cut the two
            // shoulder openings in its rest space so the torso, skin weights and UVs stay intact.
            Vector3 across = (pose.rightUpperArm.position - pose.leftUpperArm.position).normalized;
            garment.Cut(new Plane(across, pose.rightUpperArm.position + across * .010f), false);
            garment.Cut(new Plane(-across, pose.leftUpperArm.position - across * .010f), false);
            sweater.sharedMesh = SaveMesh(Folder + "/AvatarTorsoGarment.asset","Torso garment with open shoulders",garment.WriteMesh);
            sweater.name = "Torso garment";
        }

        readonly struct ArmFrame
        {
            public readonly Vector3 Origin, Along, Radial, Dorsal;
            public ArmFrame(HandRigDriver driver, bool left, Vector3 axis = default)
            {
                var bones = driver.GetComponentsInChildren<Transform>(true);
                Vector3 P(string name) => bones.Single(b => ElenaNativeRigProfile.MatchesBone(b.name,name)).position;
                Origin = P("hand.R_02");
                Along = axis == Vector3.zero ? (P("middle_01") - Origin).normalized : axis;
                Radial = Vector3.ProjectOnPlane(P("index_01") - P("pinky_01"), Along).normalized;
                Dorsal = Vector3.Cross(Along, Radial) * (left ? 1f : -1f);
            }
            public Plane PlaneAt(float z) => new Plane(Along, Origin + Along * z);
            public Vector3 PositionIn(ArmFrame other, Vector3 world)
            {
                Vector3 v = world - Origin;
                return other.Origin + other.Radial * Vector3.Dot(v, Radial) +
                    other.Dorsal * Vector3.Dot(v, Dorsal) + other.Along * Vector3.Dot(v, Along);
            }
            public Vector3 DirectionIn(ArmFrame other, Vector3 v) =>
                other.Radial * Vector3.Dot(v, Radial) + other.Dorsal * Vector3.Dot(v, Dorsal) +
                other.Along * Vector3.Dot(v, Along);
        }

        readonly struct SectionPoint
        {
            public readonly Vector3 Position, Normal;
            public readonly Vector2 Uv;
            public readonly float Phase;
            public readonly Vector3 NativeBindPointWorld;
            public readonly BoneWeight NativeWeight;
            public SectionPoint(Vector3 position, Vector3 normal, Vector2 uv, float phase,
                Vector3 nativeBindPointWorld = default, BoneWeight nativeWeight = default)
            {
                Position = position; Normal = normal; Uv = uv; Phase = phase;
                NativeBindPointWorld = nativeBindPointWorld;
                NativeWeight = nativeWeight;
            }
        }

        sealed class Rim
        {
            public readonly SectionPoint[] Points;
            public Rim(SkinMeshSlice skin, List<SkinMeshSlice.Edge> edges, ArmFrame frame,
                Matrix4x4? nativeBindToWorld = null)
            {
                // A plane may also intersect other body parts. Select the one closed contour
                // surrounding the arm axis and weld only coincident UV seam vertices.
                var linked = new Dictionary<Vector3Int,List<int>>();
                Vector3Int Key(int i) => Vector3Int.RoundToInt(skin.WorldPoints[i] * 100000f);
                var graph = new Dictionary<Vector3Int,HashSet<Vector3Int>>();
                void Add(int i, Vector3Int a, Vector3Int b)
                {
                    if (!linked.TryGetValue(a,out var indices)) linked[a] = indices = new List<int>();
                    if (!indices.Contains(i)) indices.Add(i);
                    if (!graph.TryGetValue(a,out var neighbors)) graph[a] = neighbors = new HashSet<Vector3Int>();
                    neighbors.Add(b);
                }
                foreach (var edge in edges)
                {
                    Vector3Int a = Key(edge.A), b = Key(edge.B);
                    if (a == b) continue;
                    Add(edge.A,a,b);
                    Add(edge.B,b,a);
                }

                var closed = new List<List<Vector3Int>>();
                var visited = new HashSet<Vector3Int>();
                foreach (var entry in graph.Keys)
                {
                    if (!visited.Add(entry)) continue;
                    var group = new List<Vector3Int> { entry };
                    for (int i = 0; i < group.Count; i++)
                        foreach (var next in graph[group[i]])
                            if (visited.Add(next)) group.Add(next);
                    if (group.Count >= 12 && group.All(v => graph[v].Count == 2)) closed.Add(group);
                }
                float RadialDistance(List<Vector3Int> group) => Vector3.ProjectOnPlane(
                    group.Aggregate(Vector3.zero, (sum,key) => sum + skin.WorldPoints[linked[key][0]]) / group.Count
                    - frame.Origin, frame.Along).sqrMagnitude;
                var outline = closed.OrderBy(RadialDistance).FirstOrDefault();
                if (outline == null || RadialDistance(outline) > .025f * .025f)
                    throw new InvalidOperationException("No closed arm section near " + frame.Origin + " (edges: " + edges.Count + ").");

                var position = outline.Select(k => skin.WorldPoints[linked[k][0]]).ToArray();
                float r0 = position.Min(v => Vector3.Dot(v,frame.Radial)), r1 = position.Max(v => Vector3.Dot(v,frame.Radial));
                float d0 = position.Min(v => Vector3.Dot(v,frame.Dorsal)), d1 = position.Max(v => Vector3.Dot(v,frame.Dorsal));
                Points = outline.Select((key,i) =>
                {
                    var ids = linked[key];
                    float angle = Mathf.Atan2(Vector3.Dot(position[i],frame.Dorsal) - (d0+d1)*.5f,
                        Vector3.Dot(position[i],frame.Radial) - (r0+r1)*.5f);
                    Vector3 normal = ids.Aggregate(Vector3.zero, (n,index) => n + skin.WorldNormals[index]).normalized;
                    return new SectionPoint(position[i], normal, skin.SkinUv[ids[0]], Mathf.Repeat(angle / (2f*Mathf.PI) + .5f,1f),
                        nativeBindToWorld.HasValue ? nativeBindToWorld.Value.MultiplyPoint3x4(skin.BindVertex(ids[0])) : default,
                        nativeBindToWorld.HasValue ? skin.WeightAt(ids[0]) : default);
                }).OrderBy(x => x.Phase).ToArray();
            }

            public SectionPoint At(float phase)
            {
                int end = Array.FindIndex(Points, p => p.Phase >= phase);
                if (end < 0) end = 0;
                SectionPoint a = Points[(end + Points.Length - 1) % Points.Length], b = Points[end];
                float start = end == 0 && phase <= b.Phase ? a.Phase - 1f : a.Phase;
                float finish = end == 0 && phase > b.Phase ? b.Phase + 1f : b.Phase;
                float t = Mathf.InverseLerp(start,finish,phase);
                // UV islands may repeat a position with unrelated coordinates.
                Vector2 uv = (b.Uv-a.Uv).sqrMagnitude < .12f*.12f ? Vector2.Lerp(a.Uv,b.Uv,t) : t < .5f ? a.Uv : b.Uv;
                return new SectionPoint(Vector3.Lerp(a.Position,b.Position,t), Vector3.Lerp(a.Normal,b.Normal,t).normalized,
                    uv,phase,default,
                    a.NativeWeight.weight0 > 0 ? SkinMeshSlice.InterpolateWeights(a.NativeWeight,b.NativeWeight,t) : default);
            }
        }

        static Rim GetDonorRim(SkinMeshSlice skin, ArmFrame frame, float distance)
        {
            return new Rim(skin, skin.Section(frame.PlaneAt(distance)), frame);
        }

        static void BuildMesh(SkinnedMeshRenderer arm, SkinMeshSlice donor, Rim start, Rim palm,
            ArmFrame template, ArmFrame destination, bool detached, string path,
            Transform proximalBone, Transform[] nativeBones, Matrix4x4[] nativeBindposes, Matrix4x4 nativeBindToWorld,
            Texture2D skinTexture)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Color>();
            var nativeUv = new List<Vector2>();
            var bodyUv = new List<Vector2>();
            var weights = new List<BoneWeight>();
            var triangles = new List<int>();
            var worldToMesh = arm.transform.worldToLocalMatrix;
            var normalToMesh = arm.transform.localToWorldMatrix.transpose;
            var used = palm.Points.SelectMany(p => Indices(p.NativeWeight)).Distinct().OrderBy(i => i).ToArray();
            var remap = used.Select((index,slot) => (index,slot)).ToDictionary(x => x.index,x => x.slot+1);
            arm.bones = new[] { proximalBone }.Concat(used.Select(i => nativeBones[i])).ToArray();
            arm.rootBone = proximalBone;
            var rigidProximal = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            SectionPoint[] previous = null;
            int previousStart = 0;
            var matchedNormals = new List<(int index, Vector3 normal, float blend)>();

            bool mirroredWinding = Vector3.Dot(Vector3.Cross(destination.Radial,destination.Dorsal),destination.Along) < 0;
            // Carry the low frequencies of Elena's skin around the section. The shader keeps
            // the original detail at the join and avoids dragging a one-pixel UV strip axially.
            Color SkinColor(float phase)
            {
                Color value = Color.clear;
                for (int i = -3; i <= 3; i++)
                {
                    Vector2 uv = palm.At(Mathf.Repeat(phase + i*.012f,1)).Uv;
                    value += skinTexture.GetPixelBilinear(uv.x,uv.y) * (4-Mathf.Abs(i));
                }
                return value/16f;
            }

            void Triangle(int a, int b, int c, bool cap = false)
            {
                Vector3 direction = Vector3.Cross(vertices[b]-vertices[a], vertices[c]-vertices[a]);
                if (direction.sqrMagnitude <= 1e-18f) return;
                if (mirroredWinding != cap) (b,c) = (c,b);
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
            }
            BoneWeight MappedWeight(BoneWeight weight) => new BoneWeight
            {
                boneIndex0 = weight.weight0 > 0 ? remap[weight.boneIndex0] : 0, weight0 = weight.weight0,
                boneIndex1 = weight.weight1 > 0 ? remap[weight.boneIndex1] : 0, weight1 = weight.weight1,
                boneIndex2 = weight.weight2 > 0 ? remap[weight.boneIndex2] : 0, weight2 = weight.weight2,
                boneIndex3 = weight.weight3 > 0 ? remap[weight.boneIndex3] : 0, weight3 = weight.weight3
            };

            void AddRing(SectionPoint[] ring, float wristWeight, float materialBlend = 0,
                float normalBlend = 0, bool nativeBoundary = false)
            {
                int offset = vertices.Count;
                foreach (var point in ring)
                {
                    vertices.Add(worldToMesh.MultiplyPoint3x4(nativeBoundary ? point.NativeBindPointWorld : point.Position));
                    normals.Add(normalToMesh.MultiplyVector(point.Normal).normalized);
                    Color color = nativeBoundary ? skinTexture.GetPixelBilinear(point.Uv.x,point.Uv.y) :
                        materialBlend > 0 ? SkinColor(point.Phase) : Color.white;
                    // Alpha 1 identifies the original, textured palm. The graft's tone
                    // approaches that texture without sampling across its UV island seams.
                    color.a = materialBlend*.99f;
                    colors.Add(color);
                    nativeUv.Add(materialBlend > 0 ? (nativeBoundary ? point.Uv : palm.At(point.Phase).Uv) : default);
                    bodyUv.Add(nativeBoundary ? default : point.Uv);
                    weights.Add(wristWeight > 0
                        ? SkinMeshSlice.InterpolateWeights(rigidProximal,MappedWeight(point.NativeWeight),wristWeight)
                        : rigidProximal);
                    if (normalBlend > 0)
                        matchedNormals.Add((vertices.Count-1,normals[normals.Count-1],normalBlend));
                }
                if (previous != null)
                {
                    int a = 0, b = 0;
                    while (a < previous.Length || b < ring.Length)
                    {
                        float nextA = a+1 < previous.Length ? previous[a+1].Phase : a == previous.Length ? 3f : previous[0].Phase+1f;
                        float nextB = b+1 < ring.Length ? ring[b+1].Phase : b == ring.Length ? 3f : ring[0].Phase+1f;
                        if (nextA <= nextB)
                        {
                            Triangle(previousStart + a % previous.Length, previousStart + (a+1) % previous.Length,
                                offset + b % ring.Length);
                            a++;
                        }
                        else
                        {
                            Triangle(previousStart + a % previous.Length, offset + (b+1) % ring.Length,
                                offset + b % ring.Length);
                            b++;
                        }
                    }
                }
                previous = ring;
                previousStart = offset;
            }
            SectionPoint Mapped(SectionPoint p) => new SectionPoint(template.PositionIn(destination,p.Position),
                template.DirectionIn(destination,p.Normal),p.Uv,p.Phase);
            SectionPoint[] Uniform(Func<float,SectionPoint> sample) => Enumerable.Range(0,SectionResolution)
                .Select(i => sample(i/(float)SectionResolution)).ToArray();

            var transitions = new List<SectionPoint[]>();
            const int transitionSteps = 14;
            float palmZ = palm.Points.Average(p => Vector3.Dot(p.Position-destination.Origin,destination.Along));
            for (int i = transitionSteps-1; i >= 1; i--)
            {
                float t = i/(float)transitionSteps;
                float donorZ = Mathf.Lerp(DonorCutM,-.010f,t);
                float z = Mathf.Lerp(DonorCutM,palmZ,t);
                var sample = GetDonorRim(donor,template,donorZ);
                float fit = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.55f,1,t));
                SectionPoint Transition(float phase)
                {
                    SectionPoint d = Mapped(sample.At(phase)), e = palm.At(phase);
                    Vector3 donorPoint = d.Position + destination.Along * (z-donorZ);
                    Vector3 palmPoint = e.Position + destination.Along * (z-palmZ);
                    // Shallow radial and dorsal-ulnar prominences on the donor wrist profile.
                    float theta = (phase-.5f)*2f*Mathf.PI;
                    float Lift(float angle,float at,float height) => height *
                        Mathf.Pow(Mathf.Max(0,Mathf.Cos(theta-angle)),12) *
                        Mathf.Exp(-Mathf.Pow((z-at)/.010f,2));
                    float styloids = (1f-fit) * (Lift(.16f,-.018f,.0012f) + Lift(2.75f,-.029f,.0014f));
                    return new SectionPoint(Vector3.Lerp(donorPoint,palmPoint,fit) + d.Normal*styloids,
                        Vector3.Lerp(d.Normal,e.Normal,fit).normalized,d.Uv,phase,default,e.NativeWeight);
                }
                transitions.Add(i >= transitionSteps-2 ? palm.Points.Select(p => Transition(p.Phase)).ToArray() :
                    Uniform(Transition));
            }

            if (detached)
            {
                var sections = new List<SectionPoint[]>();
                foreach (float z in new[] { -.105f,-.125f,-.145f,-.165f,-.185f,-.204f,-.222f })
                {
                    Rim r = GetDonorRim(donor,template,z);
                    sections.Add(Uniform(phase => Mapped(r.At(phase))));
                }
                SectionPoint[] end = sections[sections.Count-1];
                Vector3 center = end.Aggregate(Vector3.zero,(sum,p) => sum+p.Position) / end.Length;
                Vector3 tip = center - destination.Along * .016f;
                SectionPoint[] rounded = end.Select(p => new SectionPoint(
                    Vector3.Lerp(center,p.Position,.72f)-destination.Along*.011f,
                    (p.Normal-destination.Along).normalized,p.Uv,p.Phase)).ToArray();
                AddRing(rounded,0);
                int cap = vertices.Count;
                vertices.Add(worldToMesh.MultiplyPoint3x4(tip));
                normals.Add(normalToMesh.MultiplyVector(-destination.Along).normalized);
                colors.Add(new Color(1,1,1,0));
                nativeUv.Add(Vector2.zero);
                bodyUv.Add(end[0].Uv);
                weights.Add(new BoneWeight { boneIndex0 = 0, weight0 = 1f });
                for (int i = 0; i < rounded.Length; i++) Triangle(cap,i,(i+1)%rounded.Length,true);
                for (int i = sections.Count-1; i >= 0; i--) AddRing(sections[i],0);
            }
            int proximalWeldStart = vertices.Count;
            AddRing(start.Points.Select(Mapped).ToArray(),0,normalBlend:1);
            int proximalWeldCount = vertices.Count - proximalWeldStart;
            for (int i = transitions.Count-1; i >= 0; i--)
            {
                float t = (transitions.Count-i)/(float)transitionSteps;
                float matchNormal = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.65f,1,t));
                AddRing(transitions[i],Mathf.SmoothStep(0,1,t),t,matchNormal);
            }
            int distalWeldStart = vertices.Count;
            AddRing(palm.Points,1,1,1,true);

            var meshToWorld = arm.transform.localToWorldMatrix;
            var meshToNativeBind = nativeBindToWorld.inverse * meshToWorld;
            arm.sharedMesh = SaveMesh(path,Path.GetFileNameWithoutExtension(path),mesh =>
            {
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
                mesh.SetUVs(0,nativeUv);
                mesh.SetUVs(1,bodyUv);
                // The unused third UV channel tags both boundaries for bake readback.
                var welds = new Vector2[vertices.Count];
                for (int i = proximalWeldStart; i < proximalWeldStart+proximalWeldCount; i++) welds[i] = Vector2.right;
                for (int i = distalWeldStart; i < welds.Length; i++) welds[i] = Vector2.up;
                mesh.uv3 = welds;
                mesh.SetTriangles(triangles,0);
                mesh.boneWeights = weights.ToArray();
                mesh.bindposes = new[] { proximalBone.worldToLocalMatrix * meshToWorld }
                    .Concat(used.Select(i => nativeBindposes[i] * meshToNativeBind)).ToArray();
                mesh.RecalculateNormals();
                var smooth = mesh.normals;
                foreach (var (index,normal,blend) in matchedNormals)
                    smooth[index] = Vector3.Lerp(smooth[index],normal,blend).normalized;
                mesh.normals = smooth;
                mesh.RecalculateBounds();
            });
            arm.localBounds = arm.sharedMesh.bounds;
            Debug.Log($"[ElenaBareForearm] {arm.sharedMesh.name}: {vertices.Count} vertices, {triangles.Count/3} faces, " +
                $"proximal {proximalWeldCount}, palm {vertices.Count-distalWeldStart} weld vertices.");
        }

        static IEnumerable<int> Indices(BoneWeight weight)
        {
            if (weight.weight0 > 0) yield return weight.boneIndex0;
            if (weight.weight1 > 0) yield return weight.boneIndex1;
            if (weight.weight2 > 0) yield return weight.boneIndex2;
            if (weight.weight3 > 0) yield return weight.boneIndex3;
        }

        static Material MaterialForArms(Material native,Material donor)
        {
            string path = Folder + "/ElenaForearmSkin.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find("Neuralife/Elena Forearm Skin");
            if (!shader) throw new InvalidOperationException("Elena forearm skin shader did not import.");
            if (!material)
            {
                material = new Material(shader) { name = "Elena forearm skin" };
                AssetDatabase.CreateAsset(material,path);
            }
            const string sourceMap = "metallicRoughnessTexture";
            void CopyMap(Material source,string from,string to)
            {
                material.SetTexture(to,source.GetTexture(from));
                material.SetTextureScale(to,source.GetTextureScale(from));
                material.SetTextureOffset(to,source.GetTextureOffset(from));
            }
            CopyMap(native,"baseColorTexture","_ElenaColor");
            CopyMap(native,sourceMap,"_ElenaRoughnessMap");
            CopyMap(donor,"_MainTex","_DonorColor");
            material.SetFloat("_ElenaRoughnessFactor",native.GetFloat("roughnessFactor"));
            material.SetFloat("_DonorSmoothness",donor.GetFloat("_Glossiness"));
            EditorUtility.SetDirty(material);
            return material;
        }

        static Mesh SaveMesh(string path,string name,Action<Mesh> write)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = !mesh;
            if (create) mesh = new Mesh();
            else mesh.Clear(false);
            mesh.name = name;
            write(mesh);
            if (create) AssetDatabase.CreateAsset(mesh,path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }
    }
}
