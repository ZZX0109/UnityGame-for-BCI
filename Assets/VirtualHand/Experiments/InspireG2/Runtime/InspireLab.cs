using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand;
using static UnityEngine.Mathf;
namespace Neuralife.G2
{
    public enum Feed {Manual,Points,DB8,OpenXR,Original,Recompute,Contact}
    public partial class InspireLab : MonoBehaviour
    {
        public Transform stand;
        public Feed source;
        public Setup setup=new Setup();
        public Mechanism model;
        public Row shown;
        public string notice="";
        public bool paused,optimize=true,ghost=true;
        public int cursor;
        public float speed=1;
        public float pinch;
        public string inputPath="";
        public string revision;
        public Session engine;
        public float[] knobs;
        Camera cam;
        BenchView view;
        FK fk,aim;
        BareHandTrackingSource tracking;
        TextMesh headset;
        Sample[] clip;
        Row[] rows;
        int db,selected=4;
        double clock;
        float[] lastQ=new float[13];
        bool mirror;
        string hash="",sessionId;
        StreamWriter log;
        float[] lineA=new float[160],lineB=new float[160],touch=new float[160];
        int history,losses,freeN,stopN;
        float freeSum,stopSum,ms;
        bool lastBad;
        public static string Folder=>Path.Combine(Application.persistentDataPath,"InspireG2");
        public bool RecordingActive=>log!=null;
        public void Step()
        {
            if(source==Feed.OpenXR || cursor>=Count)return;
            paused=true;Advance();if(cursor>0)clock=Due(cursor-1);
        }
        public void SetPinch(float v){pinch=Clamp01(v);knobs=Inputs.Pinch(pinch);}
        void Awake()
        {
            if(Application.isEditor)revision=Environment.GetEnvironmentVariable("G2_SHA")??"local";
            model=Mechanism.Load();cam=GetComponentInChildren<Camera>();tracking=GetComponent<BareHandTrackingSource>();
            fk=new FK(model);aim=new FK(model);
            stand=new GameObject("Fixture").transform;stand.SetParent(transform,false);view=new BenchView(stand,cam,model);SetPinch(.2f);
            Directory.CreateDirectory(Folder);inputPath=Directory.GetFiles(Folder,"*.jsonl").OrderByDescending(x=>x).FirstOrDefault()??"";
            Switch(Application.platform==RuntimePlatform.Android?Feed.OpenXR:Feed.Manual);
            if(Application.platform==RuntimePlatform.Android)
            {
                stand.position=new Vector3(0,-.15f,.66f);cam.orthographic=false;cam.nearClipPlane=.02f;
                var h=new GameObject("Telemetry");headset=h.AddComponent<TextMesh>();
                h.transform.SetParent(cam.transform,false);h.transform.localPosition=new Vector3(-.18f,.175f,.65f);
                headset.characterSize=.0016f;headset.fontSize=48;h.transform.localScale=Vector3.one*.19f;
                CreateHeadsetMenu();
            }
            Debug.Log("[G2] ready "+source+" full mesh="+view.detailed+" revision="+revision);
        }
        readonly R2Replay r2=new R2Replay();
        public void Switch(Feed mode)
        {
            r2.Clear();
            if(mode==Feed.Manual && setup.arena==Arena.None && !setup.movable && setup.fixture==Fixture.Air)
                r2.BeginSimulation();
            StopLog();
            if(mode!=Feed.Manual&&setup.arena!=Arena.None){setup=new Setup();speed=1;ResetView(24,false);}
            if(mode!=Feed.Manual&&setup.movable){setup=new Setup();carryPanel=false;speed=1;}
            if(source==Feed.Manual && mode!=Feed.Manual && setup.fixture==Fixture.Probe)setup.fixture=Fixture.Air;
            ResetSolids();ResetSequence();ResetAdaptive();probe=0;source=mode;clip=null;rows=null;cursor=history=losses=freeN=stopN=0;
            missingTime=0;armTab=0;lastBad=false;freeSum=stopSum=0;clock=0;shown=null;paused=false;hash="";notice="";
            Array.Clear(lastQ,0,13);
            var prior=engine;
            engine=new Session(model);
            if(prior!=null && prior.map.cal.inputSource==mode.ToString())engine.map.cal=prior.map.cal.Copy();
            engine.map.cal.inputSource=mode.ToString();
            tracking.enabled=mode==Feed.OpenXR;
            try
            {
                if(mode==Feed.DB8)
                {
                    string file=Path.Combine(Application.streamingAssetsPath,"Replays/db8/db8_S1_"+Recording.Files[db]+".jsonl");
                    clip=Recording.Mirror(File.ReadAllText(file),mirror);
                    hash=Recording.Digest(file);
                }
                if(mode==Feed.Original||mode==Feed.Recompute||mode==Feed.Contact)
                {
                    hash=Recording.Digest(inputPath);
                    if(mode==Feed.Contact)clip=Recording.Contact(inputPath);
                    else {rows=Recording.Load(inputPath,model);if(rows.Length>0&&rows[0].version==5)HandlingCamera(false);else if(rows.Length>0&&rows[0].version==7)ArmCamera(0);else if(rows.Length>0&&rows[0].version==6)AdaptiveCamera(false);}
                }
            }
            catch(Exception e){paused=true;notice="Cannot open / "+e.Message;}
        }
        public void LoadDB(int n,bool explicitMirror){mirror=explicitMirror;db=n;Switch(Feed.DB8);}
        void OnApplicationFocus(bool active)
        {
            if(!active && r2.Enabled) r2.Stop("lost focus");
        }
        public void TogglePause()
        {
            paused=!paused;
            if(paused && r2.Enabled) r2.Stop("paused");
            if(source!=Feed.OpenXR)return;
            if(paused){engine.map.Reset();tracking.enabled=false;shown=null;StopLog();}
            else Switch(source);
        }
        public void BeginLog()
        {
            if(RecordingActive||source==Feed.Original)return;
            if(setup.arm)StartAdaptive(setup.profile,setup.diameter,setup.heading,setup.barrier,true);
            if(setup.movable&&(shown?.motion?.grip==true||setup.handGoal.sqrMagnitude>0||shown?.motion?.position.sqrMagnitude>0))
            {notice="先点重置，开始录制后再抓握";return;}
            Switch(source);if(paused)return;
            sessionId=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,5);
            var path=Path.Combine(Folder,sessionId+".jsonl");
            try{log=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){AutoFlush=true};}
            catch(Exception e){notice="Record failed: "+e.Message;return;}
            inputPath=path;notice="Recording "+sessionId;
        }
        public void StopLog()
        {
            if(log!=null){var sink=log;log=null;try{sink.Dispose();notice="Saved "+sessionId;}catch(IOException e){notice=e.Message;}}
        }
        void OnDestroy()
        {
#if UNITY_EDITOR
            ReleaseReference();
#endif
            StopLog();view?.Dispose();
        }
        void OnApplicationPause(bool p)
        {
            if(p&&engine!=null){CancelDwell();StopLog();engine.map.Reset();paused=true;shown=null;tracking.enabled=false;}
            if(!p&&source==Feed.OpenXR&&engine!=null)Switch(source);
        }
        double Due(int i)=>rows!=null?rows[i].input.time-rows[0].input.time:clip!=null?clip[i].time-clip[0].time:i*.025+missingTime;
        int Count=>rows?.Length??clip?.Length??(source==Feed.Points?480:int.MaxValue);
        public void Advance()
        {
            if(cursor>=Count || (source==Feed.DB8||source==Feed.Contact)&&clip==null ||
                (source==Feed.Original||source==Feed.Recompute)&&rows==null){paused=true;StopLog();return;}
            Sample s;
            if(source==Feed.OpenXR)
            {
                double now=Time.realtimeSinceStartupAsDouble;
                s=new Sample{source="OPENXR_RIGHT",points=new Vector3[26],valid=new bool[26]};
                bool ok=tracking.CopyRight(s.points,s.valid,out var f,out var t);
                if(ok&&now-t<=.15 && f==shown?.input.frame&&shown.input.fault==null)return;
                if(ok&&now-t<=.15){s.time=t;s.frame=f;}
                else {s.time=now;s.frame=Time.frameCount;s.fault="NO LIVE RIGHT HAND";}
            }
            else if(rows!=null)s=rows[cursor].input;
            else if(clip!=null)s=clip[cursor];
            else if(source==Feed.Points)s=Inputs.Clip(cursor);
            else
            {
                if(gripper!=null)AdvanceAdaptive();else if(walk!=null)AdvanceSequence();else if(DexterityWorld.HandScene(setup.arena))AdvanceFingers();
                bool replay=source==Feed.Manual && r2.Enabled && setup.arena==Arena.None &&
                    !setup.movable && gripper==null && walk==null;
                if(replay)
                {
                    bool closed=r2.Advance(Time.realtimeSinceStartupAsDouble);
                    if(closed) SetPinch(.72f);
                    else { pinch=0; Array.Clear(knobs,0,knobs.Length); }
                }
                s=new Sample{time=Due(cursor),frame=cursor,source="MANUAL",
                    intentSource=replay?r2.Source:null,intentCommand=replay?r2.Command:null,manual=(float[])knobs.Clone()};
            }
            var watch=System.Diagnostics.Stopwatch.StartNew();
            if(source==Feed.Original)shown=rows[cursor];
            else
            {
                shown=source==Feed.Recompute?engine.Recompute(rows[cursor],optimize):engine.Run(s,s.time,optimize,setup);
                shown.code=revision;shown.session=sessionId;shown.inputHash=hash;
            }
            if(shown.version>=6)ObserveAdaptive();else if(shown.version==5)ObserveSequence();else if(shown.version==4)ObserveSolid();
            ms=(float)watch.Elapsed.TotalMilliseconds;
            if(log!=null)
            {
                try{log.WriteLine(JsonUtility.ToJson(shown));}
                catch(IOException e){StopLog();notice=e.Message;}
            }
            var x=shown.target;var y=shown.feedback;
            if(shown.setup.fixture==Fixture.Probe)probe=Clamp(shown.setup.probe,0,7);
            if(y.valid)lastQ=y.q;
            bool bad=!x.valid||!y.valid;
            if(bad&&!lastBad)losses++;
            lastBad=bad;
            fk.Set(lastQ);if(x.valid)aim.Set(x.q);
            int k=history++%160;
            lineA[k]=x.valid?aim.Gap*1000:-100;lineB[k]=y.valid?fk.Gap*1000:-100;
            touch[k]=y.valid&&y.zones[probe].valid?y.zones[probe].level:-100;
            if(!bad)
            {
                float e=Abs(lineA[k]-lineB[k]);
                if(shown.setup.fixture==Fixture.Air){freeSum+=e;freeN++;}
                else if(y.bilateral){stopSum+=e;stopN++;}
            }
            cursor++;
            if(cursor>=Count){paused=true;StopLog();}
        }
        void LateUpdate()
        {
            if(!paused)
            {
                if(source==Feed.OpenXR)Advance();
                else
                {
                    clock+=Time.unscaledDeltaTime*speed;
                    for(int n=0;n<24&&!paused&&cursor<Count&&Due(cursor)<=clock;n++)Advance();
                }
            }
#if UNITY_EDITOR
            UpdateReference();
#endif
            if(headset)
            {
                var node=UnityEngine.XR.XRNode.CenterEye;
                cam.transform.SetPositionAndRotation(UnityEngine.XR.InputTracking.GetLocalPosition(node),UnityEngine.XR.InputTracking.GetLocalRotation(node));
                HeadsetUpdate();
            }
            else
            {
                if(Input.GetMouseButton(1)){view.yaw+=Input.GetAxis("Mouse X")*4;view.pitch-=Input.GetAxis("Mouse Y")*4;}
                view.distance=Clamp(view.distance-Input.mouseScrollDelta.y*.012f,.047f,shown?.version>=4?.52f:.28f);
            }
            var config=shown?.setup??setup;
            view.Draw(lastQ,shown?.target.valid==true?shown.target.q:null,shown?.feedback,config,
                ContactGeometry.Center(config),ContactGeometry.Axis(config),ghost,shown?.motion,shown?.version>=4?shown.solid:null);
        }
    }
}
