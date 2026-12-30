using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Neuralife.LowerLimb.Editor
{
    // Explicit, project-local import. No global AssetPostprocessor and no mutation
    // of the LL01 source prefabs, original scene or EditorBuildSettings.
    public static class H02Build
    {
        public const string Root="Assets/LL01H02";
        public const string Studio=Root+"/H02Studio.unity";
        static readonly string[] Roles={"Female","Male"};
        static readonly Dictionary<string,Material> materials=new Dictionary<string,Material>();
        static readonly Dictionary<string,string> textures=new Dictionary<string,string>();
        static readonly HashSet<string> imported=new HashSet<string>();
        internal static string Prefab(string role)=>Root+"/Prefabs/"+role+".prefab";

        static string Normalized(string s)=>Regex.Replace(s.ToLowerInvariant(),"[^a-z0-9]","");
        static string MaterialName(Material m)=>Regex.Replace(m.name,@"\.\d{3}$","");

        static void CollectTextures()
        {
            materials.Clear(); textures.Clear(); imported.Clear();
            if(!AssetDatabase.IsValidFolder(Root+"/Textures"))return;
            foreach(string guid in AssetDatabase.FindAssets("t:Texture2D",new[]{Root+"/Textures"}))
            {
                string path=AssetDatabase.GUIDToAssetPath(guid);
                string key=Normalized(Path.GetFileNameWithoutExtension(path));
                if(textures.ContainsKey(key))throw new InvalidDataException("Duplicate H02 texture "+path);
                textures.Add(key,path);
            }
        }

        static Texture2D ReadTexture(string role,string material,string kind,params string[] tags)
        {
            string shortName=Regex.Replace(material,"^"+role,"",RegexOptions.IgnoreCase);
            foreach(string label in new[]{role+shortName,shortName})
            foreach(string tag in tags)
            {
                if(!textures.TryGetValue(Normalized(label+tag),out var path))continue;
                if(imported.Add(path))
                {
                    var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                    importer.textureType=kind=="Normal"?TextureImporterType.NormalMap:TextureImporterType.Default;
                    importer.sRGBTexture=kind=="Color";
                    importer.maxTextureSize=2048;
                    importer.mipmapEnabled=true;
                    importer.isReadable=false;
                    importer.anisoLevel=2;
                    bool cards=Normalized(shortName).Contains("hair");
                    importer.alphaIsTransparency=cards && kind=="Color";
                    if(cards && kind=="Color")
                    {
                        importer.mipMapsPreserveCoverage=true;
                        importer.alphaTestReferenceValue=.43f;
                    }
                    var android=importer.GetPlatformTextureSettings("Android");
                    android.name="Android"; android.overridden=true;
                    android.maxTextureSize=2048; android.format=TextureImporterFormat.ASTC_6x6;
                    importer.SetPlatformTextureSettings(android);
                    importer.SaveAndReimport();
                }
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            return null;
        }

        static Color32 Fallback(string role,string id)
        {
            if(id.Contains("hair") || id.Contains("brow") || id.Contains("lash"))return new Color32(57,39,31,255);
            if(id.Contains("short") || id.Contains("pant"))return new Color32(38,53,69,255);
            if(id.Contains("shirt") || id.Contains("top") || id.Contains("jersey"))return role=="Female"?
                new Color32(33,115,117,255):new Color32(46,82,125,255);
            if(id.Contains("iris"))return new Color32(86,60,40,255);
            if(id.Contains("pupil"))return new Color32(23,20,19,255);
            if(id.Contains("eye") || id.Contains("sclera") || id.Contains("teeth"))return new Color32(222,215,202,255);
            if(id.Contains("lip") || id.Contains("mouth"))return new Color32(152,76,75,255);
            return new Color32(214,163,134,255);
        }

        static Material Surface(string role,Material source)
        {
            if(!source)throw new InvalidDataException(role+" has an empty FBX material slot");
            string label=MaterialName(source);
            string id=Normalized(label);
            string key=role+"/"+id;
            if(materials.TryGetValue(key,out var old))return old;
            string path=Root+"/Materials/"+role+"_"+id+".mat";
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(Root+"/Shaders/H02Surface.shader");
            if(!shader || ShaderUtil.ShaderHasError(shader))throw new InvalidDataException("Invalid H02 surface shader");
            var m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!m){m=new Material(shader);AssetDatabase.CreateAsset(m,path);}
            m.shader=shader;
            bool skin=id.Contains("skin") || id.Contains("body") || id.Contains("face");
            bool cards=id.Contains("hair") || id.Contains("lash");
            bool eyes=id.Contains("eye") || id.Contains("cornea");
            var color=ReadTexture(role,label,"Color","BaseColor","Albedo","Color","Diffuse");
            var normal=ReadTexture(role,label,"Normal","Normal","NormalGL","NormalMap");
            var rough=ReadTexture(role,label,"Scalar","Roughness","Rough");
            var ao=ReadTexture(role,label,"Scalar","AO","Occlusion");
            var opacity=ReadTexture(role,label,"Scalar","Alpha","Opacity");
            void Feature(string keyword,bool enabled)
            {
                if(enabled)m.EnableKeyword(keyword);else m.DisableKeyword(keyword);
            }
            Color diffuse=source.HasProperty("_Color")?source.color:Fallback(role,id);
            diffuse.a=1;
            m.SetColor("_Color",color?Color.white:diffuse);
            m.SetTexture("_MainTex",color);
            m.SetTexture("_BumpMap",normal); m.SetFloat("_BumpScale",skin?.68f:1);
            m.SetTexture("_RoughnessMap",rough);
            m.SetFloat("_Roughness",rough?(cards?1.12f:1f):skin?.55f:eyes?.24f:cards?.66f:.71f);
            m.SetFloat("_HairSpecular",cards?.40f:1f);
            m.SetTexture("_OcclusionMap",ao);m.SetFloat("_OcclusionStrength",.78f);
            m.SetFloat("_Scatter",skin?.068f:0);
            m.SetTexture("_OpacityMap",opacity);
            m.SetFloat("_Cutoff",.43f);
            bool twoSided=cards || id.Contains("short") || id.Contains("shirt") || id.Contains("trim") || id.Contains("seam");
            m.SetFloat("_Cull",twoSided?(float)CullMode.Off:(float)CullMode.Back);
            m.renderQueue=cards?(int)RenderQueue.AlphaTest:-1;
            m.SetOverrideTag("RenderType",cards?"TransparentCutout":"Opaque");
            Feature("H02_CUTOUT",cards); Feature("H02_NORMAL",normal);
            Feature("H02_ROUGHNESS",rough); Feature("H02_AO",ao);
            EditorUtility.SetDirty(m);
            materials[key]=m;
            Debug.Log($"[H02 material] {key} base={color} normal={normal} rough={rough} AO={ao} opacity={opacity}");
            return m;
        }

        static GameObject Import(string role)
        {
            string path=Root+"/Models/"+role+".fbx";
            var importer=AssetImporter.GetAtPath(path) as ModelImporter;
            if(!importer)throw new FileNotFoundException("Missing H02 FBX",path);
            importer.animationType=ModelImporterAnimationType.Generic;
            importer.avatarSetup=ModelImporterAvatarSetup.NoAvatar;
            importer.importAnimation=false;
            importer.optimizeGameObjects=false;
            importer.importCameras=importer.importLights=false;
            importer.importBlendShapes=true;
            importer.importNormals=ModelImporterNormals.Import;
            importer.importTangents=ModelImporterTangents.CalculateMikk;
            importer.skinWeights=ModelImporterSkinWeights.Standard;
            importer.materialImportMode=ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation=ModelImporterMaterialLocation.InPrefab;
            importer.materialName=ModelImporterMaterialName.BasedOnMaterialName;
            importer.meshCompression=ModelImporterMeshCompression.Off;
            importer.isReadable=true;
            importer.SaveAndReimport();
            var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if(!asset)throw new InvalidDataException(path);
            return Object.Instantiate(asset);
        }

        static int Level(Renderer r)
        {
            var current=r.transform;
            while(current)
            {
                var match=Regex.Match(current.name,@"(?:^|[_. -])LOD([0-2])(?:$|[_. -])",RegexOptions.IgnoreCase);
                if(match.Success)return int.Parse(match.Groups[1].Value);
                current=current.parent;
            }
            throw new InvalidDataException("Every render mesh must declare LOD0, LOD1 or LOD2. Missing on "+r.name);
        }

        static AvatarRigAdapter MakePrefab(string role)
        {
            var root=new GameObject("H02 "+role);
            try
            {
                var model=Import(role);
                model.name=role+" source";
                model.transform.SetParent(root.transform,false);
                foreach(var group in model.GetComponentsInChildren<LODGroup>(true))Object.DestroyImmediate(group);
                foreach(var animator in model.GetComponentsInChildren<Animator>(true))Object.DestroyImmediate(animator);
                var transforms=model.GetComponentsInChildren<Transform>(true);
                Transform Bone(params string[] options)
                {
                    foreach(string option in options)
                    {
                        var candidates=transforms.Where(t=>Normalized(t.name.Split(':').Last())==Normalized(option)).ToArray();
                        if(candidates.Length==1)return candidates[0];
                        if(candidates.Length>1)throw new InvalidDataException("Ambiguous H02 bone "+option);
                    }
                    throw new InvalidDataException("Missing H02 bone "+string.Join(" or ",options));
                }
                LegBinding Leg(string side)=>new LegBinding(Bone("thigh"+side),Bone("shin"+side,"calf"+side),
                    Bone("foot"+side),Bone("toe"+side,"ball"+side));
                H02Arm Arm(string side)=>new H02Arm {
                    shoulder=Bone("upperarm"+side),elbow=Bone("forearm"+side,"lowerarm"+side),wrist=Bone("hand"+side)};
                var skin=model.AddComponent<HumanSkin>();
                skin.pelvis=Bone("pelvis","hips");skin.spine=Bone("spine","spine01");
                skin.head=Bone("head");
                skin.left=Leg("L");skin.right=Leg("R");
                var rig=root.AddComponent<AvatarRigAdapter>();
                rig.skin=skin;
                rig.leftArm=Arm("L"); rig.rightArm=Arm("R");
                skin.leftWrist=rig.leftArm.wrist;skin.rightWrist=rig.rightArm.wrist;
                // Convert the imported FBX forward convention once at the model root.
                Vector3 lateral=skin.right.hip.position-skin.left.hip.position;
                Vector3 forward=Vector3.Cross(lateral.normalized,Vector3.up);
                Vector3 toe=(skin.left.toe.position-skin.left.ankle.position)+(skin.right.toe.position-skin.right.ankle.position);
                if(forward.sqrMagnitude<.5f || Vector3.Dot(forward,toe)<=0)
                    throw new InvalidDataException(role+" inconsistent left/right labels and forefoot direction");
                model.transform.rotation=Quaternion.Inverse(Quaternion.LookRotation(forward))*model.transform.rotation;
                model.transform.localPosition-=Vector3.ProjectOnPlane(
                    (skin.right.ankle.position+skin.left.ankle.position)*.5f,Vector3.up);

                var renderers=model.GetComponentsInChildren<Renderer>(true);
                var levels=new LOD[3];
                for(int i=0;i<3;i++)
                {
                    var group=renderers.Where(r=>Level(r)==i).ToArray();
                    if(group.Length==0)throw new InvalidDataException(role+" missing LOD"+i);
                    foreach(var r in group)
                    {
                        r.enabled=true;
                        r.sharedMaterials=r.sharedMaterials.Select(m=>Surface(role,m)).ToArray();
                        if(r is SkinnedMeshRenderer sm)
                        {
                            sm.quality=SkinQuality.Bone4;
                            sm.updateWhenOffscreen=false;
                            // Some Blender exporters bake newly added shape sliders
                            // at 100%. Keep every delta, but start in neutral rest.
                            int reset=0;
                            for(int k=0;k<sm.sharedMesh.blendShapeCount;k++)
                            {
                                if(Mathf.Abs(sm.GetBlendShapeWeight(k))>.0001f)reset++;
                                sm.SetBlendShapeWeight(k,0);
                            }
                            if(reset>0)Debug.LogWarning($"[H02 import] {role} {sm.name}: reset {reset} non-neutral FBX shape defaults");
                            if(!sm.rootBone || sm.bones.Any(b=>!b))
                                throw new InvalidDataException("Unbound skinned mesh "+sm.name);
                            var bounds=sm.localBounds;
                            float unit=Mathf.Max(.0001f,sm.rootBone.lossyScale.magnitude/Mathf.Sqrt(3));
                            bounds.Expand(2.1f/unit);
                            sm.localBounds=bounds;
                        }
                    }
                    var body=group.OfType<SkinnedMeshRenderer>().Single(r=>Normalized(r.name).Contains("body"));
                    if(i==0)
                    {
                        skin.surface=body;
                        skin.eyes=group.OfType<SkinnedMeshRenderer>().FirstOrDefault(r=>Normalized(r.name).Contains("eye"));
                    }
                    levels[i]=new LOD(i==0?.46f:i==1?.21f:.018f,group);
                }
                rig.detail=root.AddComponent<LODGroup>();
                rig.detail.SetLODs(levels);
                rig.detail.localReferencePoint=new Vector3(0,.87f,0);
                rig.detail.size=1.9f;
                rig.detail.fadeMode=LODFadeMode.None;
                string legacy="Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/Models/";
                skin.graphite=AssetDatabase.LoadAssetAtPath<Material>(legacy+"Graphite.mat");
                skin.matte=AssetDatabase.LoadAssetAtPath<Material>(legacy+"Porcelain.mat");
                var saved=PrefabUtility.SaveAsPrefabAsset(root,Prefab(role),out bool ok);
                if(!ok || !saved)throw new InvalidDataException("Failed to save "+Prefab(role));
                return saved.GetComponent<AvatarRigAdapter>();
            }
            finally{Object.DestroyImmediate(root);}
        }

        [MenuItem("Neuralife/LL01/H02/Rebuild prefabs and studio")]
        public static void BuildAssets()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Leave play mode first");
            if(!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            foreach(string name in new[]{"Prefabs","Materials"})
                if(!AssetDatabase.IsValidFolder(Root+"/"+name))AssetDatabase.CreateFolder(Root,name);
            CollectTextures();
            var prefabs=Roles.Select(MakePrefab).ToArray();
            AssetDatabase.SaveAssets();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var camera=new GameObject("H02 Studio Camera").AddComponent<Camera>();
            camera.tag="MainCamera";
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.orthographic=true; camera.orthographicSize=1.08f;
            camera.nearClipPlane=.025f;camera.farClipPlane=40;
            camera.transform.SetPositionAndRotation(new Vector3(0,1.2f,3.1f),Quaternion.Euler(5,180,0));
            var studio=camera.gameObject.AddComponent<H02Studio>();
            studio.prefabs=prefabs;
            Light AddLight(string name,float pitch,float yaw)
            {
                var light=new GameObject(name).AddComponent<Light>();
                light.type=LightType.Directional;
                light.shadows=LightShadows.None;
                light.transform.rotation=Quaternion.Euler(pitch,yaw,0);
                return light;
            }
            studio.key=AddLight("Large key",44,145);
            studio.fill=AddLight("Cool fill",22,230);
            studio.rim=AddLight("Contour",36,-26);
            if(!EditorSceneManager.SaveScene(scene,Studio))throw new IOException("H02 studio save failed");
            AssetDatabase.SaveAssets();
            Debug.Log("[H02] Two prefabs and studio saved");
        }

        [MenuItem("Neuralife/LL01/H02/Open studio")]
        public static void OpenStudio()
        {
            if(!EditorApplication.isPlayingOrWillChangePlaymode &&
                EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(Studio);
        }

        internal static string Output()
        {
            var args=Environment.GetCommandLineArgs();
            int n=Array.IndexOf(args,"-h02Output");
            if(n<0 || n+1>=args.Length || !Path.IsPathRooted(args[n+1]))
                throw new ArgumentException("Supply an absolute -h02Output folder");
            string folder=Path.GetFullPath(args[n+1]);
            Directory.CreateDirectory(folder);
            return folder;
        }

        public static void BuildAndAudit()
        {
            BuildAssets();
            Audit();
        }

        public static void Audit()=>H02MeshAudit.Write(Output(),Roles);

        // Mesh snapshots for independent topology and cloth-intersection checks.
        // Little endian: int32 vertices, int32 triangles, float3[] metres, int3[] indices.
        public static void ExportSurface()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use a dedicated batch process");
            string output=Output();
            if(Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Choose an empty H02 surface folder");
            foreach(var role in Roles)
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Prefab(role));
                var go=Object.Instantiate(prefab);
                var baked=new Mesh{indexFormat=IndexFormat.UInt32};
                try
                {
                    var rig=go.GetComponent<AvatarRigAdapter>();
                    rig.Initialize();
                    rig.detail.ForceLOD(0);
                    var parts=rig.detail.GetLODs()[0].renderers.OfType<SkinnedMeshRenderer>().ToArray();
                    for(int trial=0;trial<H02Motion.Count;trial++)
                    for(int f=0;f<=60;f+=15)
                    {
                        rig.ApplyTrial(trial,f/60f);
                        foreach(var part in parts)
                        {
                            string meshName=part.name.Split('_')[0];
                            part.BakeMesh(baked,false);
                            var basis=Matrix4x4.TRS(part.transform.position,part.transform.rotation,Vector3.one);
                            var verts=baked.vertices;
                            var tri=baked.triangles;
                            string target=Path.Combine(output,$"{role}.{trial}.{f}.{meshName}.bin");
                            using var w=new BinaryWriter(new FileStream(target,FileMode.CreateNew,FileAccess.Write));
                            w.Write(verts.Length);w.Write(tri.Length/3);
                            foreach(var v in verts)
                            {
                                Vector3 p=basis.MultiplyPoint3x4(v);
                                w.Write(p.x);w.Write(p.y);w.Write(p.z);
                            }
                            foreach(var i in tri)w.Write(i);
                        }
                    }
                }
                finally{Object.DestroyImmediate(baked);Object.DestroyImmediate(go);}
            }
            Debug.Log("[H02] Sampled baked LOD0 surfaces "+output);
        }

        public static void Windows()
        {
            string path=Path.Combine(Output(),"Windows","LL01-H02.exe");
            if(File.Exists(path))throw new IOException("Choose a fresh output directory");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{
                target=BuildTarget.StandaloneWindows64,scenes=new[]{Studio},locationPathName=path});
            if(report.summary.result!=BuildResult.Succeeded)throw new IOException("H02 build failed");
        }
    }
}
