using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Neuralife.LowerLimb.Editor
{
    // Offline cameras only. All deformations are evaluated by AvatarRigAdapter,
    // including FK/IK, corrective weights, and the original skin deformation.
    public static class H02Film
    {
        const int Half=640,Height=720,Fps=15,PerShot=30;
        const string Original="Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/Models/";
        static readonly string[] LightNames={"neutral","bright","environment"};
        static readonly string[] Titles={
            "自然站立","坐姿","坐站转换","单腿抬起","髋屈伸","髋外展与内收","髋内外旋",
            "膝屈伸","踝背屈与跖屈","足部内外翻","深蹲","步行","双腿交叉","膝关节限位"
        };

        enum Focus { Body,Seated,Face,Hand,Hip,Knee,Foot }
        struct Shot
        {
            public string label;
            public int trial;
            public float phase,yaw,pitch;
            public Focus focus;
            public Shot(string label,int trial,float phase,float yaw,float pitch=5,Focus focus=Focus.Body)
            {
                this.label=label;this.trial=trial;this.phase=phase;
                this.yaw=yaw;this.pitch=pitch;this.focus=focus;
            }
        }

        static readonly Shot[] Views={
            new Shot("01-front",0,0,0),new Shot("02-back",0,0,180),
            new Shot("03-left",0,0,-90),new Shot("04-right",0,0,90),
            new Shot("05-quarter",0,0,-45),
            new Shot("06-face",0,0,-12,1,Focus.Face),
            new Shot("07-hand",0,0,-72,10,Focus.Hand),
            new Shot("08-hip",4,.5f,-68,6,Focus.Hip),
            new Shot("09-knee",7,.5f,-76,6,Focus.Knee),
            new Shot("10-ankle",8,.5f,-76,10,Focus.Foot),
            new Shot("11-squat",10,.5f,-55,7),
            new Shot("12-seated",1,0,-66,7,Focus.Seated),
            new Shot("13-walk",11,.1f,-52)
        };

        static Shot Motion(int n,int frame)
        {
            float t=frame/(PerShot-1f);
            float ease=Mathf.SmoothStep(0,1,t);
            var s=new Shot(H02Motion.Name(n),n,t,-28);
            switch(n)
            {
                case 0: s.yaw=10-34*ease;break;
                case 1: s.yaw=-49-29*ease;s.focus=Focus.Seated;break;
                case 2: s.yaw=-72;break;
                case 3: s.yaw=-35;break;
                case 4: s.yaw=-76;s.focus=Focus.Hip;break;
                case 5: s.yaw=-8;break;
                case 6: s.yaw=-36;s.pitch=18;s.focus=Focus.Hip;break;
                case 7: s.yaw=-84;s.focus=Focus.Knee;break;
                case 8: s.yaw=-86;s.focus=Focus.Foot;s.pitch=9;break;
                case 9: s.yaw=-19;s.focus=Focus.Foot;s.pitch=16;break;
                case 10: s.yaw=-47;break;
                case 11: s.yaw=-58;s.phase=(frame%Fps)/(float)Fps;break;
                case 12: s.yaw=-12;break;
                case 13: s.yaw=-74;s.focus=Focus.Knee;break;
            }
            return s;
        }

        // Separate in-memory render meshes avoid depending on an editor animation
        // update between camera.Render calls. The FBX and prefab stay untouched.
        sealed class BakedPart
        {
            readonly SkinnedMeshRenderer source;
            readonly Transform copy;
            public readonly Mesh mesh=new Mesh();
            public BakedPart(SkinnedMeshRenderer renderer,Transform holder)
            {
                source=renderer;
                copy=new GameObject(renderer.name+" · pose",typeof(MeshFilter),typeof(MeshRenderer)).transform;
                copy.SetParent(holder,false);
                mesh.indexFormat=renderer.sharedMesh.indexFormat;
                copy.GetComponent<MeshFilter>().sharedMesh=mesh;
                var draw=copy.GetComponent<MeshRenderer>();
                draw.sharedMaterials=renderer.sharedMaterials;
                draw.shadowCastingMode=ShadowCastingMode.On;
                draw.receiveShadows=true;
                source.forceRenderingOff=true;
            }

            public void Refresh()
            {
                source.BakeMesh(mesh,false);
                // Baking already incorporates the imported armature's unit scale.
                copy.SetPositionAndRotation(source.transform.position,source.transform.rotation);
                mesh.RecalculateBounds();
            }
        }

        sealed class Actor
        {
            public readonly AvatarRigAdapter rig;
            public readonly GameObject visible;
            public readonly List<BakedPart> parts=new List<BakedPart>();
            public readonly Vector3 origin;
            readonly Renderer[] fixedParts;
            public Actor(bool male,bool original)
            {
                origin=new Vector3(male?8:-8,0,0);
                string path=original?Original+(male?"Atlas":"Iris")+".prefab":H02Build.Prefab(male?"Male":"Female");
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if(!prefab)throw new FileNotFoundException("Build both H02 prefabs before filming",path);
                var instance=Object.Instantiate(prefab);
                if(original)
                {
                    var wrapper=new GameObject(male?"Atlas reference":"Iris reference");
                    instance.transform.SetParent(wrapper.transform,false);
                    rig=wrapper.AddComponent<AvatarRigAdapter>();
                    rig.skin=instance.GetComponent<HumanSkin>();
                    var bones=instance.GetComponentsInChildren<Transform>(true);
                    H02Arm Arm(string suffix)=>new H02Arm{
                        shoulder=bones.Single(v=>v.name=="upperarm_"+suffix),
                        elbow=bones.Single(v=>v.name=="lowerarm_"+suffix),
                        wrist=bones.Single(v=>v.name=="hand_"+suffix)
                    };
                    rig.leftArm=Arm("l");rig.rightArm=Arm("r");
                }
                else rig=instance.GetComponent<AvatarRigAdapter>();
                if(!rig)throw new InvalidDataException("Missing rig on "+path);
                rig.transform.position=origin;
                rig.Initialize();
                if(rig.detail)rig.detail.ForceLOD(0);
                visible=new GameObject("LOD0 evaluated meshes");
                var selected=rig.detail?rig.detail.GetLODs()[0].renderers:instance.GetComponentsInChildren<Renderer>(true);
                var selectedSet=new HashSet<Renderer>(selected);
                foreach(var r in instance.GetComponentsInChildren<Renderer>(true))
                    if(!selectedSet.Contains(r))r.forceRenderingOff=true;
                foreach(var r in selected.OfType<SkinnedMeshRenderer>())parts.Add(new BakedPart(r,visible.transform));
                fixedParts=selected.Where(r=>!(r is SkinnedMeshRenderer)).ToArray();
                if(parts.Count==0)throw new InvalidDataException("No skinned renderers on "+path);
            }

            public void Pose(Shot s)
            {
                rig.ApplyTrial(s.trial,s.phase);
                if(!rig.InputValid)throw new InvalidDataException("Invalid pose "+s.label);
                foreach(var piece in parts)piece.Refresh();
            }
            public void Show(bool value)
            {
                visible.SetActive(value);
                foreach(var item in fixedParts)item.forceRenderingOff=!value;
            }
            public Vector3 Center(Focus focus)
            {
                var leg=rig.Leg(0);
                switch(focus)
                {
                    case Focus.Face:return rig.skin.head.position+new Vector3(0,.066f,.025f);
                    case Focus.Hand:return rig.leftArm.wrist.position+new Vector3(-.012f,-.071f,.012f);
                    case Focus.Hip:return leg.hip.position+new Vector3(0,-.115f,.065f);
                    case Focus.Knee:return leg.knee.position;
                    case Focus.Foot:return Vector3.Lerp(leg.ankle.position,leg.toe.position,.55f);
                    case Focus.Seated:return origin+new Vector3(0,.685f,-.135f);
                    default:return origin+new Vector3(0,.91f,-.035f);
                }
            }
            public void Clear()
            {
                foreach(var part in parts)Object.DestroyImmediate(part.mesh);
                Object.DestroyImmediate(visible);
                Object.DestroyImmediate(rig.gameObject);
            }
        }

        sealed class Stage : IDisposable
        {
            readonly Camera camera;
            readonly Light key,fill,rim;
            readonly RenderTexture large,small;
            readonly Texture2D buffer;
            readonly Mesh cove;
            readonly MeshRenderer cyclorama;
            readonly Material paper;
            readonly Actor[] current,baseline;
            readonly ShadowQuality shadows=QualitySettings.shadows;
            readonly int cascades=QualitySettings.shadowCascades;
            readonly float distance=QualitySettings.shadowDistance;
            readonly int pixels=QualitySettings.pixelLightCount;
            readonly RenderTexture previous=RenderTexture.active;

            public Stage(bool compare)
            {
                if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)
                    throw new InvalidOperationException("Run a graphics-enabled batch worker without -nographics");
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                camera=new GameObject("H02 motion camera").AddComponent<Camera>();
                camera.enabled=false;
                camera.orthographic=true;camera.nearClipPlane=.02f;camera.farClipPlane=8.5f;
                camera.stereoTargetEye=StereoTargetEyeMask.None;
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.renderingPath=RenderingPath.Forward;
                camera.backgroundColor=new Color32(211,219,223,255);
                camera.allowHDR=false;camera.allowMSAA=true;camera.useOcclusionCulling=false;
                QualitySettings.shadows=ShadowQuality.All;
                QualitySettings.shadowCascades=1;
                QualitySettings.shadowDistance=8.5f;
                QualitySettings.pixelLightCount=Mathf.Max(3,pixels);
                RenderSettings.ambientMode=AmbientMode.Trilight;
                RenderSettings.reflectionIntensity=.18f;
                RenderSettings.fog=false;
                Light Lamp(string name)
                {
                    var l=new GameObject(name).AddComponent<Light>();
                    l.type=LightType.Directional;
                    l.renderMode=LightRenderMode.ForcePixel;
                    return l;
                }
                key=Lamp("Soft key");fill=Lamp("Cool fill");rim=Lamp("Edge");
                key.shadows=LightShadows.Soft;
                key.shadowStrength=.57f;key.shadowBias=.012f;key.shadowNormalBias=.10f;
                key.shadowCustomResolution=2048;key.shadowNearPlane=.035f;
                // Roll the floor into an unbroken curved studio wall behind the subject.
                cove=new Mesh{name="Neutral curved backdrop"};
                var points=new List<Vector3>();var indices=new List<int>();
                void Edge(float y,float z)
                {
                    int n=points.Count;
                    points.Add(new Vector3(-5,y,z));points.Add(new Vector3(5,y,z));
                    if(n>0)indices.AddRange(new[]{n-2,n-1,n,n,n-1,n+1});
                }
                Edge(0,4);
                for(int i=0;i<=48;i++)
                {
                    float rad=i*Mathf.PI/96;
                    Edge(1-Mathf.Cos(rad),-1.55f-Mathf.Sin(rad));
                }
                Edge(5,-2.55f);
                cove.SetVertices(points);cove.SetTriangles(indices,0);cove.RecalculateNormals();
                var backdrop=new GameObject("Cove",typeof(MeshRenderer),typeof(MeshFilter));
                backdrop.GetComponent<MeshFilter>().sharedMesh=cove;
                cyclorama=backdrop.GetComponent<MeshRenderer>();
                paper=new Material(Shader.Find("Standard"));
                paper.SetFloat("_Glossiness",.08f);
                cyclorama.sharedMaterial=paper;cyclorama.receiveShadows=true;
                cyclorama.shadowCastingMode=ShadowCastingMode.Off;
                large=new RenderTexture(Half*2,Height*2,24,RenderTextureFormat.ARGB32)
                    {antiAliasing=4,filterMode=FilterMode.Bilinear};
                small=new RenderTexture(Half,Height,0,RenderTextureFormat.ARGB32);
                if(!large.Create()||!small.Create())throw new InvalidOperationException("Camera render targets unavailable");
                buffer=new Texture2D(Half*2,Height,TextureFormat.RGB24,false);
                camera.targetTexture=large;
                camera.aspect=Half/(float)Height;
                current=new[]{new Actor(false,false),new Actor(true,false)};
                if(compare)baseline=new[]{new Actor(false,true),new Actor(true,true)};
            }

            void LightRig(int level,float yaw)
            {
                bool medical=level==1,environment=level==2;
                // Rotate the light rig with the camera. Keep the same values on
                // both subjects, on the old model, and on the new model.
                RenderSettings.ambientSkyColor=environment?new Color32(169,190,212,255):new Color32(219,228,231,255);
                RenderSettings.ambientEquatorColor=medical?new Color32(176,184,192,255):new Color32(139,150,161,255);
                RenderSettings.ambientGroundColor=environment?new Color32(122,97,81,255):new Color32(103,101,94,255);
                key.intensity=medical?.98f:environment?.85f:.78f;
                key.color=environment?new Color32(255,218,186,255):new Color32(255,247,239,255);
                key.transform.rotation=Quaternion.Euler(environment?28:44,yaw+(environment?116:145),0);
                fill.transform.rotation=Quaternion.Euler(22,230+yaw,0);
                fill.intensity=medical?.47f:environment?.22f:.32f;
                fill.color=new Color32(200,225,255,255);
                rim.transform.rotation=Quaternion.Euler(36,-26+yaw,0);
                rim.intensity=medical?.30f:.52f;
                paper.color=medical?new Color32(207,220,223,255):environment?
                    new Color32(143,161,162,255):new Color32(175,190,195,255);
            }

            static float Radius(Focus focus)
            {
                switch(focus)
                {
                    case Focus.Face:return .225f;
                    case Focus.Hand:return .247f;
                    case Focus.Hip:return .66f;
                    case Focus.Knee:return .45f;
                    case Focus.Foot:return .32f;
                    case Focus.Seated:return .97f;
                    default:return 1.205f;
                }
            }

            public void Prepare(Shot s)
            {
                foreach(var actor in current)actor.Pose(s);
                if(baseline!=null)foreach(var actor in baseline)actor.Pose(s);
            }

            public void Write(Shot s,int light,bool original,string path,StreamWriter trace,int number)
            {
                LightRig(light,s.yaw);
                var rotation=Quaternion.Euler(s.pitch,180+s.yaw,0);
                for(int i=0;i<2;i++)
                {
                    current[i].Show(!original);
                    if(baseline!=null)baseline[i].Show(original);
                    var actor=original?baseline[i]:current[i];
                    var target=current[i].Center(s.focus);
                    if(baseline!=null)target=(target+baseline[i].Center(s.focus))*.5f;
                    cyclorama.transform.SetPositionAndRotation(actor.origin,Quaternion.Euler(0,s.yaw,0));
                    camera.orthographicSize=Radius(s.focus);
                    camera.transform.SetPositionAndRotation(target-rotation*Vector3.forward*4,rotation);
                    camera.Render();
                    Graphics.Blit(large,small);
                    RenderTexture.active=small;
                    buffer.ReadPixels(new Rect(0,0,Half,Height),i*Half,0,false);
                    RenderTexture.active=previous;
                    var a=actor.rig;
                    string side=i==0?"Female":"Male";
                    string model=original?(i==0?"Iris":"Atlas"):side;
                    string fk=a.HasFk(0)?FormattableString.Invariant($"{a.Requested(0,3):F3},{a.Actual(0,3):F3}"):",";
                    trace.WriteLine(FormattableString.Invariant($"{number},{Path.GetFileName(path)},{model},{s.label},{s.trial},{s.phase:F5},{LightNames[light]},{s.focus},{s.yaw:F2},{s.pitch:F2},{camera.orthographicSize:F4},{target.x:F5},{target.y:F5},{target.z:F5},{fk},{a.Limited(0)},{a.Measure(0,out _)*1000:F4},{a.Measure(1,out _)*1000:F4}"));
                }
                buffer.Apply(false,false);
                File.WriteAllBytes(path,buffer.EncodeToPNG());
            }

            public void Dispose()
            {
                QualitySettings.shadows=shadows;QualitySettings.shadowCascades=cascades;
                QualitySettings.shadowDistance=distance;QualitySettings.pixelLightCount=pixels;
                RenderTexture.active=previous;
                camera.targetTexture=null;
                large.Release();small.Release();
                foreach(var actor in current)actor.Clear();
                if(baseline!=null)foreach(var actor in baseline)actor.Clear();
                foreach(var item in new Object[]{large,small,buffer,cove,paper,cyclorama.gameObject,
                    camera.gameObject,key.gameObject,fill.gameObject,rim.gameObject})Object.DestroyImmediate(item);
            }
        }

        const string Header="frame,file,body,view,trial,phase,light,focus,yaw_deg,pitch_deg,orthoHalf_m,targetX_m,targetY_m,targetZ_m,kneeRequestL_deg,kneeAppliedL_deg,limitedL,soleL_mm,soleR_mm";
        static string Clock(int frame)
        {
            int h=(int)Math.Round(frame*100.0/Fps);
            return FormattableString.Invariant($"0:{h/6000:00}:{h/100%60:00}.{h%100:00}");
        }

        // ASS is a separate editable overlay. PNGs contain only the rendered scene.
        static void Captions(string folder)
        {
            using var ass=new StreamWriter(Path.Combine(folder,"motion.ass"),false,new UTF8Encoding(true));
            ass.WriteLine(@"[Script Info]
ScriptType: v4.00+
PlayResX: 1280
PlayResY: 720
ScaledBorderAndShadow: yes
WrapStyle: 2
[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Info,Microsoft YaHei UI,24,&H00F0F6F7,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,0,0,5,0,0,0,1
[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");
            void Line(int layer,int start,int end,string text)=>
                ass.WriteLine($"Dialogue: {layer},{Clock(start)},{Clock(end)},Info,,0,0,0,,{text}");
            string Box(int x,int y,int w,int h,string bgr)=>
                @"{\an7\pos("+x+","+y+@")\1c&H"+bgr+@"&\p1}m 0 0 l "+w+" 0 "+w+" "+h+" 0 "+h+@"{\p0}";
            string Label(int x,int y,int size,int align,string bgr,string text)=>
                @"{\an"+align+@"\pos("+x+","+y+@")\fs"+size+@"\1c&H"+bgr+@"&}"+text;
            const string ink="433524",white="F0F7FA",green="BBCB6C",teal="66521E",pale="E1E9DF";
            int end=H02Motion.Count*PerShot;
            Line(0,0,end,Box(0,0,1280,54,ink));
            Line(0,0,end,Box(0,681,1280,39,ink));
            Line(0,0,end,Box(639,54,2,627,pale));
            Line(0,0,end,Box(0,54,1280,4,teal));
            Line(2,0,end,Label(28,27,23,4,white,"NEURALIFE    /    LL01   H02"));
            Line(2,0,end,Label(320,700,22,5,white,"01    成年女性"));
            Line(2,0,end,Label(960,700,22,5,white,"02    成年男性"));
            Line(2,0,end,Label(640,700,18,5,green,"UNITY     ·     LOD 0"));
            for(int i=0;i<H02Motion.Count;i++)
            {
                int start=i*PerShot,stop=start+PerShot;
                Line(2,start,stop,Label(640,26,31,5,white,Titles[i]));
                Line(2,start,stop,Label(1250,27,22,6,green,$"{(i==11?"IK":"FK")}       {i+1:00}   /   14"));
            }
            for(int i=0;i<end;i++)
                Line(1,i,i+1,Box(0,54,Mathf.RoundToInt((i+1)*1280f/end),4,green));
        }

        static string Start(string name)
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("H02Film requires a dedicated Unity batch process");
            string folder=H02Build.Output();
            if(Directory.EnumerateFileSystemEntries(folder).Any())
                throw new IOException("Use a fresh empty -h02Output directory for "+name);
            return folder;
        }

        public static void Capture()=>Render(false);
        public static void Preview()=>Render(true);

        static void Render(bool preview)
        {
            string folder=Start(preview?"preview":"film");
            using var trace=new StreamWriter(Path.Combine(folder,"timeline.csv"),false,Encoding.UTF8);
            trace.WriteLine(Header);
            using var scene=new Stage(false);
            for(int i=0;i<H02Motion.Count;i++)
            {
                for(int f=0;f<PerShot;f++)
                {
                    if(preview&&f!=(i==13?29:i==11?3:15))continue;
                    int number=i*PerShot+f;
                    var s=Motion(i,f);
                    string path=Path.Combine(folder,preview?$"{i+1:00}-{s.label}.png":$"frame{number:0000}.png");
                    scene.Prepare(s);scene.Write(s,0,false,path,trace,number);
                }
                trace.Flush();
                Debug.Log($"[H02Film] {i+1:00}/14 {H02Motion.Name(i)}");
            }
            if(!preview)Captions(folder);
        }

        public static void Stills()
        {
            string folder=Start("comparison stills");
            string latest=Directory.CreateDirectory(Path.Combine(folder,"H02")).FullName;
            string old=Directory.CreateDirectory(Path.Combine(folder,"Legacy")).FullName;
            using var trace=new StreamWriter(Path.Combine(folder,"comparison.csv"),false,Encoding.UTF8);
            trace.WriteLine(Header);
            using var scene=new Stage(true);
            int index=0;
            foreach(var shot in Views)
            {
                scene.Prepare(shot);
                for(int light=0;light<3;light++)
                {
                    string name=shot.label+"-"+LightNames[light]+".png";
                    scene.Write(shot,light,false,Path.Combine(latest,name),trace,index);
                    scene.Write(shot,light,true,Path.Combine(old,name),trace,index++);
                }
                trace.Flush();
            }
            Debug.Log("[H02Film] Matched baseline and candidate pairs: "+index);
        }
    }
}
