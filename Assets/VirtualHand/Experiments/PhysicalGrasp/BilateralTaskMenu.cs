using System;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    [DefaultExecutionOrder(20)]
    public sealed class BilateralTaskMenu : MonoBehaviour
    {
        public PhysicalGraspLabDriver lab;
        public Collider deskTable;
        // Serialized legacy wiring only. Empty transforms have no source grant.
        [HideInInspector] public Transform leftHandTarget, rightHandTarget;
        [HideInInspector] public bool leftGrip,rightGrip;
        BilateralTaskSuite _suite;
        internal BilateralTaskSuite ActiveSuite => _suite;
        public float Turns=>_suite?.LidTurnProgress ?? 0;
        public bool TwoSupports=>_suite!=null && _suite.TrayCarriedByBothHands;
        public float ReceivedL=>_suite?.MilkInCupL ?? 0;
        public bool PausedMidway=>_suite!=null && _suite.PourPausedMidway;
        public string Status => _suite?.StatusLine ?? "";
        internal event Action<BilateralTaskSuite> TaskObserved;
        public BilateralTaskId Selected => _suite?.ActiveTask ?? BilateralTaskId.PourMilk;
        public bool HasScored=>_suite!=null && (_suite.PourSuccess || _suite.CapSeated ||
            _suite.LidLiftedOff || _suite.TrayDelivered || _suite.SliceThicknessesM.Count>=3);
        public bool HasAnyBinding=>lab && lab.executor && lab.executor.ActiveBindingCount!=0;
        public bool FreeCup { get; private set; }
        [Min(0)] public float spillLimitMl=30;
        bool _paired;
        ulong _generation;
        Vector3 _center,_baseline;
        Pose _owner;
        Rect _window=new Rect(0,12,510,184);
        string _error="";
        void Awake()
        {
            if(!lab) lab=GetComponent<PhysicalGraspLabDriver>();
            _window.x=Mathf.Max(12,Screen.width-_window.width-12);
        }

        readonly R2Replay r2=new R2Replay();
        public bool BeginTask(BilateralTaskId id,bool freeCup=false,bool practice=false)
        {
            if(!lab || !deskTable || !Enum.IsDefined(typeof(BilateralTaskId),id)) return false;
            if(lab.ManualMode) lab.UsePresetMode();
            FreeCup=freeCup;
            _suite=new BilateralTaskSuite(deskTable,Debug.Log) { SimDeltaTime=Time.fixedDeltaTime, Practice=practice, SpillLimitL=Mathf.Max(0,spillLimitMl)/1000f };
            _suite.BuildAll();
            _suite.SelectTask(freeCup?BilateralTaskId.PourMilk:id);
            if(freeCup) _suite.Jug.Root.SetActive(false);
            var bodies=_suite.ActiveProps.Where(p=>p.Root.activeSelf).Select(p=>p.Profile).ToArray();
            if(!lab.StartManualMode(bodies))
            {
                Clear();
                _error="Desktop hand source unavailable";
                return false;
            }
            _error="";
            r2.Begin((int)id);
            if(r2.Enabled && !FreeCup) lab.contactDriver.ManualIntent[1]=false;
            lab.ManualStepCompleted+=Observe;
            lab.ManualStopping+=Clear;
            return true;
        }

        public void RestartTask() => BeginTask(Selected,FreeCup,_suite!=null && _suite.Practice);
        void Clear()
        {
            if(r2.Enabled && !FreeCup && lab.contactDriver) lab.contactDriver.ManualIntent[1]=false;
            lab.ManualStepCompleted-=Observe;
            lab.ManualStopping-=Clear;
            _paired=FreeCup=leftGrip=rightGrip=false;
            _suite?.DestroyAll();
            _suite=null;
        }
        void OnDisable() { if(_suite!=null && lab) lab.UsePresetMode(); }

        void Observe(PhysicalGraspLabDriver source)
        {
            if(r2.Enabled && !FreeCup) lab.contactDriver.ManualIntent[1]=r2.Close();
            _suite.ReadBindings(source);
            if(!FreeCup)
            {
                _suite.TickTask();
                TaskObserved?.Invoke(_suite);
            }
        }

        internal void CombineTraySupport(FingerContactHand hand,ref Pose pose)
        {
            if(Selected!=BilateralTaskId.CarryTray) return;
            if(!lab.executor.TryGetBinding(_suite.Tray.Id,out var binding) || !binding.Valid ||
                !_suite.Support(lab,SeatedHandSide.Left,out var a) || !_suite.Support(lab,SeatedHandSide.Right,out var b) ||
                !lab.contactDriver.TryGetLatestAuthorizedPalm(FingerContactHand.Left,out _,out _,out var t0) ||
                !lab.contactDriver.TryGetLatestAuthorizedPalm(FingerContactHand.Right,out _,out _,out var t1) ||
                Math.Abs(t0-t1)>.0001)
            {
                _paired=false;
                return;
            }
            if(binding.OwnerHand!=hand) return;
            var mid=(a+b)*.5f;
            if(!_paired || _generation!=binding.BindingGeneration)
            {
                _center=mid;
                _baseline=b-a;
                _owner=pose;
                _generation=binding.BindingGeneration;
                _paired=true;
            }
            var rotation=Quaternion.FromToRotation(_baseline,b-a);
            pose=new Pose(mid+rotation*(_owner.position-_center),rotation*_owner.rotation);
        }

        void OnGUI()
        {
            if(!lab || !lab.showOnGui || lab.externalExperimentControl) return;
            _window=GUILayout.Window(0x6211,_window,DrawMenu,"ADL  |  Desktop  •  Skin / constraint");
        }
        static readonly string[] Labels={"倒奶","切片","拧盖","盖笔帽","端托盘"};
        static readonly string[] Guides={"左手持续持杯，右手持壶倾倒后回正","左手握蓝色侧柄扶稳，右手抬起再下压，完成三次","左手握绿色侧柄，右手俯视逆时针转盖三圈后上提 40 mm","对准开口再插入 24 mm，保持手指避让","左右两端各自支撑，抬起后运至目标并停稳"};
        void DrawMenu(int id)
        {
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Free cup")) BeginTask(BilateralTaskId.PourMilk,true);
            foreach(BilateralTaskId task in Enum.GetValues(typeof(BilateralTaskId)))
                if(GUILayout.Button(Labels[(int)task])) BeginTask(task);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("桌面练习 · 倒奶")) BeginTask(BilateralTaskId.PourMilk,false,true);
            if(GUILayout.Button("桌面练习 · 切片")) BeginTask(BilateralTaskId.CutPotato,false,true);
            GUILayout.EndHorizontal();
            if(_suite!=null)
            {
                if(!FreeCup) GUILayout.Label(_suite.Practice?"桌面练习 · 不计入双手成绩":"双手 · "+Guides[(int)Selected]);
                GUILayout.Label(!lab.ManualContactReady?"Waiting for fresh arm input":FreeCup?"Free cup 601":_suite.StatusLine);
                GUILayout.BeginHorizontal();
                var intent=lab.contactDriver.ManualIntent;
                intent[0]=GUILayout.Toggle(intent[0],"左手抓握");
                if(r2.Enabled && !FreeCup) GUILayout.Label("模拟脑电 • 右手"+(intent[1]?"请求抓握":"未请求"));
                else intent[1]=GUILayout.Toggle(intent[1],"右手抓握");
                if(GUILayout.Button("重试")) RestartTask();
                if(GUILayout.Button("退出")) lab.UsePresetMode();
                GUILayout.EndHorizontal();
            }
            else GUILayout.Label(_error);
            GUI.DragWindow();
        }
    }

    // Editor-only. This is a synthetic replay input, never an owner or a sensor.
    internal sealed class R2Replay
    {
        readonly System.Collections.Generic.List<int> times=new System.Collections.Generic.List<int>();
        readonly System.Collections.Generic.List<bool> states=new System.Collections.Generic.List<bool>();
        double start;
        int cursor;
        public bool Enabled { get; private set; }
        public void Begin(int expected=-1)
        {
            times.Clear(); states.Clear(); cursor=0;
            Enabled=false;
#if UNITY_EDITOR
            var path=System.Environment.GetEnvironmentVariable("NEURALIFE_R2_REPLAY");
            if(string.IsNullOrEmpty(path)) return;
            Enabled=true;
            try
            {
                if(new System.IO.FileInfo(path).Length>64000) throw new System.FormatException();
                var lines=System.IO.File.ReadAllLines(path);
                var header=lines[0].Split(',');
                if(header.Length!=3 || header[0]!="SYNTHETIC_R2" || header[2]!="5") throw new System.FormatException();
                int id=int.Parse(header[1]);
                if(id<0 || id>4 || (expected>=0 && expected!=id) || lines.Length<3) throw new System.FormatException();
                int prev=-1;
                for(int i=1;i<lines.Length;i++)
                {
                    var v=lines[i].Split(',');
                    if(v.Length!=4 || int.Parse(v[0])!=i-1) throw new System.FormatException();
                    int ms=int.Parse(v[1]), good=int.Parse(v[2]), target=int.Parse(v[3]);
                    if(ms<=prev || ms>18000 || (i==1 && ms!=0) || (i==2 && ms>1000) ||
                        (i>2 && ms-prev>200) || good<0 || good>1 || target<0 || target>good)
                        throw new System.FormatException();
                    times.Add(ms); states.Add(good==1 && target==1); prev=ms;
                }
                if(prev!=18000 || states[states.Count-1] || states[0]) throw new System.FormatException();
                start=UnityEngine.Time.realtimeSinceStartupAsDouble;
                UnityEngine.Debug.Log("SYNTHETIC_R2 • replay task "+id+" • virtual only");
            }
            catch(System.Exception e)
            {
                times.Clear(); states.Clear();
                UnityEngine.Debug.LogError("SYNTHETIC_R2 invalid or mismatched clip, grip inhibited: "+e.Message);
            }
#endif
        }
        public bool Close()
        {
            if(!Enabled || times.Count==0) return false;
            double t=(UnityEngine.Time.realtimeSinceStartupAsDouble-start)*1000.0;
            if(t<0 || t>=times[times.Count-1]) return false;
            while(cursor+1<times.Count && times[cursor+1]<=t) cursor++;
            return t-times[cursor]<=250 && states[cursor];
        }
    }
}
