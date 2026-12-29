using System;
using System.Collections.Generic;
using System.IO;
using Neuralife.XR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.Wheelchair
{
    public sealed partial class WheelchairIndoor
    {
        static string nextModel;
        public static void ChooseNextDesktop(bool e50) => nextModel=e50?"E50":"Orbit";
        public static void CancelDesktopSelection() => nextModel=null;
        [Tooltip("E50 only. This maps XR input independently of the right armrest and the right pointer used for table tasks.")]
        [SerializeField] bool e50UseRightThumbstick;
        bool switchingVehicle, coasting;
        GUIStyle vehicleLabel, vehicleTitle;
        public bool CanSwitchVehicle => !switchingVehicle && replayState==null && !AtTable &&
            !confirm && !park && !driver.Holding && !drive.Authorized && !coasting &&
            stick.sqrMagnitude <= profile.deadzone*profile.deadzone;

        public bool SwitchVehicle()
        {
            var scene=gameObject.scene;
            if (!CanSwitchVehicle || scene.buildIndex<0 || scene.name!="WheelchairIndoor") return false;
            nextModel=profile.IsE50?"Orbit":"E50";
            log?.Event("vehicle_change",nextModel);
            FlushTrial();
            switchingVehicle=true;
            SceneManager.LoadSceneAsync(scene.buildIndex,LoadSceneMode.Single);
            return true;
        }

        public bool TryGear(int gear)
        {
            if (!profile.IsE50 || !CanSwitchVehicle || gear<1 || gear>5) return false;
            profile.gear=gear;
            log?.Event("gear",gear.ToString());
            return true;
        }

        void ChooseProfile()
        {
            var args=Environment.GetCommandLineArgs();
            string model=nextModel;
            nextModel=null;
#if UNITY_EDITOR
            if(model==null && UnityEditor.SessionState.GetBool("Neuralife.E50Once",false))
            {
                UnityEditor.SessionState.EraseBool("Neuralife.E50Once");
                model="E50";
            }
#endif
            if(model==null && Array.IndexOf(args,"--e50")>=0) model="E50";
            int index=Array.IndexOf(args,"--wheelchair-replay");
            if(!PicoXR.Requested && index>=0 && index+1<args.Length) replayFolder=args[index+1];
            if(!PicoXR.Requested && !string.IsNullOrWhiteSpace(replayFolder))
            {
                try
                {
                    var snapshot=TrialReplay.ReadProfile(replayFolder);
                    if(snapshot.IsE50)
                    {
                        profile=WheelchairProfile.E50Preview();
                        profile.gear=snapshot.gear;
                        if(snapshot.xrStick=="right") profile.xrStick="right";
                    }
                    else profile=new WheelchairProfile();
                }
                catch(Exception e){ Debug.LogWarning("Replay setup: "+e.Message); }
                return; // BeginReplay will independently validate the full session.
            }
            if(model=="E50") profile=WheelchairProfile.E50Preview();
            if(profile.IsE50 && e50UseRightThumbstick)profile.xrStick="right";
            if(model=="Orbit") profile=new WheelchairProfile();
        }

        string VehicleHint => (profile.IsE50?"E50 PREVIEW / UNCALIBRATED   G"+profile.gear:"ORBIT")+
            (CanSwitchVehicle?"   Y+trigger: new chair"+(profile.IsE50?"   Y+X: gear":""):"");

        [Serializable]
        class Summary
        {
            public string vehicle,source,trial,first_hit,drive_input,last_cup;
            public int cup_placements,failed_cup_attempts,table_entries,regrips,departures,interruptions;
            public bool reached_dock,has_park;
            public float path_m,park_error_m,park_yaw_error_deg;
        }
        readonly Summary summary=new Summary();
        bool afterTable,waitingForMotion,lastValid,previousTable;
        readonly List<Vector3> trail=new List<Vector3>();
        Vector3 lastPoint;
        public string FirstContact=>Task.FirstHit;
        public int DeparturesAfterTable=>summary.departures;
        public int RegripsAfterTable=>summary.regrips;
        public int TableEntries=>summary.table_entries;

        void ObserveTrial(DriveSample sample,bool prior,float speed,float dt)
        {
            if(!profile.IsE50)return;
            if (trail.Count==0 || (Axle.position-lastPoint).sqrMagnitude>.0016f)
            {
                lastPoint=Axle.position;
                if(trail.Count>=4096) trail.RemoveRange(0,512);
                trail.Add(lastPoint);
            }
            summary.path_m+=Mathf.Abs(speed)*dt;
            summary.first_hit=Task.FirstHit;
            if(sample.Valid && sample.Park)
            {
                summary.has_park=true;
                summary.park_error_m=Task.Distance;
                summary.park_yaw_error_deg=Task.HeadingError;
            }
            summary.reached_dock|=Task.Docked;
            if(!sample.Valid && lastValid)summary.interruptions++;
            lastValid=sample.Valid;
            if(AtTable)
            {
                if(!previousTable)summary.table_entries++;
                if(!External)summary.last_cup=Cup.Status;
            }
            if(previousTable && !AtTable)afterTable=true;
            previousTable=AtTable;
            if(afterTable && !prior && drive.Authorized)
            {
                if(driver.Holding && InputEvidence=="AssistedHold") summary.regrips++;
                afterTable=false;
                waitingForMotion=true;
            }
            if(waitingForMotion && drive.Authorized && Mathf.Abs(speed)>.0001f)
            {
                summary.departures++;
                waitingForMotion=false;
                log.Event("post_table_motion",InputEvidence);
            }
        }

        void WriteSummary()
        {
            if(!profile.IsE50 || log==null)return;
            summary.source=replay==null?"simulated":"replay";
            summary.vehicle=profile.modelId+" / "+profile.revision;
            summary.trial=Path.GetFileName(log.Folder);
            summary.cup_placements=log.Placements;
            summary.failed_cup_attempts=log.FailedAttempts;
            summary.drive_input=InputDevice;
            File.WriteAllText(Path.Combine(log.Folder,"summary.json"),JsonUtility.ToJson(summary,true));
        }

        void DrawTrail()
        {
            if (Event.current.type!=EventType.Repaint || !profile.IsE50 || trail.Count<2) return;
            var color=GUI.color;var matrix=GUI.matrix;
            GUI.color=new Color(.04f,.93f,.8f,.92f);
            Vector2 Project(Vector3 v) { var point=view.WorldToScreenPoint(v+Vector3.up*.01f);return new Vector2(point.x,Screen.height-point.y); }
            var start=Project(trail[0]);
            for(int i=1;i<trail.Count;i++)
            {
                var end=Project(trail[i]);
                var d=end-start;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,start);
                GUI.DrawTexture(new Rect(start.x,start.y-1,d.magnitude+1,2),Texture2D.whiteTexture);
                GUI.matrix=matrix;start=end;
            }
            GUI.color=color;
        }

        void VehiclePanel()
        {
            if(TopView) DrawTrail();
            if(vehicleLabel==null)
            {
                Font font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei"},16);
                if(!font)font=Resources.Load<Font>("Fonts/NotoSansCJK_Subset");
                vehicleLabel=new GUIStyle(GUI.skin.label){font=font,fontSize=14,alignment=TextAnchor.MiddleLeft};
                vehicleTitle=new GUIStyle(vehicleLabel){fontSize=17,fontStyle=FontStyle.Bold};
            }
            bool e=profile.IsE50;
            float w=Mathf.Min(310,Screen.width-24), left=Screen.width-w-12, top=Screen.width<770?215:12;
            bool metrics=e && (TopView || Perspective==ViewMode.Mechanism || Task.Parked);
            var enabled=GUI.enabled;
            var old=GUI.color;
            GUI.color=new Color(.038f,.078f,.124f,.93f);
            GUI.DrawTexture(new Rect(left,top,w,82+(metrics?65:0)),Texture2D.whiteTexture);
            GUI.color=e?new Color(1,.77f,.35f):new Color(.44f,.9f,.85f);
            GUI.DrawTexture(new Rect(left,top,4,82+(metrics?65:0)),Texture2D.whiteTexture);
            GUI.Label(new Rect(left+14,top+6,w-16,24),e?"E50  预览 · 未标定":"ORBIT   /   模拟驾驶",vehicleTitle);
            GUI.color=old;
            GUI.enabled=enabled && CanSwitchVehicle;
            if(GUI.Button(new Rect(left+14,top+38,126,30),e?"F6    Orbit":"F6    E50"))SwitchVehicle();
            if(e)
            {
                if(GUI.Button(new Rect(left+151,top+38,31,30),"−"))TryGear(profile.gear-1);
                GUI.enabled=enabled;
                GUI.Label(new Rect(left+190,top+38,70,30),"档位  "+profile.gear,vehicleLabel);
                GUI.enabled=enabled && CanSwitchVehicle;
                if(GUI.Button(new Rect(left+w-44,top+38,30,30),"+"))TryGear(profile.gear+1);
            }
            else GUI.Label(new Rect(left+153,top+38,150,30),"切换后从起点开始",vehicleLabel);
            GUI.enabled=enabled;
            if(!metrics)return;
            string first=Task.FirstHit??"—";
            GUI.Label(new Rect(left+14,top+73,w-18,24), Task.TableClear
                ? $"过门余量 {Task.DoorClearance*100:F1} cm    首碰 {first}":"桌边仍有干涉",vehicleLabel);
            GUI.Label(new Rect(left+14,top+94,w-18,24),summary.has_park?
                $"停车偏差 {summary.park_error_m*100:F1} cm   航向 {summary.park_yaw_error_deg:F1}°":"尚未驻车",vehicleLabel);
            GUI.Label(new Rect(left+14,top+115,w-18,24),$"{(replay==null?"仿真":"回放")}   重新握杆 {summary.regrips}    再次行驶 {summary.departures}",vehicleLabel);
        }
    }
}
