using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        int approachSteps=387;
        int auditTick;
        StreamWriter approach;
        bool visiblePoint;
        string auditName;
        static readonly int[] Starts={385,386,387,388};
        Vector2 PadPointer(Transform pad,Vector2 centre,int slot)
        {
            if(!visiblePoint || slot!=2)return centre;
            var cam=Camera.main;
            return centre+(Vector2)(cam.WorldToScreenPoint(pad.position+Vector3.left*.012f)-cam.WorldToScreenPoint(pad.position))/Mathf.Clamp(Screen.height*.105f,48,140);
        }
        void RecordApproachFrame()
        {
            if(approach==null)return;
            auditTick++;
            var p=axle.position;
            approach.WriteLine(System.FormattableString.Invariant($"{auditTick},{auditTick*Time.fixedDeltaTime:R},{p.x:R},{p.z:R},{axle.eulerAngles.y:R},{room.Task.Distance:R},{room.Task.Docked},{room.AtTable},{room.Authorized},{room.Choosing},{room.CandidateCup},{room.CandidatePad},{room.Cup.Holding},{room.Cup.CompletedCount}"));
        }
        void RecordPadHit(int slot,Transform pad)
        {
            if(approach==null)return;
            var cam=Camera.main;
            var ray=cam.ScreenPointToRay(cam.WorldToScreenPoint(pad.position));
            bool found=Physics.Raycast(ray,out var hit,4,5,QueryTriggerInteraction.Ignore);
            string surface=found?hit.collider.name:"none";
            var pointer=(Ray)typeof(WheelchairIndoor).GetField("tablePointer",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(room);
            bool actual=Physics.Raycast(pointer,out var physical,4,5,QueryTriggerInteraction.Ignore);
            var wrist=cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            bool mouseHit=Physics.Raycast(wrist,out var mouseSurface,4,5,QueryTriggerInteraction.Ignore);
            var rest=pad.position;rest.y=room.Cup.RestY(rest);
            string line=System.FormattableString.Invariant($"{auditTick},{slot},{room.CandidatePad},{surface},{(found && hit.transform==pad && hit.normal.y>=.85f)},{room.Task.Docked},{room.Cup.Reachable(rest,room.tableReachMetres)},{(actual?physical.transform.name:"none")},{physical.normal.y:R},{(mouseHit?mouseSurface.transform.name:"none")},{room.Cup.Available(slot,true)},{Vector3.Angle(ray.direction,pointer.direction):R},{pointer.direction.x:R},{pointer.direction.y:R},{pointer.direction.z:R}");
#if UNITY_EDITOR
            File.AppendAllText(auditName+"/support.txt",slot+" "+pad.GetComponent<CupPadContact>().Diagnostic()+"\n");
#endif
            File.AppendAllText(auditName+"/pads.csv",line+"\n");
            Debug.Log("[E50 pad] "+approachSteps+" "+line);
            if(slot==2)CapturePose("Approach/"+Path.GetFileName(auditName)+"/pad-B",cam.transform.position,cam.transform.position+cam.transform.forward,false,cam.fieldOfView);
        }
        void RecordSupport(Transform pad)
        {
#if UNITY_EDITOR
            if(approach!=null) File.AppendAllText(auditName+"/support.txt",auditTick+" pre-lower "+pad.name+" "+pad.GetComponent<CupPadContact>().Diagnostic()+"\n");
#endif
        }
        sealed class ReachBoundary : System.Exception {}
        void CheckBoundary(Transform pad)
        {
            CheckRetryBoundary(pad);
            if(approach==null || room.Cup.Status!="out_of_reach")return;
            Assert.IsTrue(room.Task.Docked && !room.Authorized && !room.Cup.Holding);
            Assert.IsTrue(approachSteps==385 || approachSteps==388);
            Assert.AreSame(room.Cup.Pads[approachSteps==385?0:2],pad);
            Assert.AreEqual(approachSteps==385?0:1,room.Cup.CompletedCount);
            room.FlushTrial();
            var reason=ReadLog("events.csv").Split('\n').Single(line=>line.Contains(",cup_failed,"));
            StringAssert.Contains("out_of_reach;",reason);
            Assert.AreEqual(approachSteps==385?23179999L:35359999L,long.Parse(reason.Split(',')[1]));
            throw new ReachBoundary();
        }

        IEnumerator Probe(int steps,bool useVisible)
        {
            yield return LoadE50();
            approachSteps=steps; visiblePoint=useVisible; auditTick=0;
            auditName=Path.Combine(string.IsNullOrEmpty(evidence)?"BuildOutput/Wheelchair":evidence,"Approach",(visiblePoint?"visible-":"center-")+steps);
            Directory.CreateDirectory(auditName);
            File.WriteAllText(auditName+"/pads.csv","tick,slot,candidate,center_hit,center_clear,docked,reach_at_pad,input_hit,input_up,mouse_hit,available,angle_deg,dx,dy,dz\n");
            approach=new StreamWriter(auditName+"/frames.csv");
            approach.WriteLine("tick,end_s,x_m,z_m,yaw_deg,target_error_m,docked,table,authorized,choosing,cup,pad,holding,placed");
            try
            {
                BeginReachTrace(steps,useVisible?"visible":"batch");
                var route=RunMultiPad(false,true);
                bool boundary=false;
                while(true)
                {
                    try { if(!route.MoveNext())break; }
                    catch(ReachBoundary) { boundary=true;break; }
                    yield return route.Current;
                }
                Assert.AreEqual(steps==385 || steps==388,boundary);
                if(!boundary)Assert.AreEqual(1,room.DeparturesAfterTable);
                File.WriteAllText(auditName+"/outcome.txt",boundary?"out_of_reach":"three_placed_and_departed");
            }
            finally
            {
                EndReachTrace();
                approach?.Dispose(); approach=null;approachSteps=387; visiblePoint=false;
                room.FlushTrial();
                foreach(var f in Directory.GetFiles(room.TrialFolder))
                    File.WriteAllText(Path.Combine(auditName,Path.GetFileName(f)),ReadLog(Path.GetFileName(f)));
            }
        }
        [UnityTest]
        public IEnumerator E50CenterProbe([ValueSource(nameof(Starts))]int steps) => Probe(steps,false);
        [UnityTest] public IEnumerator E50SingleCupFromApproach([ValueSource(nameof(Starts))]int steps)
        {
            yield return LoadE50();
            approachSteps=steps;
            try { BeginReachTrace(steps,"single"); PhysicalCarryAndRedrive("placed"); }
            finally { approachSteps=387; EndReachTrace(); }
        }
        [UnityTest] public IEnumerator E50VisiblePointProbe() => Probe(386,true);
    }
}
