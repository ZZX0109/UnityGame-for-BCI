using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        ReachTrace reachTrace;

        // Observe the same deterministic InputSystem -> FixedUpdate -> Simulate ->
        // LateUpdate path. Recording never sends input or moves the camera or a prop.
        void BeginReachTrace(int steps,string group)
        {
            EndReachTrace();
            if(!string.IsNullOrEmpty(evidence))
                reachTrace=new ReachTrace(Path.Combine(evidence,"Reach",group+"-"+steps));
        }

        void TraceReachStep() => reachTrace?.Sample(room);

        void EndReachTrace()
        {
            var trace=reachTrace;
            reachTrace=null;
            if(trace==null)return;
            trace.Close();
            if(!room || string.IsNullOrEmpty(room.TrialFolder))return;
            room.FlushTrial();
            foreach(var path in Directory.GetFiles(room.TrialFolder))
            {
                string name=Path.GetFileName(path);
                if(name.EndsWith(".csv") || name.EndsWith(".json") || name.EndsWith(".ndjson"))
                    File.WriteAllText(Path.Combine(trace.folder,name),ReadLog(name));
            }
        }

        // Test-only introspection avoids extending the production/replay schema.
        // In particular PhysicalCup.Finish clears its binding but preserves the
        // rejected destination and lowering flag on the actual failure step.
        sealed class ReachTrace
        {
            static FieldInfo Field<T>(string name) =>
                typeof(T).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)
                ?? throw new MissingFieldException(typeof(T).Name,name);

            static readonly FieldInfo log=Field<WheelchairIndoor>("log"),tick=Field<TrialRecorder>("tick"),
                body=Field<PhysicalCup>("body"),destination=Field<PhysicalCup>("destination"),
                start=Field<PhysicalCup>("start"),level=Field<PhysicalCup>("level"),
                lifting=Field<PhysicalCup>("lifting"),descending=Field<PhysicalCup>("descending"),
                reach=Field<PhysicalCup>("reach");

            public readonly string folder;
            readonly StreamWriter frames;
            string previous;
            PhysicalCup task;
            Camera cam;

            internal ReachTrace(string folder)
            {
                this.folder=Directory.CreateDirectory(folder).FullName;
                frames=new StreamWriter(Path.Combine(folder,"steps.csv"));
                frames.WriteLine("trial_id,tick,t_us,x_m,z_m,yaw_deg,parked,docked,locked,authorized,dock_error_m,heading_error_deg,"+
                    "seat_m,table_m,reach_m,shoulder_x,shoulder_y,shoulder_z,eye_x,eye_y,eye_z,"+
                    "mouse_hit,stage,status,attempt,id,assigned_pad,over_pad,holding,placed,cup_sight,pad_sight,"+
                    "cup_x,cup_y,cup_z,cup_margin_m,grip_margin_m,cup_allowed,"+
                    "request_x,request_y,request_z,request_margin_m,request_grip_margin_m,request_allowed");
            }

            static string Point(Vector3 p) => FormattableString.Invariant($"{p.x:R},{p.y:R},{p.z:R}");
            static string NameOf(Transform t)=>t.name.Replace(',',' ').Replace('\n',' ').Replace('\r',' ');

            // The first camera ray hit, including cup/handle and pad geometry on layer 2.
            // This is a centre-ray diagnostic, not a test of eye tracking or occupancy.
            string Sight(Transform target)
            {
                if(!target || !target.gameObject.activeInHierarchy)return "";
                Vector3 pixel=cam.WorldToScreenPoint(target.position);
                if(pixel.z<=cam.nearClipPlane || !cam.pixelRect.Contains(pixel))return "outside_view";
                if(!Physics.Raycast(cam.ScreenPointToRay(pixel),out var hit,4,5,QueryTriggerInteraction.Ignore))return "no_hit";
                return hit.collider.transform.IsChildOf(target) ? "clear" : "blocked_by_"+NameOf(hit.collider.transform);
            }

            internal void Sample(WheelchairIndoor host)
            {
                var recorder=log.GetValue(host) as TrialRecorder;
                if(recorder==null)return;
                long step=(long)tick.GetValue(recorder)-1;
                if(step<0)return;
                long us=(long)Math.Round(step*(double)Time.fixedDeltaTime*1000000);
                var axle=host.Axle;
                var p=axle.position;
                var desk=host.Cup;
                var shoulder=axle.TransformPoint(E50Workspace.ShoulderLocal(host.profile));
                if(!cam)cam=Camera.main;
                if(host.AtTable && !task)task=host.transform.Find("Cup reference").GetComponent<PhysicalCup>();
                bool atTable=host.AtTable && task;
                string status=atTable?desk.Status:"";
                bool rejected=atTable && status=="out_of_reach" && previous!=status;
                bool active=atTable && (task.Busy || rejected);
                float limit=active?(float)reach.GetValue(task):host.tableReachMetres;
                var cameraPosition=cam.transform.position;
                frames.Write(FormattableString.Invariant($"{recorder.SessionId},{step},{us},{p.x:R},{p.z:R},{axle.eulerAngles.y:R},{host.Task.Parked},{host.Task.Docked},{host.AtTable},{host.Authorized},{host.Task.Distance:R},{host.Task.HeadingError:R},"));
                frames.Write(FormattableString.Invariant($"{host.profile.seatHeight:R},{host.profile.tableHeight:R},{limit:R},{Point(shoulder)},{Point(cameraPosition)},"));
                if(!atTable)
                {
                    frames.WriteLine(",drive,"+new string(',',20));
                    previous="";
                    return;
                }

                var cup=(Rigidbody)body.GetValue(task);
                int pad=desk.Multi?(desk.SelectedPad!=0?desk.SelectedPad:host.CandidatePad):2;
                var target=pad>0?desk.Pads[pad-1]:null;
                var ray=cam.ScreenPointToRay(Mouse.current.position.ReadValue());
                string hit=Physics.Raycast(ray,out var first,4,5,QueryTriggerInteraction.Ignore)?NameOf(first.collider.transform):"none";
                var source=host.CandidateCup>0?desk.Options[host.CandidateCup-1]:cup.transform;
                string stage=host.Choosing?"selection":"idle";
                if(active)
                    stage=status=="Settling"?"settle":(bool)descending.GetValue(task)?"lower":
                        (int)level.GetValue(task)==0?"grasp":(bool)lifting.GetValue(task)?"transport":"lift";
                int completed=desk.Batch?desk.CompletedCount:status=="placed"?1:0;
                frames.Write($"{hit},{stage},{status},{desk.Attempt},{task.Id},{desk.SelectedPad},{desk.PadAt(cup.position)},{desk.Holding},{completed},{Sight(source)},{Sight(target)},");
                string Margins(Vector3 centre)
                {
                    float a=limit-Vector3.Distance(centre,shoulder);
                    float b=limit-Vector3.Distance(centre+TableCup.GripOffset,shoulder);
                    return FormattableString.Invariant($"{Point(centre)},{a:R},{b:R},{desk.Reachable(centre,limit)}");
                }
                frames.Write(Margins(cup.position)+",");
                if(active)
                {
                    var request=(Vector3)destination.GetValue(task);
                    if(rejected && stage=="grasp" && previous!="Held" && previous!="Reaching")
                    {
                        // Initial clicks are validated before destination is assigned.
                        if(!desk.Aim(ray,out request)) { frames.WriteLine(",,,,,"); previous=status;return; }
                        request.y=((Vector3)start.GetValue(task)).y;
                    }
                    frames.WriteLine(Margins(request));
                }
                else frames.WriteLine(",,,,,");
                previous=status;
            }

            internal void Close() => frames.Dispose();
        }
    }
}
