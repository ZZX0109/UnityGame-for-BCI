#if UNITY_STANDALONE_WIN
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.Integration
{
    public sealed partial class H39Mount
    {
        // Keep the replica alive until its owner releases the generated meshes at scene changes.
        internal void AttachReplica(Transform owner)=>rig.transform.SetParent(owner,true);
    }

    // Opt-in Windows companion for the B package only. No tracking provider,
    // colliders, input replacement, commands to hardware or changes to the task score.
    [DefaultExecutionOrder(31000)]
    public sealed partial class Arm7ReplayWear : MonoBehaviour
    {
        readonly Transform[] wrists=new Transform[2];
        readonly SkinnedMeshRenderer[] skins=new SkinnedMeshRenderer[2];
        readonly H39Mount[] mounts=new H39Mount[2];
        readonly Arm7Surface[] surfaces=new Arm7Surface[2];
        bool fineHand=true;
        void BeforeCamera(Camera camera)
        {
            if(!fineHand||(!replayScene&&!taskScene)||(camera!=lens&&camera!=Camera.main))return;
            for(int i=0;i<2;i++)if(Visible(i))surfaces[i]?.BeginCamera();
        }
        void AfterCamera(Camera camera)
        {
            for(int i=0;i<2;i++)surfaces[i]?.EndCamera();
        }
        readonly string[] states={"",""};
        readonly string[] modes={"裸手","五指","整臂"};
        readonly string[] sides={"左","右","双侧"};
        UpperLimbLabPanel panel;
        PhysicalGraspLabDriver desk;
        int mode=2,side=2;
        bool closeUp=true,expanded=true,hasDetail;
        Camera lens;
        Light fill;
        RenderTexture detail;
        Font font;
        string notice="";
        bool replayScene,taskScene;
        UpperLimbReplayPlayer Player=>panel?panel.replayPlayer:null;

#if !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args=Environment.GetCommandLineArgs();
            if(!args.Contains("-arm7Replay")&&!args.Contains("-arm7Tasks"))return;
            if(!FindObjectOfType<UnifiedDesk>()||args.Contains("-arm7")||args.Contains("-neuralifeSmoke"))return;
            var host=new GameObject("B · Hand39 replay companion");
            DontDestroyOnLoad(host);
            host.AddComponent<Arm7ReplayWear>();
        }
#endif

        IEnumerator Start()
        {
            SceneManager.sceneLoaded+=Loaded;
            Camera.onPreCull+=BeforeCamera;
            Camera.onPostRender+=AfterCamera;
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Arial"},16);
            var args=Environment.GetCommandLineArgs();
            if(!args.Contains("-arm7Replay"))yield break;
            int n=Array.IndexOf(args,"-arm7WearCheck");
            bool test=n>=0&&n+1<args.Length;
            if(test)Application.runInBackground=true;
            for(int k=0;k<4;k++)yield return null;
            yield return SceneManager.LoadSceneAsync(UnifiedDesk.Paths[1],LoadSceneMode.Single);
            for(int k=0;k<6;k++)yield return null;
            if(panel)panel.mode=UpperLimbLabControlMode.Replay;
            if(test)yield return Check(args[n+1]);
        }

        void Loaded(Scene scene,LoadSceneMode how)
        {
            if(how!=LoadSceneMode.Single)return;
            ReleaseAll();
            replayScene=scene.path==UnifiedDesk.Paths[1];
            taskScene=scene.path==UnifiedDesk.Paths[0];
            panel=replayScene?FindObjectOfType<UpperLimbLabPanel>():null;
            desk=taskScene?FindObjectOfType<PhysicalGraspLabDriver>():null;
            notice="";expanded=replayScene;
        }

        void Release(int i)
        {
            surfaces[i]?.Dispose();surfaces[i]=null;
            mounts[i]?.Dispose();mounts[i]=null;skins[i]=null;wrists[i]=null;states[i]="";
        }
        void ReleaseAll()
        {
            Observe(null);Release(0);Release(1);
            if(fill){fill.enabled=false;Destroy(fill.gameObject);fill=null;}
            if(lens){lens.targetTexture=null;Destroy(lens.gameObject);}
            if(detail){detail.Release();Destroy(detail);}
            lens=null;detail=null;
        }
        void OnDestroy()
        {
            Camera.onPreCull-=BeforeCamera;
            Camera.onPostRender-=AfterCamera;
            SceneManager.sceneLoaded-=Loaded;ReleaseAll();if(font)Destroy(font);
        }
        void OnDisable(){ReleaseAll();}

        Transform Wrist(int i)
        {
            if(panel&&panel.controller&&panel.controller.bodyController)
            {
                var body=panel.controller.bodyController;
                return i==0?body.leftWrist:body.rightWrist;
            }
            if(desk&&desk.ManualMode&&desk.ManualContactReady)
                return desk.ManualWrist(i==0?SeatedHandSide.Left:SeatedHandSide.Right);
            return null;
        }
        static Transform ParentBone(Transform t,string name)
        {
            for(;t;t=t.parent)if(t.name==name)return t;
            throw new InvalidDataException("缺少骨点 "+name);
        }
        void Bind(int i,Transform wrist)
        {
            Release(i);
            wrists[i]=wrist;
            try
            {
                string suffix=i==0?"_l":"_r";
                var fore=ParentBone(wrist,"lowerarm"+suffix);
                var upper=ParentBone(fore,"upperarm"+suffix);
                var hand=H39Mount.Find(fore,i==0?"ElenaHand_L":"ElenaHand_R");
                var skin=hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if(!skin||!skin.sharedMesh)throw new InvalidDataException("缺少手部蒙皮");
                skins[i]=skin;
                mounts[i]=new H39Mount(upper,fore,hand,i==0,0,skin.gameObject.layer);
                mounts[i].AttachReplica(transform);
                mounts[i].Detail=true;
                try{
                    surfaces[i]=new Arm7Surface(skin);
                    surfaces[i].BindReplica();
                    Debug.Log($"[BReplay] visual detail {i} {surfaces[i].Original} -> {surfaces[i].Fine.vertexCount}");
                }catch(Exception problem){Debug.LogWarning("[BReplay] original skin only "+problem.Message);}
                Debug.Log($"[BReplay] bind {i} {hand.name} {skin.sharedMesh.name} vertices={skin.sharedMesh.vertexCount} layer={skin.gameObject.layer}");
            }
            catch(Exception ex)
            {
                mounts[i]?.Dispose();mounts[i]=null;
                states[i]=ex.Message;Debug.LogWarning("[BReplay] "+ex.Message);
            }
        }
        bool Visible(int i)=>skins[i]&&skins[i].enabled&&!skins[i].forceRenderingOff&&skins[i].gameObject.activeInHierarchy;
        void LateUpdate()
        {
            hasDetail=false;
            if(!replayScene&&!taskScene)return;
            if(taskScene&&!desk&&Time.frameCount%12==0)desk=FindObjectOfType<PhysicalGraspLabDriver>();
            Observe(marks&&taskScene&&desk&&desk.ManualMode&&desk.ManualContactReady?desk:null);
            if(Time.unscaledTime-touchAt>.15f)touch.Reset();
            for(int i=0;i<2;i++)
            {
                var wrist=Wrist(i);
                if(!wrist){if(mounts[i]!=null||wrists[i])Release(i);states[i]="未绑定";continue;}
                if(wrists[i]!=wrist)Bind(i,wrist);
                surfaces[i]?.EndCamera();surfaces[i]?.Follow(fineHand&&Visible(i));
                var m=mounts[i];if(m==null)continue;
                if(!Visible(i)||mode==0||(side!=2&&side!=i))
                {
                    m.Clear();states[i]=Visible(i)?"裸手":"已隐藏";continue;
                }
                m.Update(5,false,mode==2);
                states[i]=m.Fault==""?m.Draws+" 网格":m.Fault;
                if(m.Fault!="")m.Clear();
            }
            if(!replayScene)return;
            var src=Camera.main;
            if(!src)return;
            if(!fill)
            {
                fill=new GameObject("B · 回放补光").AddComponent<Light>();
                fill.transform.SetParent(transform,false);
                fill.type=LightType.Directional;fill.shadows=LightShadows.None;
                fill.intensity=.61f;fill.color=new Color(.9f,.95f,1f);
            }
            fill.transform.rotation=src.transform.rotation*Quaternion.Euler(12,-16,0);
            int pick=side==0?0:1;
            if(!expanded||!closeUp||!Visible(pick)||mounts[pick]==null)return;
            if(((1<<skins[pick].gameObject.layer)&src.cullingMask)==0)return;
            if(!lens)
            {
                lens=new GameObject("B · 手背近景").AddComponent<Camera>();
                lens.transform.SetParent(transform,false);lens.enabled=false;
                lens.clearFlags=CameraClearFlags.SolidColor;
                lens.backgroundColor=new Color(.055f,.093f,.14f);
                lens.stereoTargetEye=StereoTargetEyeMask.None;
                lens.nearClipPlane=.015f;lens.farClipPlane=.71f;lens.fieldOfView=31;
                detail=new RenderTexture(720,450,24){antiAliasing=2};
                lens.targetTexture=detail;
            }
            lens.cullingMask=src.cullingMask;
            var h=mounts[pick];
            var aim=h.Palm.position+h.Frame*new Vector3(0,.004f,.086f);
            var v=h.Frame*new Vector3(pick==0?-.55f:.55f,.96f,.36f).normalized;
            lens.transform.SetPositionAndRotation(aim+v*.47f,Quaternion.LookRotation(-v,h.Frame*new Vector3(0,1,.217f)));
            lens.Render();hasDetail=true;
        }

        readonly Arm7Touch touch=new Arm7Touch();
        PhysicalGraspLabDriver observed;
        bool marks,paused,lostFocus;
        float touchAt;
        void Observe(PhysicalGraspLabDriver next)
        {
            if(ReferenceEquals(observed,next))return;
            if(observed)observed.ManualStepCompleted-=CopyTouch;
            observed=next;touch.Reset();
            if(observed)observed.ManualStepCompleted+=CopyTouch;
        }
        void CopyTouch(PhysicalGraspLabDriver data)
        {
            if(!marks||paused||lostFocus||!data.ManualContactReady||!data.contactDriver){touch.Reset();return;}
            touch.Read(data.contactDriver.LastContactEvents);
            touchAt=Time.unscaledTime;
        }
        void OnApplicationFocus(bool focused){lostFocus=!focused;touch.Reset();}
        void OnApplicationPause(bool pause){paused=pause;touch.Reset();}
        static readonly string[] labels={"左拇","左食","左中","左环","左小","右拇","右食","右中","右环","右小"};
        void DrawMarkers()
        {
            var cam=Camera.main;
            if(!cam||!marks||lostFocus||paused||!taskScene||Event.current.type!=EventType.Repaint)return;
            var tint=GUI.color;
            for(int i=0;i<10;i++)
            {
                if(!touch.TryRead(i,out var e))continue;
                var pos=cam.WorldToScreenPoint(e.Point);
                if(pos.z<cam.nearClipPlane||!cam.pixelRect.Contains(pos))continue;
                float x=pos.x,y=Screen.height-pos.y;
                bool inferred=e.TruthSource==Neuralife.VirtualHand.Interaction.FingerContactTruthSource.InferredContact;
                GUI.color=inferred?Color.yellow:Color.cyan;
                GUI.DrawTexture(new Rect(x-4,y-4,8,8),Texture2D.whiteTexture);
                GUI.Label(new Rect(x+6,y-10,164,25),labels[i]+"  "+e.ObjectId+(inferred?" 推断":"  "+e.TruthSource));
            }
            GUI.color=tint;
        }
        void OnGUI()
        {
            if(!panel&&(!desk||!desk.ManualMode||!desk.ManualContactReady))return;
            var old=GUI.skin.font;var tint=GUI.backgroundColor;int depth=GUI.depth;
            GUI.skin.font=font;GUI.depth=-5;DrawMarkers();
            float width=Mathf.Clamp(Screen.width*.26f,274,382);
            float y=replayScene?12:84;
            float x=Screen.width-width-12;
            GUI.backgroundColor=new Color(.07f,.34f,.38f);
            if(GUI.Button(new Rect(x,y,width,30),expanded?"B   /   Hand39     ·     收起":"B   /   Hand39     ·     "+modes[mode]+"     ▾"))expanded=!expanded;
            GUI.backgroundColor=tint;
            if(expanded)
            {
                GUILayout.BeginArea(new Rect(x,y+32,width,replayScene?176:130),GUI.skin.box);
                mode=GUILayout.Toolbar(mode,modes,GUILayout.Height(26));
                side=GUILayout.Toolbar(side,sides,GUILayout.Height(26));
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(fineHand?"精细手":"原手",GUILayout.Width(70)))fineHand=!fineHand;
                GUILayout.Label("左 "+states[0]+"   右 "+states[1]);
                GUILayout.EndHorizontal();
                if(taskScene&&GUILayout.Button(marks?"任务触点    "+touch.Count+" 指    ·    点击关闭":"显示任务触点",GUILayout.Height(26)))
                {marks=!marks;touch.Reset();}
                if(Player)
                {
                    GUILayout.BeginHorizontal();
                    bool enabled=GUI.enabled;
                    GUI.enabled=enabled&&!(panel.traceRecorder&&panel.traceRecorder.IsRecording);
                    if(GUILayout.Button("播放五指合成示例",GUILayout.Height(29)))
                    {
                        panel.mode=UpperLimbLabControlMode.Replay;
                        if(Player.TryLoadJsonl(Arm7HandSample.JsonLines(),out notice)&&!Player.Play())notice=Player.Status;
                    }
                    GUI.enabled=enabled;
                    if(GUILayout.Button(closeUp?"关闭特写":"手背特写",GUILayout.Height(29)))closeUp=!closeUp;
                    GUILayout.EndHorizontal();
                    GUILayout.Label(!string.IsNullOrEmpty(notice)?notice:Player.HandControlFrameCount==0?
                        "当前记录没有手指通道":(Player.LoadedSource=="provided JSONL"?"合成样本":"回放")+"    "+Player.NextFrameIndex+" / "+Player.FrameCount);
                    GUILayout.Label("F1 目录   ·   左栏加载原始记录");
                }
                GUILayout.EndArea();
                if(replayScene&&closeUp&&hasDetail&&detail&&Visible(side==0?0:1))
                    GUI.DrawTexture(new Rect(x,y+210,width,width*.625f),detail);
            }
            GUI.depth=depth;GUI.skin.font=old;
        }
    }
}
#endif
