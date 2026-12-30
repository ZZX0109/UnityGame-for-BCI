using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Neuralife.LowerLimb.Editor
{
    // Read-only sampling of saved H02 prefabs in a dedicated Editor process.
    // Every LOD has its own topology, ankle subtree and material-point anchors.
    public static class H02LodAudit
    {
        static string Mm(float x) => (x * 1000).ToString("F6", CultureInfo.InvariantCulture);
        static string Side(int side) => side == 0 ? "L" : "R";
        static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

        sealed class BodyMesh : IDisposable
        {
            readonly SkinnedMeshRenderer renderer;
            readonly Mesh baked = new Mesh {indexFormat = IndexFormat.UInt32};
            readonly List<Vector3> vertices = new List<Vector3>();
            readonly int[][] subsets = new int[2][];
            readonly int[,] anchors = new int[2, 3];
            readonly Vector2?[,] reference = new Vector2?[2, 3];
            Matrix4x4 matrix;

            public BodyMesh(SkinnedMeshRenderer renderer)
            {
                this.renderer = renderer;
            }

            public void Bake()
            {
                renderer.BakeMesh(baked, false);
                baked.GetVertices(vertices);
                if (vertices.Count != renderer.sharedMesh.vertexCount)
                    throw new InvalidDataException("Baked vertex order unavailable for " + renderer.name);
                // This import already bakes the FBX scale. Preserve translation and rotation once.
                matrix = Matrix4x4.TRS(renderer.transform.position, renderer.transform.rotation, Vector3.one);
            }

            Vector3 Point(int k)
            {
                var p = matrix.MultiplyPoint3x4(vertices[k]);
                if (!float.IsFinite(p.sqrMagnitude))
                    throw new InvalidDataException("Non-finite " + renderer.name + " vertex " + k);
                return p;
            }

            public void Calibrate(AvatarRigAdapter rig, string role, int level, TextWriter inputs)
            {
                Bake();
                var mesh = renderer.sharedMesh;
                var weights = mesh.boneWeights;
                var bones = renderer.bones;
                if (weights.Length != vertices.Count)
                    throw new InvalidDataException("Incomplete skin weights on " + renderer.name);
                for (int s = 0; s < 2; ++s)
                {
                    var leg = rig.Leg(s);
                    var along = Vector3.ProjectOnPlane(leg.toe.position - leg.ankle.position, Vector3.up);
                    if (along.sqrMagnitude < 1e-8f)
                        throw new InvalidDataException("No forward foot axis for " + renderer.name);
                    along.Normalize();
                    var foot = Enumerable.Range(0, weights.Length)
                        .Where(i => weights[i].weight0 > 0 && bones[weights[i].boneIndex0].IsChildOf(leg.ankle))
                        .OrderBy(i => Point(i).y).ToArray();
                    if (foot.Length < 3)
                        throw new InvalidDataException("Missing ankle weights for " + renderer.name + Side(s));
                    float Length(int i) => Vector3.Dot(Point(i), along);
                    float first = foot.Min(Length), last = foot.Max(Length);
                    if (last - first < .01f)
                        throw new InvalidDataException("Invalid standing foot extent for " + renderer.name);
                    subsets[s] = foot;
                    anchors[s, 0] = foot[0];
                    anchors[s, 1] = foot.First(k => Length(k) <= Mathf.Lerp(first, last, .30f));
                    anchors[s, 2] = foot.First(k => Length(k) >= Mathf.Lerp(first, last, .60f));
                    string prefab = H02Build.Prefab(role);
                    string source = AssetDatabase.GetAssetPath(mesh);
                    inputs.WriteLine($"{role},{level},{Side(s)},{Quote(prefab)},{AssetDatabase.GetAssetDependencyHash(prefab)}," +
                        $"{Quote(source)},{AssetDatabase.GetAssetDependencyHash(source)},{Quote(renderer.name)}," +
                        $"{mesh.vertexCount},{mesh.triangles.Length / 3},{foot.Length},{anchors[s, 0]},{anchors[s, 1]},{anchors[s, 2]},{Application.unityVersion}");
                }
            }

            public float Floor(int side)
            {
                float floor = float.PositiveInfinity;
                foreach (int k in subsets[side]) floor = Mathf.Min(floor, Point(k).y);
                return floor;
            }

            public void BeginTrial() => Array.Clear(reference, 0, reference.Length);

            public float Drift(int side, int j, bool support, float travel)
            {
                if (!support)
                {
                    reference[side, j] = null;
                    return 0;
                }
                var p = Point(anchors[side, j]);
                var xz = new Vector2(p.x, p.z + travel);
                reference[side, j] ??= xz;
                return Vector2.Distance(reference[side, j].Value, xz);
            }

            public void Dispose() => Object.DestroyImmediate(baked);
        }

        sealed class Trial
        {
            int count, locked;
            float minimum = float.PositiveInfinity, supportMinimum = float.PositiveInfinity;
            float gap, delta, lockedDelta, worst, heelWorst, toeWorst;

            public void Record(TextWriter rows, string prefix, int frame, int side, BodyMesh body,
                bool support, float travel, float baseline)
            {
                float y = body.Floor(side);
                float diff = y - baseline;
                float slip = body.Drift(side, 0, support, travel);
                float heel = body.Drift(side, 1, support, travel);
                float toe = body.Drift(side, 2, support, travel);
                ++count;
                minimum = Mathf.Min(minimum, y);
                delta = Mathf.Max(delta, Mathf.Abs(diff));
                if (support)
                {
                    ++locked;
                    supportMinimum = Mathf.Min(supportMinimum, y);
                    gap = Mathf.Max(gap, y);
                    lockedDelta = Mathf.Max(lockedDelta, Mathf.Abs(diff));
                    heelWorst = Mathf.Max(heelWorst, heel);
                    toeWorst = Mathf.Max(toeWorst, toe);
                    worst = Mathf.Max(worst, Mathf.Max(slip, Mathf.Max(heel, toe)));
                }
                var drift = support ? $"{Mm(slip)},{Mm(heel)},{Mm(toe)}" : ",,";
                rows.WriteLine($"{prefix},{frame},{Side(side)},{support},{Mm(y)},{Mm(baseline)},{Mm(diff)},{drift}");
            }

            public void Summary(TextWriter summary, string prefix)
            {
                if (count != 10 || locked == 0)
                    throw new InvalidDataException("Incomplete trial " + prefix);
                bool floorOk = supportMinimum >= -.002f;
                bool driftOk = worst <= .005f;
                summary.WriteLine($"{prefix},{count},{locked},{Mm(minimum)},{Mm(supportMinimum)},{Mm(gap)}," +
                    $"{Mm(delta)},{Mm(lockedDelta)},{Mm(worst)},{Mm(heelWorst)},{Mm(toeWorst)},{floorOk},{driftOk}");
                if (!floorOk || !driftOk)
                    Debug.LogWarning($"[H02 LOD] {prefix} minLocked_mm={Mm(supportMinimum)} maxSlip_mm={Mm(worst)}");
            }
        }

        static void Sample(string role, TextWriter rows, TextWriter summary, TextWriter inputs)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(H02Build.Prefab(role));
            if (!prefab) throw new FileNotFoundException("Missing H02 prefab " + role);
            var go = Object.Instantiate(prefab);
            var bodies = new BodyMesh[3];
            try
            {
                var rig = go.GetComponent<AvatarRigAdapter>();
                rig.Initialize();
                rig.ApplyTrial(0, 0);
                var levels = rig.detail.GetLODs();
                if (levels.Length != bodies.Length) throw new InvalidDataException("Expected three LODs");
                for (int i = 0; i < bodies.Length; ++i)
                {
                    rig.detail.ForceLOD(i);
                    var mesh = levels[i].renderers.OfType<SkinnedMeshRenderer>().Single(r =>
                        r && r.name.Equals("Body_LOD" + i, StringComparison.OrdinalIgnoreCase));
                    if (!mesh.sharedMesh || (i == 0 && mesh != rig.skin.surface))
                        throw new InvalidDataException("Inconsistent H02 body selection");
                    bodies[i] = new BodyMesh(mesh);
                    bodies[i].Calibrate(rig, role, i, inputs);
                }
                for (int t = 0; t < H02Motion.Count; ++t)
                {
                    string trial = H02Motion.Name(t);
                    var records = new[] {new Trial(), new Trial(), new Trial()};
                    foreach (var body in bodies) body.BeginTrial();
                    for (int f = 0; f <= 60; f += 15)
                    {
                        var command = H02Motion.Sample(t, f / 60f);
                        rig.ApplyTrial(t, f / 60f);
                        if (!rig.InputValid) throw new InvalidDataException("Invalid H02 pose " + trial);
                        var baseline = new float[2];
                        for (int i = 0; i < bodies.Length; ++i)
                        {
                            rig.detail.ForceLOD(i);
                            var body = bodies[i];
                            body.Bake();
                            for (int s = 0; s < 2; ++s)
                            {
                                if (i == 0) baseline[s] = body.Floor(s);
                                records[i].Record(rows, $"{role},{i},{trial}", f, s, body,
                                    s == 0 ? command.lockLeft : command.lockRight, command.travel, baseline[s]);
                            }
                        }
                    }
                    for (int i = 0; i < bodies.Length; ++i)
                        records[i].Summary(summary, $"{role},{i},{trial}");
                }
            }
            finally
            {
                foreach (var body in bodies) body?.Dispose();
                Object.DestroyImmediate(go);
            }
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Use a separate Editor batch job");
            string output = H02Build.Output();
            if (Directory.EnumerateFileSystemEntries(output).Any())
                throw new IOException("Choose an empty output directory");
            StreamWriter Create(string name) => new StreamWriter(new FileStream(
                Path.Combine(output, name), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            using var rows = Create("lod-feet.csv");
            using var summary = Create("lod-summary.csv");
            using var inputs = Create("lod-inputs.csv");
            rows.WriteLine("body,level,trial,frame,foot,locked,bakedFloor_mm,lod0Floor_mm,deltaFromLod0_mm,standingLowSlipXZ_mm,heelSlipXZ_mm,forefootSlipXZ_mm");
            summary.WriteLine("body,level,trial,footSamples,lockedFootSamples,minAllFeet_mm,minLocked_mm,maxLockedGap_mm,maxAbsDeltaFromLod0_mm,maxAbsLockedDeltaFromLod0_mm,maxAllLandmarksSlipXZ_mm,maxHeelSlipXZ_mm,maxForefootSlipXZ_mm,lockedPenetrationWithin2mm,lockedSlipWithin5mm");
            inputs.WriteLine("body,level,foot,prefab,prefabDependencyHash,meshAsset,meshDependencyHash,renderer,vertices,triangles,footVertices,standingLowVertex,heelVertex,forefootVertex,unity");
            foreach (string role in new[] {"Female", "Male"}) Sample(role, rows, summary, inputs);
            Debug.Log("[H02 LOD] Completed baked foot samples for three levels in " + output);
        }
    }
}
