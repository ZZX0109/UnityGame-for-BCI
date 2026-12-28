using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;

namespace Neuralife.G2
{
    [Serializable] public class Annotation
    {
        public string eventId,kind,source,clock,trial;
        public double time;
        public int item;
        public Annotation Copy()=>(Annotation)MemberwiseClone();
        public bool Valid()=>double.IsFinite(time) && time>=0 &&
            (kind=="select"||kind=="confirm"||kind=="open"||kind=="close"||kind=="rest") &&
            !string.IsNullOrWhiteSpace(source)&&!string.IsNullOrWhiteSpace(trial)&&
            !string.IsNullOrWhiteSpace(clock)&&!string.IsNullOrWhiteSpace(eventId);
    }

    [Serializable] public class Row
    {
        public int version=2;
        public int segment;
        public string boundary="";
        public string geometry="TianGong-01adf773-SI-1";
        public string session,code,inputHash,external;
        public Annotation[] annotations=Array.Empty<Annotation>();
        public Sample input;
        public Calibration calibration;
        public Target target;
        public Feedback feedback;
        public R2Response glove;
        public Setup setup;
        public bool optimize;
        public MotionFrame motion;
        public SolidFrame solid;
    }

    public class Session
    {
        public readonly Mechanism model;
        public readonly Retarget map;
        public readonly Bench bench;
        public string external="";
        readonly R2GloveBench gloveBench=new R2GloveBench();
        readonly List<Annotation> pending=new List<Annotation>();
        int segment;
        bool hadFrame,interrupted;
        string previousSource;
        double previousTime;
        public Session(Mechanism m){model=m;map=new Retarget(m);bench=new Bench(m);}
        public void Mark(double time,string action,int id)
        {
            Mark(new Annotation{eventId=Guid.NewGuid().ToString("N"),kind=action,time=time,item=id,
                source="external",clock="session_seconds",trial="local"});
        }
        public void Mark(Annotation e)
        {
            if(e==null||!e.Valid())throw new ArgumentException("Invalid annotation");
            pending.Add(e.Copy());
            external+=FormattableString.Invariant($"{e.time:R}/{e.kind}/{e.item} ");
        }
        static Sample Copy(Sample s)=>new Sample{source=s.source,side=s.side,time=s.time,frame=s.frame,
            mirror=s.mirror,fault=s.fault,intentSource=s.intentSource,intentCommand=s.intentCommand,manual=s.manual?.ToArray(),leftJoints=s.leftJoints?.ToArray(),
            points=s.points?.ToArray(),valid=s.valid?.ToArray()};
        public Row Recompute(Row recorded,bool optimize)
        {
            if(!recorded.calibration.Validate(recorded.input.source,out var why))throw new InvalidDataException(why);
            map.cal=recorded.calibration.Copy();
            var r=Run(recorded.input,recorded.input.time,optimize,recorded.setup);
            // Historical annotations are copied only. Never dispatch them through Mark or a control channel.
            r.annotations=(recorded.annotations??Array.Empty<Annotation>()).Select(e=>e.Copy()).ToArray();
            r.external=recorded.external;
            return r;
        }
        public Row Run(Sample s,double now,bool optimize,Setup config)
        {
            if(s==null||!double.IsFinite(s.time)||s.time<0)throw new ArgumentException("sample clock");
            bool changed=hadFrame && s.source!=previousSource;
            double priorTime=previousTime;
            bool gap=hadFrame && s.time-previousTime>.150000001;
            bool order=hadFrame&&!changed&&s.time<=previousTime;
            string boundary=changed?"source":gap?"gap":order?"order":interrupted?"resume":"";
            if(changed)map.Reset();
            var x=map.Map(s,now,optimize);
            bool lost=!x.valid||config.offline;
            if(boundary!=""||lost)
            {
                bench.ResetSegment();
                if(!interrupted)segment++;
                if(boundary==""||lost)boundary=config.offline?"offline":x.reason;
            }
            if(!order){previousTime=s.time;previousSource=s.source;hadFrame=true;}
            interrupted=lost;
            // Integrate missing 40 Hz intervals without contact commands. The
            // interrupted arm cannot resume from a stale target.
            if(config.arm&&gap)
            {
                var idle=config.Copy();idle.offline=true;
                int skipped=Math.Min(400,(int)Math.Round((s.time-priorTime)*40)-1);
                for(int i=1;i<=skipped;i++)bench.Tick(x,priorTime+.025*i,idle);
                bench.ResetSegment();
            }
            var f=bench.Tick(x,s.time,config);
            bool intent=!string.IsNullOrEmpty(s.intentSource) && s.source=="MANUAL";
            var glove=intent?gloveBench.Tick(s.time,s.intentCommand,31,!lost&&f.valid):null;
            var r=new Row{version=config.arm?7:config.arena==Arena.Adaptive?6:FingerWalk.Active(config.arena)?5:config.arena!=Arena.None?4:config.movable?3:2,solid=bench.Solid,motion=bench.Motion,segment=segment,boundary=boundary,input=Copy(s),target=x,feedback=f,glove=glove,
                setup=config.Copy(),calibration=map.cal.Copy(),external=external,annotations=pending.ToArray(),optimize=optimize};
            pending.Clear();external="";return r;
        }
    }
    public static class Recording
    {
        [Serializable] class DB {public double time;public float[] leftJoints;}
        [Serializable] class Old {public string side,source;public int frame;public double time,receivedTime;public Pose[] tracked;public bool[] valid;}
        public static string[] Files={"rest","thumb","index","cylindrical_grip","lateral_grip","tripod_grip"};
        public static int[] Frames={320,258,320,288,268,296};
        public static Sample[] Mirror(string text,bool enabled)
        {
            if(!enabled)throw new InvalidOperationException("left mirror disabled");
            int i=0;
            return text.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Where(x=>x.Trim().Length>0).Select(line=>{
                var v=JsonUtility.FromJson<DB>(line);
                if(Math.Abs(v.time-i*.025)>.00001||v.leftJoints?.Length!=20)throw new InvalidDataException();
                return new Sample{source="DB8_LEFT_MIRRORED",side="Left",time=v.time,frame=i++,mirror=true,leftJoints=v.leftJoints};
            }).ToArray();
        }
        public static Sample[] Contact(string path)
        {
            var samples=new List<Sample>();Old prev=null;
            foreach(string line in File.ReadLines(path))
            {
                var x=JsonUtility.FromJson<Old>(line);
                if((x.side!="Left"&&x.side!="Right")||x.tracked?.Length!=26||x.valid?.Length!=26||
                    !double.IsFinite(x.time)||!double.IsFinite(x.receivedTime)||x.time<0)throw new InvalidDataException("schema");
                if(prev==null){prev=x;continue;}
                if(x.side==prev.side||x.frame!=prev.frame||Math.Abs(x.time-prev.time)>.0001)throw new InvalidDataException("unpaired");
                var r=x.side=="Right"?x:prev;
                if(samples.Count>0&&(samples.Last().frame>=r.frame||samples.Last().time>=r.time))throw new InvalidDataException("sequence");
                samples.Add(new Sample{frame=r.frame,time=r.time,side=r.side,source=r.source=="SYNTHETIC_CONTACT"?"SYNTHETIC_CONTACT":"CONTACT_IMPORT",valid=r.valid,
                    fault=r.receivedTime<0||r.receivedTime>0&&(r.receivedTime>r.time||r.time-r.receivedTime>.15)?"age":"",
                    points=r.tracked.Select(a=>a.position).ToArray()});prev=null;
            }
            if(prev!=null||samples.Count==0)throw new InvalidDataException("missing pair");
            return samples.ToArray();
        }
        public static string InputHash(Sample sample)
        {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(sample)))).Replace("-","").ToLowerInvariant();
        }
        public static string Digest(string file)
        {
            using(var sha=SHA256.Create())using(var stream=File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }
        static bool ZoneValid(Zone z,bool online)
        {
            if(z==null||!float.IsFinite(z.level)||!float.IsFinite(z.seconds)||z.seconds<0)return false;
            if(!z.valid)return z.state=="missing"&&z.level==0&&z.seconds==0&&!z.hasNormal&&!z.hasShear&&!z.hasDirection&&!z.hasProximity;
            if(!online||z.level<0||z.level>1||z.hasNormal&&!float.IsFinite(z.normal)||
               z.hasShear&&!float.IsFinite(z.shear)||z.hasDirection&&!float.IsFinite(z.direction)||
               z.hasProximity&&!float.IsFinite(z.proximity))return false;
            return z.level>0?(z.state=="start"||z.state=="hold")&&z.seconds>0:
                (z.state=="release"||z.state=="idle")&&z.seconds==0;
        }
        public static void Validate(Row r,Mechanism model,double prev)
        {
            if(r==null||(r.version!=1&&r.version!=2&&r.version!=3&&r.version!=4&&r.version!=5&&r.version!=6&&r.version!=7)||r.input==null||string.IsNullOrEmpty(r.input.source)||
               r.input.time<0||!double.IsFinite(r.input.time)||r.input.time<=prev||r.feedback?.zones?.Length!=8||
               r.target==null||r.setup==null||r.calibration==null)throw new InvalidDataException("schema/order");
            if(!r.calibration.Validate(r.input.source,out var reason))throw new InvalidDataException(reason);
            var x=r.target;var y=r.feedback;var a=r.setup;
            if((x.valid?!model.Legal(x.q):x.q?.Length>0)||(y.valid?!model.Legal(y.q):y.q?.Length>0)||
               !double.IsFinite(y.stamp)||y.valid&&(y.stamp<0||y.stamp>r.input.time+.0001||r.input.time-y.stamp>.150000001)||
               !y.valid&&(y.bilateral||y.arrived||y.tripod||y.wrapContact)||
               y.zones.Any(z=>!ZoneValid(z,y.valid))||
               y.bilateral&&!(y.zones[0].level>0&&y.zones[1].level>0)||
               y.tripod&&!(y.bilateral&&y.zones[0].level>0&&y.zones[1].level>0&&y.zones[2].level>0))
                throw new InvalidDataException("feedback validity/time/zone mismatch");
            if(r.version>=2&&(y.contacts==null||y.contacts.Length!=(ContactGeometry.Wrap(a)?38:8)||
               y.contacts.Any(c=>c==null||!y.valid&&c.valid||c.touching&&!c.valid||
                   !Retarget.Finite(c.center)||!Retarget.Finite(c.point)||!Retarget.Finite(c.normal)||
                   !float.IsFinite(c.radius)||c.radius<=0||!float.IsFinite(c.facing)||!float.IsFinite(c.gap)||
                   !float.IsFinite(c.candidateGap)||!float.IsFinite(c.compression))))
                throw new InvalidDataException("contact geometry");
            if(!(a.thickness>0&&a.thickness<=.5f&&a.delay>=0&&a.delay<=2&&a.rate>=0&&a.rate<=20&&a.baseline>=0&&a.baseline<=1)||
               !Enum.IsDefined(typeof(Fixture),a.fixture)||a.probe<0||a.probe>=8||a.dropEvery<0||
               r.version>=2&&(!(a.diameter>0&&a.diameter<=.5f)||!float.IsFinite(a.eccentricity)))
                throw new InvalidDataException("fixture");
            if((r.version==7)!=a.arm||a.arm&&!ArmRecord.Valid(r))throw new InvalidDataException("arm model or FK");
            if(r.version>=4?((r.version>=6)!=(a.arena==Arena.Adaptive)||(r.version==5)!=FingerWalk.Active(a.arena)||!DexterityWorld.Legal(a)||r.solid==null||!r.solid.Valid(a)||r.solid.ground!=y.supported||
                r.input.source!="MANUAL"||r.input.manual?.Length!=13||!model.Legal(r.input.manual)||!y.valid&&r.solid.mask!=0):a.arena!=Arena.None)
                throw new InvalidDataException("rigid body frame");
            if(r.version==3?(!MotionFrame.Legal(a)||r.motion==null||!r.motion.Valid(y,x,a)):a.movable)
                throw new InvalidDataException("motion frame");
            if(r.annotations!=null&&r.annotations.Any(e=>e==null||!e.Valid()))throw new InvalidDataException("annotation");
        }
        public static Row[] Load(string path,Mechanism model)
        {
            double prev=-1;Row previous=null;
            var rows=File.ReadLines(path).Select(line=>{
                var r=JsonUtility.FromJson<Row>(line);
                if(r?.version==1 && r.setup!=null)r.setup.diameter=.038f;
                Validate(r,model,prev);
                if(r.version>=6||previous?.version>=6)
                {
                    var a=r.setup;
                    if(previous==null)
                    {
                        if(a.arm&&!ArmRecord.Initial(r)||r.input.frame!=0||Math.Abs(r.input.time)>1e-7||
                            (r.solid.item.p-AdaptiveGrip.Position(a)).magnitude>.0001f)
                            throw new InvalidDataException("Invalid adaptive start");
                    }
                    else if(r.version!=previous.version||previous.session!=r.session||
                        previous.setup.profile!=a.profile||previous.setup.diameter!=a.diameter||
                        !previous.setup.spawn.Equals(a.spawn)||previous.setup.heading!=a.heading||
                        previous.setup.mass!=a.mass||previous.setup.barrier!=a.barrier||
                        previous.input.frame+1!=r.input.frame||(a.arm?!ArmRecord.Continuous(previous,r):
                        Math.Abs(r.input.time-prev-.025)>1e-6||Quaternion.Angle(r.solid.wristQ,previous.solid.wristQ)>1.64f||
                        (r.solid.wrist-previous.solid.wrist).magnitude>.011f))
                        throw new InvalidDataException("Interrupted adaptive trial");
                }
                if(r.version==5||previous?.version==5)
                {
                    if(previous==null)
                    {
                        var basis=new FingerWalk(model,r.setup.arena).wrist;
                        if(Mathf.Abs(Quaternion.Dot(basis,r.solid.wristQ))<.999999f||
                            r.input.frame!=0||Math.Abs(r.input.time)>1e-7||
                            (r.solid.item.p-FingerWalk.Start(r.setup)).magnitude>.0001f)
                            throw new InvalidDataException("Invalid sequence origin");
                    }
                    else if(r.version!=5||previous.version!=5||r.setup.arena!=previous.setup.arena||
                        !r.setup.spawn.Equals(previous.setup.spawn)||r.setup.mass!=previous.setup.mass||
                        previous.session!=r.session||previous.input.frame+1!=r.input.frame||
                        Math.Abs(r.input.time-prev-.025)>1e-6||
                        (r.solid.wrist-previous.solid.wrist).magnitude>.0041f||
                        Mathf.Abs(Quaternion.Dot(r.solid.wristQ,previous.solid.wristQ))<.999999f)
                        throw new InvalidDataException("Interrupted handling recording");
                }
                previous=r;prev=r.input.time;return r;
            }).ToArray();
            if(rows.Length==0)throw new InvalidDataException("empty");
            return rows;
        }
        static string Field(string value)=>"\""+(value??"").Replace("\"","\"\"")+"\"";
        public static void Csv(string path,Row[] rows)
        {
            using(var w=new StreamWriter(new FileStream(path,FileMode.CreateNew)))
            {
                bool includeSolid=rows.Any(r=>r.version>=4);
                w.WriteLine("time,frame,input,valid,algorithm,reason,feedback,feedback_valid,drive,target_rad,feedback_rad,zones_0_to_7,events,annotations_json,legacy_external,segment,boundary,feedback_time,request,zone_valid,attempt_gap_m,final_gap_m,blocked_m,simulated_level,duration_s,contacts_json,motion_json"+(includeSolid?",solid_json":""));
                foreach(var r in rows)
                {
                    var x=r.target;var y=r.feedback;
                    string N(float v)=>v.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
                    // The first eight R2/R3 contacts are the five pads and three palm zones.
                    // Solid fixtures have their own contacts. Missing and legacy channels stay blank.
                    string Zones(Func<Zone,string> value)=>string.Join("|",y.zones.Select(value));
                    string Gaps(Func<ContactSample,float> value)=>string.Join("|",y.zones.Select((z,index)=>
                        z.valid && r.version>=2 && r.version<=3 && y.contacts?[index]?.valid==true
                            ? N(value(y.contacts[index])) : ""));
                    string evidence=Zones(z=>z.valid?"1":"0")+","+Gaps(c=>c.candidateGap)+","+Gaps(c=>c.gap)+","+
                        Gaps(c=>Mathf.Max(0,c.gap-c.candidateGap))+","+Zones(z=>z.valid&&y.source=="SIM"?N(z.level):"")+","+
                        Zones(z=>z.valid?N(z.seconds):"");
                    string marks=Field("["+string.Join(",",(r.annotations??Array.Empty<Annotation>()).Select(a=>JsonUtility.ToJson(a)))+"]");
                    string contacts=Field("["+string.Join(",",(y.contacts??Array.Empty<ContactSample>()).Select(a=>JsonUtility.ToJson(a)))+"]");
                    for(int i=0;i<13;i++)
                    {
                        w.WriteLine(FormattableString.Invariant($"{r.input.time:R},{r.input.frame},{Field(r.input.source)},{x.valid},{Field(x.algorithm)},{Field(x.reason)},{Field(y.source)},{y.valid},{i+1},{(x.valid?N(x.q[i]):"")},{(y.valid?N(y.q[i]):"")},")+
                          string.Join("|",y.zones.Select(z=>z.valid?N(z.level):""))+","+string.Join("|",y.zones.Select(z=>z.state))+","+
                          (i==0?marks:"")+","+(i==0?Field(r.external):"")+","+r.segment+","+Field(r.boundary)+","+
                          y.stamp.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+Field(r.setup.request)+","+evidence+","+(i==0?contacts:"")+","+(i==0&&r.setup.movable?Field(JsonUtility.ToJson(r.motion)):"")+
                          (includeSolid?","+(i==0&&r.version>=4?Field(JsonUtility.ToJson(r.solid)):""):""));
                    }
                }
            }
        }
    }
}
