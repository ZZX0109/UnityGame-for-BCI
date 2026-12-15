using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;

namespace Neuralife.G2
{
    [Serializable] public class Row
    {
        public int version=1;
        public string geometry="TianGong-01adf773-SI-1";
        public string session,code,inputHash,external;
        public Sample input;
        public Calibration calibration;
        public Target target;
        public Feedback feedback;
        public Setup setup;
        public bool optimize;
    }
    public class Session
    {
        public readonly Mechanism model;
        public readonly Retarget map;
        public readonly Bench bench;
        public string external="";
        public Session(Mechanism m){model=m;map=new Retarget(m);bench=new Bench(m);}
        public void Mark(double time,string action,int id)
        {
            if((action!="select"&&action!="confirm")||!double.IsFinite(time))throw new ArgumentException();
            external+=FormattableString.Invariant($"{time:R}/{action}/{id} ");
        }
        public Row Run(Sample s,double now,bool optimize,Setup config)
        {
            var x=map.Map(s,now,optimize);
            var f=bench.Tick(x,s.time,config);
            var r=new Row{input=s,target=x,feedback=f,setup=config,calibration=map.cal,external=external,optimize=optimize};
            external="";return r;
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
        public static string Digest(string file)
        {
            using(var sha=SHA256.Create())using(var stream=File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }
        public static Row[] Load(string path,Mechanism model)
        {
            double prev=-1;
            var rows=File.ReadLines(path).Select(line=>{
                var r=JsonUtility.FromJson<Row>(line);
                if(r==null||r.version!=1||r.input==null||r.input.time<0||!double.IsFinite(r.input.time)||r.input.time<=prev||
                    r.feedback?.zones?.Length!=8||r.target==null||r.setup==null||r.calibration==null||
                    r.target.valid&&!model.Legal(r.target.q)||r.feedback.valid&&!model.Legal(r.feedback.q)||
                    !double.IsFinite(r.feedback.stamp)||r.feedback.valid&&(r.feedback.stamp<0||r.feedback.stamp>r.input.time+.0001||r.input.time-r.feedback.stamp>.15)||
                    !float.IsFinite(r.setup.thickness)||!float.IsFinite(r.setup.delay)||!float.IsFinite(r.setup.rate)||
                    r.setup.delay<0||r.setup.delay>2||r.setup.rate<0||r.setup.rate>20||!Enum.IsDefined(typeof(Fixture),r.setup.fixture)||
                    r.feedback.zones.Any(z=>z==null||z.valid&&(!(z.level>=0&&z.level<=1)||
                      z.hasNormal&&!float.IsFinite(z.normal)||z.hasShear&&!float.IsFinite(z.shear)||
                      z.hasDirection&&!float.IsFinite(z.direction)||z.hasProximity&&!float.IsFinite(z.proximity))))throw new InvalidDataException("invalid recording");
                prev=r.input.time;
                return r;
            }).ToArray();
            if(rows.Length==0)throw new InvalidDataException("empty");
            return rows;
        }
        public static void Csv(string path,Row[] rows)
        {
            using(var w=new StreamWriter(new FileStream(path,FileMode.CreateNew)))
            {
                w.WriteLine("time,frame,input,valid,algorithm,reason,feedback,feedback_valid,drive,target_rad,feedback_rad,zones_0_to_7,events,zone_valid,attempt_gap_m,final_gap_m,blocked_m,simulated_level,duration_s");
                foreach(var r in rows)
                for(int i=0;i<13;i++)
                {
                    var x=r.target;var y=r.feedback;
                    string N(float v)=>v.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
                    w.WriteLine(FormattableString.Invariant($"{r.input.time:R},{r.input.frame},{r.input.source},{x.valid},{x.algorithm},{x.reason},{y.source},{y.valid},{i+1},{(x.valid?N(x.q[i]):"")},{(y.valid?N(y.q[i]):"")},")+
                      string.Join("|",y.zones.Select(z=>z.valid?N(z.level):""))+","+string.Join("|",y.zones.Select(z=>z.state))+","+
                      string.Join("|",y.zones.Select(z=>z.valid?"1":"0"))+","+
                      string.Join("|",y.zones.Select(z=>z.hasGeometry?N(z.attemptedGapM):""))+","+
                      string.Join("|",y.zones.Select(z=>z.hasGeometry?N(z.finalGapM):""))+","+
                      string.Join("|",y.zones.Select(z=>z.hasGeometry?N(z.blockedM):""))+","+
                      string.Join("|",y.zones.Select(z=>z.valid?N(z.level):""))+","+
                      string.Join("|",y.zones.Select(z=>z.valid?N(z.seconds):"")));
                }
            }
        }
    }
}
