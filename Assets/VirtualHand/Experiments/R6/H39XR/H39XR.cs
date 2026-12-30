using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using Neuralife.Integration;
using System.Collections.Generic;

namespace Neuralife.VirtualHand
{
    // Runs after BareHandFreedomLab.LateUpdate. One display read per side per
    // Dynamic sample. Rendering either eye never advances a solver or task.
    [DefaultExecutionOrder(9000)]
    public sealed class H39XR : MonoBehaviour
    {
        public BareHandFreedomLab lab;
        readonly H39Clock[] clocks={new H39Clock(),new H39Clock()};
        readonly H39Mount[] mounts=new H39Mount[2];
        readonly SkinnedMeshRenderer[] hands=new SkinnedMeshRenderer[2];
        readonly List<XRInputSubsystem> origins=new List<XRInputSubsystem>();
        Camera eye;
        Transform board;
        Text status,menu;
        H39Ghost ghost;
        bool inspect,paused,unfocused,started,locked;
        int side,selected=-1;
        float dwell,refresh;
        readonly string[] keys={"BARE","RIGHT","LEFT","BOTH","AXES","SEAT","SIM","RESET"};
        public void Bind()
        {
            eye=Camera.main;
            if(!lab||!lab.source||!lab.dualArms||!eye)throw new System.InvalidOperationException("B39 XR missing host");
            for(int i=0;i<2;i++)
            {
                bool left=i==1;var parent=lab.dualArms.transform;
                var upper=H39Mount.Find(parent,left?"upperarm_l":"upperarm_r");
                var lower=H39Mount.Find(upper,left?"lowerarm_l":"lowerarm_r");
                var hand=H39Mount.Find(lower,left?"ElenaHand_L":"ElenaHand_R");
                hands[i]=hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if(!hands[i])throw new System.InvalidOperationException("Elena skin");
                mounts[i]=new H39Mount(upper,lower,hand,left,1,hands[i].gameObject.layer){Detail=true};
            }
            var canvas=new GameObject("B39 gaze board",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=eye;
            board=canvas.transform;board.localScale=Vector3.one*.0006f;
            ((RectTransform)board).sizeDelta=new Vector2(1120,210);
            Text Label(float y,int font)
            {
                var line=new GameObject("B39 cue",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
                line.transform.SetParent(board,false);
                line.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                line.fontSize=font;line.alignment=TextAnchor.MiddleCenter;
                line.rectTransform.sizeDelta=new Vector2(1130,95);line.rectTransform.anchoredPosition=new Vector2(0,y);
                line.color=new Color(.75f,.98f,1f);
                return line;
            }
            status=Label(58,26);menu=Label(-27,28);
            for(int j=0;j<8;j++)
            {
                var label=Label(-26,26);
                label.rectTransform.anchoredPosition=new Vector2((j-3.5f)*137,-26);
                label.rectTransform.sizeDelta=new Vector2(129,60);
                label.text=keys[j];
            }
            Debug.Log($"[Arm7] {Application.version} / {SystemInfo.deviceModel} / {SystemInfo.operatingSystem} / XR={XRSettings.loadedDeviceName} / {Screen.currentResolution.refreshRate} Hz / shoulder and elbow estimated / no EMG");
            menu.text="";started=true;Seat();
        }
        void Start()
        {
            try{Bind();}
            catch(System.Exception ex){Debug.LogError(ex);enabled=false;}
        }
        void OnEnable()
        {
            if(started){board.gameObject.SetActive(true);Seat();}
            Subscribe();
        }
        void Subscribe()
        {
            var found=new List<XRInputSubsystem>();
            SubsystemManager.GetInstances(found);
            foreach(var x in found)if(!origins.Contains(x)){origins.Add(x);x.trackingOriginUpdated+=Moved;}
        }
        void Moved(XRInputSubsystem input){if(started)Seat();}
        void Seat()
        {
            var f=Vector3.ProjectOnPlane(eye.transform.forward,Vector3.up);
            if(f.sqrMagnitude<.01f)f=Vector3.forward;
            var q=Quaternion.LookRotation(f,Vector3.up);
            board.SetPositionAndRotation(eye.transform.position+q*new Vector3(0,.16f,.86f),q);
            if(ghost!=null)PlaceGhost();
            Invalidate("seated calibration / origin");
        }
        void PlaceGhost()
        {
            ghost.Root.transform.SetPositionAndRotation(board.position+board.rotation*new Vector3(.19f,-.21f,0),board.rotation);
            ghost.Root.transform.localScale=Vector3.one*.62f;
        }
        void Invalidate(string why)
        {
            if(!started||!lab||!lab.source)return;
            for(int i=0;i<2;i++)
            {
                clocks[i].Barrier(H39Observation.Epoch(lab.source),H39Observation.Sequence(lab.source));
                mounts[i]?.Clear();
            }
            Debug.Log("[B39] "+why+" mode="+side+" t="+Time.unscaledTime);
        }
        public void Choose(int key)
        {
            if(key<4)side=key;
            if(key==4)inspect=!inspect;
            if(key==5)Seat();
            if(key==6)
            {
                if(ghost==null){ghost=new H39Ghost();PlaceGhost();}
                else{ghost.Release();ghost=null;}
            }
            if(key==7)
            {
                side=0;inspect=false;ghost?.Release();ghost=null;Seat();
            }
            Invalidate("select "+keys[key]);
        }
        void Gaze()
        {
            var plane=new Plane(board.forward,board.position);
            var ray=new Ray(eye.transform.position,eye.transform.forward);
            int hit=-1;
            if(plane.Raycast(ray,out var d))
            {
                var pos=board.InverseTransformPoint(ray.GetPoint(d));
                if(Mathf.Abs(pos.y+26)<39&&Mathf.Abs(pos.x)<548)hit=Mathf.FloorToInt(pos.x/137+4);
            }
            if(hit!=selected){dwell=0;selected=hit;locked=false;}
            if(hit<0)return;
            if(!locked&&(dwell+=Mathf.Min(.05f,Time.unscaledDeltaTime))>=1.25f){locked=true;Choose(hit);}
        }
        void LateUpdate()
        {
            if(!started||paused||unfocused)return;
            Gaze();
            var s=lab.source;
            long epoch=H39Observation.Epoch(s),seq=H39Observation.Sequence(s);
            for(int i=0;i<2;i++)
            {
                var c=clocks[i];var m=mounts[i];bool before=c.Visible;
                bool valid=(side&(1<<i))!=0&&hands[i].enabled&&hands[i].gameObject.activeInHierarchy&&H39Observation.Current(s,i==1);
                if(c.Read(epoch,seq,valid))m.Update(5,inspect,true);
                if(!c.Visible&&before)m.Clear();
                if(before!=c.Visible)Debug.Log($"[B39] side={i} tracking={c.Visible} epoch={epoch} seq={seq}");
            }
            ghost?.Draw();
            if(Time.unscaledTime>=refresh)
            {
                refresh=Time.unscaledTime+.10f;
                if(origins.Count==0)Subscribe();
                string aim=selected<0?"Look at a label for 1.25 s":keys[selected]+" "+Mathf.Min(100,(int)(80*dwell))+"%";
                string trial=ghost==null?"  /  ARM EST.":$"  /  SIM V2  /  L3 SYNTH {ghost.Current.required_nm[3]:F2} Nm  {(ghost.Current.balanced?"OK":"RESIDUAL")}";
                string flag=clocks[0].Visible&&!string.IsNullOrEmpty(mounts[0].Fault)||clocks[1].Visible&&!string.IsNullOrEmpty(mounts[1].Fault)?" / FIT LIMIT":"";
                status.text=$"B ARM7    {keys[side]}    R {(clocks[0].Visible?"+":"-")}    L {(clocks[1].Visible?"+":"-")}    {aim}{trial}{flag}";
            }
        }
        void OnApplicationPause(bool pause){paused=pause;Invalidate("pause="+pause);}
        void OnApplicationFocus(bool focus){unfocused=!focus;Invalidate("focus="+focus);}
        void OnDisable()
        {
            foreach(var origin in origins)origin.trackingOriginUpdated-=Moved;
            origins.Clear();Invalidate("disabled");
            if(board)board.gameObject.SetActive(false);
            ghost?.Release();ghost=null;
        }
        public void Release()
        {
            OnDisable();OnDestroy();started=false;
        }
        void OnDestroy()
        {
            foreach(var m in mounts)m?.Dispose();
            if(board)BWearPreview.Release(board.gameObject);
        }
    }
}
