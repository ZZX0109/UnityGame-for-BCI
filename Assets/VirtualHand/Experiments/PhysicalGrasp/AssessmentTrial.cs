using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public enum FunctionTask { Touch, Blocks, Cylinder, Cup, Pour }
    public enum TestLane { Practice, Unassisted, Highlight }
    public enum TrialSource { Simulation, Replay, Live }

    // A request to close a hand is not a contact or a successful trial.
    public sealed partial class AssessmentTrial
    {
        [Serializable]
        public sealed class Row
        {
            public string beforeMm,afterMm,role,observedHand,receivedMl,spilledMl,bothSeconds;
            public int mask;
            public float fixedSeconds;
            public string schema="assessment/06.1", session, device, build, task, hand, lane, source,
                nature, assistance, clock="Unity.realtimeSinceStartupAsDouble", units="s,m,mm,mL",
                phase, quality, detail, gazeSource;
            public int trial, slot, retry, seq, objectId, step, validCount;
            public double time, elapsed;
            public bool autonomous,highlightShown;
        }

        public readonly FunctionTask Task;
        public readonly TestLane Lane;
        public readonly int Hand, Slot;
        public readonly double Limit;
        public bool Done {get;private set;}
        public bool Success {get;private set;}
        public bool Interrupted {get;private set;}
        public int ValidCount {get;private set;}
        public string Result {get;private set;}="Ready";
        public string LastEvent {get;private set;}="Ready";
        public bool Cued {get;private set;}
        public double CueTime {get;private set;}
        public bool Reached {get;private set;}
        public bool Touched {get;private set;}
        public bool HighlightShown=>row.highlightShown;
        public bool HasLook {get;private set;}
        public bool Lost {get;private set;}
        public int Step;
        public string GazeSource="Missing";
        readonly Row row;
        readonly Action<string> output;
        readonly HashSet<string> once=new HashSet<string>();
        double last;
        bool heldDuringTrial;
        public static Vector3 Offset(int slot,float range)
        {
            float distance=range*((slot%6)<3?.58f:1f);
            return Quaternion.Euler(0,(slot%3-1)*32,0)*Vector3.forward*distance;
        }
        public static int DiameterMm(int slot) => slot<5?40:slot<10?60:80;
        public static int Slots(FunctionTask task) => task==FunctionTask.Touch?18:task==FunctionTask.Cylinder?15:1;
        public AssessmentTrial(FunctionTask task,TestLane lane,int hand,int slot,int retry,
            string session,int trial,TrialSource source,double time,Action<string> output)
        {
            if(hand<0||hand>1||slot<0||slot>=Slots(task)) throw new ArgumentOutOfRangeException();
            Task=task; Lane=lane; Hand=hand; Slot=slot; this.output=output;
            Limit=task==FunctionTask.Touch?30:task==FunctionTask.Blocks && lane==TestLane.Practice?15:60;
            row=new Row{session=session,trial=trial,slot=slot+1,retry=retry,task=task.ToString(),
                hand=task==FunctionTask.Pour?"Both":hand==0?"Left":"Right",lane=lane.ToString(),
                source=source.ToString(),assistance=lane==TestLane.Highlight?"GazeHighlight":
                    task==FunctionTask.Cylinder && lane==TestLane.Practice?"PracticeCurlAvailable":"None",
                nature="Derived",device=Application.platform+"/"+SystemInfo.deviceModel,
                build="06.1/"+Application.version+"/"+Application.unityVersion+"/"+Application.buildGUID};
            Event(time,"Ready");
        }
        public void Event(double time,string phase,string detail="",int id=0,string quality="OK")
        {
            if(Done) return;
            if(time<last||double.IsNaN(time)||double.IsInfinity(time)) throw new ArgumentException("invalid trial clock");
            last=time;
            if(phase=="Hold") heldDuringTrial=true;
            if(phase!="Depth"&&phase!="GazeAvailable") LastEvent=phase;
            row.validCount=ValidCount; row.time=time; row.elapsed=Cued?time-CueTime:0; row.seq++; row.phase=phase;
            row.quality=quality; row.detail=detail; row.objectId=id; row.step=Step; row.gazeSource=GazeSource;
            // No approved human measurement path exists in the desktop lab.
            row.autonomous=false;
            output(JsonUtility.ToJson(row));
        }
        public void Cue(double time,string parameters)
        {
            if(Cued||Done) return;
            CueTime=time; Cued=true; Event(time,"Cue",parameters,0,"Preset");
        }
        public void Once(double time,string phase,string detail="",int id=0,string quality="OK")
        {
            if(once.Add(phase)) Event(time,phase,detail,id,quality);
        }
        public bool Tick(double time,bool tracked)
        {
            if(Done||!Cued) return false;
            if(Lost==tracked)
            {
                Lost=!tracked;
                if(Lost) Interrupted=true;
                Event(time,Lost?"TrackingLost":"TrackingRecovered","",0,Lost?"Missing":"OK");
            }
            if(time-CueTime>=Limit)
            {
                if(Task==FunctionTask.Blocks) End(time,"TimeUp",ValidCount>0);
                else End(time,"Timeout",false);
                return false;
            }
            return tracked;
        }
        public void MarkHighlight(double time,int id)
        {
            if(Lane!=TestLane.Highlight||Done) return;
            row.highlightShown=true; Once(time,"Highlight","",id);
        }
        public void Look(double time,bool correct,int id,string source)
        {
            if(!Cued||Done||Lost || (source!="OpenXREye"&&source!="SimulatedMouse")) return;
            GazeSource=source;
            if(correct&&source=="OpenXREye") HasLook=true;
            if(source=="SimulatedMouse"){Once(time,correct?"SimulatedLook":"SimulatedWrongLook",source,id,"Simulated");return;}
            Once(time,correct?"FirstLook":"WrongLook",source,id);
        }
        public void Reach(double time,float displacement)
        {
            if(!Reached && displacement>=.012f){Reached=true;Event(time,"Reach");}
        }
        public void Touch(double time,float displacement,bool contact,bool opposite)
        {
            if(!Tick(time,true)) return;
            if(opposite){Event(time,"WrongHand");End(time,"WrongHand",false);return;}
            Reach(time,displacement);
            if(!Touched && contact && Reached){Touched=true;Event(time,"Contact");}
            if(Touched && !contact && displacement<=.009f)
            {
                Event(time,"Return"); End(time,"Returned",true);
            }
        }
        static string Number(float value)=>float.IsNaN(value)||float.IsInfinity(value)?"":value.ToString("F5",CultureInfo.InvariantCulture);
        public void Depth(double time,int id,int h,string role,int mask,float before,float after,float dt)
        {
            row.beforeMm=Number(before*1000); row.afterMm=Number(after*1000);
            row.role=role;row.mask=mask;row.observedHand=h==0?"Left":"Right";row.fixedSeconds=dt;
            Event(time,"Depth","",id,row.beforeMm==""||row.afterMm==""?"Missing":"OK");
            row.beforeMm=row.afterMm=row.role=row.observedHand="";row.mask=0;row.fixedSeconds=0;
        }
        double priorPour=-1,seconds;
        bool priorSupport;
        public void Pour(double time,float received,float spilled,bool supported,bool interrupted,bool success)
        {
            if(!Cued || Done || Lost || Task!=FunctionTask.Pour) return;
            if(!(received>=0 && spilled>=0 && float.IsFinite(received) && float.IsFinite(spilled)))
            {
                Interrupted=true;
                End(time,"InvalidVolume",false);
                return;
            }
            if(interrupted) Interrupted=true;
            if(priorPour>=0&&supported&&priorSupport&&!Interrupted&&time-priorPour<.5) seconds+=time-priorPour;
            priorSupport=supported;priorPour=time;
            row.receivedMl=Number(received);row.spilledMl=Number(spilled);row.bothSeconds=Number((float)seconds);
            if(interrupted) Once(time,"PourInterrupted","",0,"Invalid");
            if(success && !Interrupted && supported) End(time,"PourComplete",true);
        }
        public void End(double time,string result,bool passed)
        {
            if(Done) return;
            RecordCylinderMiss(time);
            if(!HasLook) Event(time,GazeSource!="OpenXREye"?"LookMissing":"NoCorrectLook","",0,GazeSource=="OpenXREye"?"Observed":"Missing");
            if(HasLook && Task!=FunctionTask.Touch && !heldDuringTrial)
                Event(time,"LookWithoutHold");
            if(result=="Stopped"||result=="Retry"||result=="SourceChanged"||result=="SetupFailed") Interrupted=true;
            Success=passed&&!Interrupted;
            if(Task!=FunctionTask.Blocks) ValidCount=Success?1:0;
            if(Interrupted) ValidCount=0;
            Result=result;
            Event(time,"End",result,0,Interrupted?"Interrupted":Success?"Pass":"Fail");
            Done=true;
        }
    }

    // One stream per anonymous session, one final row per attempt. No names, raw eye rays or EEG.
    internal sealed class AssessmentJournal : IDisposable
    {
        public readonly string Session=Guid.NewGuid().ToString("N");
        public readonly string Folder;
        readonly StreamWriter stream;
        StreamWriter wrist;
        int sequence,point;
        [Serializable] sealed class WristSample
        {
            public string session,hand;
            public int trial,seq,step;
            public double time;
            public bool valid;
            public float[] p_m=new float[3];
        }
        readonly WristSample sample=new WristSample();
        public bool RecordMotion=>wrist!=null;
        public void Sample(double time,int step,int side,Transform model,bool tracked)
        {
            if(wrist==null)return;
            var p=model?model.position:Vector3.zero;
            sample.session=Session;sample.trial=sequence;sample.time=time;sample.step=step;
            sample.seq=point;sample.hand=side==0?"L":"R";
            sample.valid=model&&tracked&&float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
            var values=sample.p_m;
            if(sample.valid){values[0]=p.x;values[1]=p.y;values[2]=p.z;}
            else sample.p_m=null;
            try{wrist.WriteLine(JsonUtility.ToJson(sample));}
            catch(IOException e){Debug.LogError("Wrist trace interrupted "+e.Message);wrist=null;}
            finally{sample.p_m=values;}
            if(side==1)point++;
        }
        readonly List<string> summaryRows=new List<string>();
        public AssessmentJournal()
        {
            Folder=Path.Combine(Application.persistentDataPath,"Assessment06",Session);
            Directory.CreateDirectory(Folder);
            if(Environment.GetEnvironmentVariable("NL06_MOTION")=="1")
            {
                try{wrist=new StreamWriter(new FileStream(Path.Combine(Folder,"wrist.ndjson"),FileMode.CreateNew,FileAccess.Write,FileShare.Read));}
                catch(IOException e){Debug.LogWarning("No wrist trace "+e.Message);}
            }
            stream=new StreamWriter(new FileStream(Path.Combine(Folder,"events.ndjson"),FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        }
        public AssessmentTrial Start(FunctionTask task,TestLane lane,int hand,int slot,int retry,TrialSource source,double now)
        {
            point=0;
            return new AssessmentTrial(task,lane,hand,slot,retry,Session,++sequence,source,now,
                Save);
        }
        void Save(string line)
        {
            stream.WriteLine(line);
            if(!line.Contains("\"phase\":\"Depth\"")) summaryRows.Add(line);
        }
        public void Export()
        {
            stream.Flush();
            if(wrist!=null)try{wrist.Flush();}catch(IOException e){Debug.LogError(e.Message);wrist=null;}
            using var csv=new StreamWriter(Path.Combine(Folder,"attempts.csv"));
            csv.WriteLine("session,trial,task,hand,lane,source,slot,retry,gaze,highlightShown,firstLookS,reachS,contactS,holdS,moveS,releaseS,returnS,elapsedS,result,quality,validCount,receivedMl,spilledMl,bothSeconds,autonomous");
            var times=new Dictionary<string,string>();
            foreach(var line in summaryRows)
            {
                var r=JsonUtility.FromJson<AssessmentTrial.Row>(line);
                string seconds=r.elapsed.ToString("F5",CultureInfo.InvariantCulture);
                if(r.phase=="Ready") times.Clear();
                if(!times.ContainsKey(r.phase)) times[r.phase]=seconds;
                if(r.phase!="End") continue;
                string At(string phase)=>times.TryGetValue(phase,out var value)?value:"";
                csv.WriteLine(string.Join(",",r.session,r.trial,r.task,r.hand,r.lane,r.source,r.slot,r.retry,
                    r.gazeSource,r.highlightShown,At("FirstLook"),At("Reach"),At("Contact"),At("Hold"),At("Move"),At("Release"),
                    At("Return"),seconds,r.detail,r.quality,r.validCount,r.receivedMl,r.spilledMl,r.bothSeconds,false));
            }
        }
        public void Dispose(){stream.Dispose();wrist?.Dispose();}
    }
}
