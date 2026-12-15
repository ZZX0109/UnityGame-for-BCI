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
            _suite.LidLiftedOff || _suite.TrayDelivered || _suite.SliceThicknessesM.Count!=0);
        public bool HasAnyBinding=>lab && lab.executor && lab.executor.ActiveBindingCount!=0;
        public bool FreeCup { get; private set; }
        bool _paired;
        ulong _generation;
        Vector3 _center,_baseline;
        Pose _owner;
        Rect _window=new Rect(0,12,470,150);
        string _error="";
        void Awake()
        {
            if(!lab) lab=GetComponent<PhysicalGraspLabDriver>();
            _window.x=Mathf.Max(12,Screen.width-_window.width-12);
        }

        public bool BeginTask(BilateralTaskId id,bool freeCup=false)
        {
            if(!lab || !deskTable || !Enum.IsDefined(typeof(BilateralTaskId),id)) return false;
            if(lab.ManualMode) lab.UsePresetMode();
            FreeCup=freeCup;
            _suite=new BilateralTaskSuite(deskTable,Debug.Log) { SimDeltaTime=Time.fixedDeltaTime };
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
            lab.ManualStepCompleted+=Observe;
            lab.ManualStopping+=Clear;
            return true;
        }

        public void RestartTask() => BeginTask(Selected,FreeCup);
        void Clear()
        {
            lab.ManualStepCompleted-=Observe;
            lab.ManualStopping-=Clear;
            _paired=FreeCup=leftGrip=rightGrip=false;
            _suite?.DestroyAll();
            _suite=null;
        }
        void OnDisable() { if(_suite!=null && lab) lab.UsePresetMode(); }

        void Observe(PhysicalGraspLabDriver source)
        {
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
        void DrawMenu(int id)
        {
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Free cup")) BeginTask(BilateralTaskId.PourMilk,true);
            foreach(BilateralTaskId task in Enum.GetValues(typeof(BilateralTaskId)))
                if(GUILayout.Button(task.ToString())) BeginTask(task);
            GUILayout.EndHorizontal();
            if(_suite!=null)
            {
                GUILayout.Label(!lab.ManualContactReady?"Waiting for fresh arm input":FreeCup?"Free cup 601":_suite.StatusLine);
                GUILayout.BeginHorizontal();
                var intent=lab.contactDriver.ManualIntent;
                intent[0]=GUILayout.Toggle(intent[0],"Left grip input");
                intent[1]=GUILayout.Toggle(intent[1],"Right grip input");
                if(GUILayout.Button("Reset")) RestartTask();
                if(GUILayout.Button("Exit")) lab.UsePresetMode();
                GUILayout.EndHorizontal();
            }
            else GUILayout.Label(_error);
            GUI.DragWindow();
        }
    }
}
