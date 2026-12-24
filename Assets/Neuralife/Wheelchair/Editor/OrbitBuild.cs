using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Neuralife.Wheelchair.Editor
{
    // Bake only the rigid chair. Submesh boundaries are split before painting.
    sealed class OrbitImporter : AssetPostprocessor
    {
        static Vector3 Abs(Vector3 p)=>new Vector3(Mathf.Abs(p.x),Mathf.Abs(p.y),Mathf.Abs(p.z));
        void OnPreprocessModel()
        {
            if (assetPath!=OrbitBuild.File) return;
            var importer=(ModelImporter)assetImporter;
            importer.importAnimation=false;
            importer.importCameras=false;
            importer.importLights=false;
            importer.isReadable=true;
            importer.materialImportMode=ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation=ModelImporterMaterialLocation.InPrefab;
        }
        void OnPostprocessModel(GameObject model)
        {
            if (assetPath!=OrbitBuild.File) return;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
            {
                var mesh=filter.sharedMesh;
                var renderer=filter.GetComponent<MeshRenderer>();
                var palette=renderer.sharedMaterials;
                var points=mesh.vertices; var normals=mesh.normals;
                var vs=new List<Vector3>(); var ns=new List<Vector3>(); var cs=new List<Color32>();
                var indices=new List<int>();
                for (int k=0;k<mesh.subMeshCount;k++)
                {
                    var color=OrbitBuild.Paint(palette[k].name);
                    var remap=new Dictionary<int,int>();
                    foreach (var vertex in mesh.GetTriangles(k))
                    {
                        if (!remap.TryGetValue(vertex,out int index))
                        {
                            remap.Add(vertex,index=vs.Count);
                            vs.Add(points[vertex]); ns.Add(normals[vertex]); cs.Add(color);
                        }
                        indices.Add(index);
                    }
                }
                if (indices.Count==0) throw new InvalidOperationException("Empty Orbit mesh: "+mesh.name);
                mesh.Clear(false); mesh.SetVertices(vs); mesh.SetNormals(ns); mesh.SetColors(cs);
                mesh.SetTriangles(indices,0);
                // FBX axis conversion leaves sub-micron offsets. Keep the contact bounds centred
                // on the original grip datum used for world-to-screen pointer calibration.
                if (filter.name=="Top" || filter.name=="Grip")
                {
                    var extent=mesh.bounds.extents;
                    mesh.bounds=new Bounds(Vector3.zero,2*(extent+Abs(mesh.bounds.center)));
                }
                renderer.sharedMaterials=new[]{palette[0]};
            }
        }
    }

    public static class OrbitBuild
    {
        const string Folder="Assets/Neuralife/Wheelchair/";
        internal const string File=Folder+"Orbit/Orbit.fbx";
        internal static Color32 Paint(string name)
        {
            string hex=name switch {
                "Rubber"=>"171e2610", "Graphite"=>"262f3c33", "Fabric"=>"38475814",
                "Pearl"=>"e2eef17a", "Ti"=>"90a4b4cc", "Lagoon"=>"12c7bc77",
                "Glass"=>"0a232fc0", "Coral"=>"ff70474a", "Pad"=>"47596d14",
                _=>throw new InvalidOperationException("Orbit palette: "+name)
            };
            ColorUtility.TryParseHtmlString("#"+hex,out Color c);
            return c;
        }
        [MenuItem("Neuralife/Wheelchair/Bind Orbit")]
        public static void Bind()
        {
            AssetDatabase.ImportAsset(File,ImportAssetOptions.ForceUpdate);
            const string path=Folder+"Orbit/Orbit.mat";
            var paint=AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!paint)
            {
                paint=new Material(Shader.Find("Neuralife/Orbit"));
                AssetDatabase.CreateAsset(paint,path);
            }
            var go=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(File));
            go.name="Orbit";
            go.transform.localRotation=Quaternion.Euler(0,180,0)*go.transform.localRotation;
            var nodes=go.GetComponentsInChildren<Transform>().ToDictionary(t=>t.name);
            var renderers=go.GetComponentsInChildren<MeshRenderer>();
            foreach(var mr in renderers)
            {
                mr.sharedMaterials=new[]{paint}; mr.shadowCastingMode=ShadowCastingMode.Off;
                mr.receiveShadows=false; mr.lightProbeUsage=LightProbeUsage.Off;
                mr.reflectionProbeUsage=ReflectionProbeUsage.Off;
            }
            var levels=go.AddComponent<LODGroup>();
            bool Common(Renderer mr)=>mr.name=="Grip"||mr.name=="Stem"||mr.name=="Top";
            Renderer[] Set(bool far)=>renderers.Where(m=>Common(m)||m.name.StartsWith("Far_")==far).ToArray();
            levels.SetLODs(new[]{new LOD(.29f,Set(false)),new LOD(.001f,Set(true))});
            levels.RecalculateBounds();
            var rig=go.AddComponent<OrbitRig>();
            Transform[] Parts(string prefix,params string[] ids)=>ids.Select(id=>nodes[prefix+id]).ToArray();
            rig.swivels=Parts("Swivel_","FL","FR","RL","RR");
            rig.rollers=Parts("Roll_","FL","FR","RL","RR");
            rig.drives=Parts("DriveWheel_","L","R"); rig.hinges=Parts("Hinge_","L","R");
            rig.wrists=Parts("Wrist_","L","R"); rig.soles=Parts("Sole_","L","R");
            rig.seat=nodes["SeatAnchor"]; rig.pelvis=nodes["PelvisAnchor"]; rig.eye=nodes["EyeAnchor"];
            rig.controller=nodes["ControllerAnchor"]; rig.handle=nodes["JoystickHandle"];rig.grip=nodes["Grip"];
            foreach (var t in rig.swivels.Concat(rig.drives).Concat(new[]{rig.handle,rig.seat,rig.eye}))
                Debug.Log("[Orbit] "+t.name+" "+t.position.ToString("F4"));
            foreach (bool far in new[]{false,true})
                Debug.Log($"[Orbit] far={far} renderers={Set(far).Length} triangles={Set(far).Sum(m=>(int)m.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0)/3)}");
            var grip=nodes["Grip"].GetComponent<Renderer>();
            var top=nodes["Top"].GetComponent<Renderer>();
            if (grip.bounds.center!=rig.grip.position || top.bounds.center!=top.transform.position)
                throw new InvalidOperationException("Off-centre contact datum");
            PrefabUtility.SaveAsPrefabAsset(go,Folder+"Resources/Orbit.prefab");
            Object.DestroyImmediate(go); AssetDatabase.SaveAssets();
        }
    }
}
