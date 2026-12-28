using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine.XR;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.GloveVR
{
    [Serializable] public class VrStep
    {
        public int step,origin,segment;
        public Vector3 deskPosition;
        public Quaternion deskRotation;
        public string support;
        public string why,writer,target;
        public long leftWrist,rightWrist,leftSeq,rightSeq,trackingEpoch;
        public double time,wristTimeL,wristTimeR,deviceL,deviceR,errorL,errorR;
        public bool validL,validR,mirrored,geometry;
        public Vector3 left,right;
        // Desk-space render displacement; left/right always remain the pre-stop wrist observations.
        public Vector3 displayShiftL,displayShiftR;
        public float visibleGapMm;
        public Quaternion rotL,rotR;
        public int mask;
        public float minGap,depth;
    }
    [Serializable] public class VrMeta
    {
        public string session,revision,wrist,digits,sha256,coreHash,device,os;
        public int rows;
        public bool softwareProbe;
        public string refreshSource,clock="Unity realtime seconds, mapped = device + offset",provenance;
        public int submitted,delivered,refused,overwritten,flushed,droppedEstimate;
        public float validLeft,validRight;
        public Vector3 objectCenter,anchor;
        public Quaternion anchorRotation;
        public WristFit[] fit;
        public long[] lost=new long[2],seen=new long[2],recovered=new long[2];
        public double[] maxLoss=new double[2],maxJump=new double[2];
        public float p50,p95,p99,hz,overBudget;
        public int renderFrames,renderOnly,discarded;
    }
    public sealed class VrRecord : IDisposable
    {
        public readonly PracticeLog log;
        readonly StreamWriter wrists;
        readonly VrMeta meta;
        readonly GlovePerformanceAnalyzer metrics;
        readonly GloveVrLab lab;
        readonly List<float> frames=new();
        readonly long firstRender;
        readonly int submitted,delivered,refused,overwritten,flushed;
        readonly ExerciseSession session;
        public string Folder=>log.Folder;
        public static string Digest(string file)
        {
            using var hash=SHA256.Create();using var reader=File.OpenRead(file);
            return BitConverter.ToString(hash.ComputeHash(reader)).Replace("-","").ToLowerInvariant();
        }
        public VrRecord(GloveVrLab l,string path)
        {
            lab=l;session=l.score;var info=session.Info;
            metrics=new GlovePerformanceAnalyzer(info.hand,info.kind==InputKind.Sensor?GloveProvenance.Measured:GloveProvenance.Preset);
            log=new PracticeLog(path,session,l.revision);
            submitted=l.device.Submitted;delivered=l.device.Delivered;refused=l.device.Refused;
            overwritten=l.device.Source.Overwrites;flushed=l.device.Flushed;
            wrists=File.CreateText(log.Folder+".part/wrist.jsonl");
            firstRender=l.optical.RenderSequence;
            meta=new VrMeta{session=info.id,revision=l.revision,softwareProbe=l.proof,
                provenance=l.score.Info.source.StartsWith("R2-")?"simulated "+l.score.Info.source:l.proof?"simulated QA":l.OpticalDigits?"optical estimate":l.digits==DigitInput.Device?"read-only normalized":"simulated",wrist=l.wristMode.ToString(),digits=l.digits.ToString(),
                fit=l.fit,anchor=l.desk.root.position,anchorRotation=l.desk.root.rotation,objectCenter=l.desk.ball.localPosition,
                device=SystemInfo.deviceModel,os=SystemInfo.operatingSystem,refreshSource="unknown"};
            var xr=new List<XRDisplaySubsystem>();SubsystemManager.GetSubsystems(xr);
            foreach(var display in xr)if(display.running&&display.TryGetDisplayRefreshRate(out var rate)&&rate>0){
                meta.hz=rate;meta.refreshSource="XR display";break;
            }
            if(l.simulation){meta.hz=(float)Screen.currentResolution.refreshRateRatio.value;meta.refreshSource=l.proof?"synthetic steps (no performance claim)":"PC display";}
            if(l.proof)meta.hz=0;
        }
        public void Frame(float dt){if(dt>0)frames.Add(dt*1000);}
        public void Write(double time,string why,GloveFrame[] raw,GloveFrame[] processed,WristSample[] ws,VrReadOnly.Stamp[] stamps,string cause)
        {
            var p=processed[lab.side];bool geometry=p!=null&&session.Info.contact;
            if(p!=null)metrics.Observe(raw[lab.side]);
            if(geometry)foreach(var pad in lab.desk.Pads)
                log.Contact(ContactRecord.Line(pad,p.TimeS,p.Sequence,log.Count+1,session.Support.State,lab.desk.Gap));
            log.Write(time,why,raw,processed,lab.bends[0],lab.bends[1],false,lab.Driver(0).LastControls,
                lab.Driver(1).LastControls,lab.rig.Pipeline.Smooth,raw,lab.segment);
            var root=lab.desk.root;
            var step=new VrStep{step=log.Count,time=time,why=cause,writer=meta.wrist+"/"+meta.digits,
                origin=lab.origin,segment=lab.segment,deskPosition=root.position,deskRotation=root.rotation,
                support=geometry?session.Support.Reason:"",trackingEpoch=ws[lab.side].epoch,leftWrist=ws[0].seq,rightWrist=ws[1].seq,
                wristTimeL=ws[0].time,wristTimeR=ws[1].time,validL=ws[0].valid,validR=ws[1].valid,
                deviceL=stamps[0].device,deviceR=stamps[1].device,errorL=stamps[0].error,errorR=stamps[1].error,
                leftSeq=raw[0]?.Sequence??0,rightSeq=raw[1]?.Sequence??0,
                left=root.InverseTransformPoint(lab.wrist[0].position),right=root.InverseTransformPoint(lab.wrist[1].position),
                rotL=Quaternion.Inverse(root.rotation)*lab.wrist[0].rotation,rotR=Quaternion.Inverse(root.rotation)*lab.wrist[1].rotation,
                mirrored=lab.digits==DigitInput.Mirror,geometry=geometry,target=geometry?session.ObjectId:"",
                mask=geometry?session.Support.Mask:0,minGap=geometry?lab.desk.Gap:0,depth=lab.desk.Peak};
            if(geometry){
                step.displayShiftL=root.InverseTransformDirection(lab.desk.SurfaceOffset(0));
                step.displayShiftR=root.InverseTransformDirection(lab.desk.SurfaceOffset(1));
                step.visibleGapMm=lab.desk.VisibleGapMm;
            }
            wrists.WriteLine(JsonUtility.ToJson(step));
            if(log.Count%120==0)wrists.Flush();
        }
        public void Finish(double t,string reason)
        {
            var m=metrics.Build();
            wrists.Dispose();
            meta.rows=log.Count;meta.renderOnly=(int)(lab.optical.RenderSequence-firstRender);
            meta.submitted=lab.device.Submitted-submitted;meta.delivered=lab.device.Delivered-delivered;
            meta.refused=lab.device.Refused-refused;meta.overwritten=lab.device.Source.Overwrites-overwritten;
            meta.flushed=lab.device.Flushed-flushed;
            meta.discarded=lab.omitted;meta.renderFrames=frames.Count;
            for(int i=0;i<2;i++){
                var h=lab.history[i];meta.seen[i]=h.received;meta.lost[i]=h.lost;
                meta.recovered[i]=h.reacquired;meta.maxLoss[i]=h.longestLoss;meta.maxJump[i]=h.jump;
            }
            float Fraction(int i)=>meta.seen[i]==0?-1:1-(float)meta.lost[i]/meta.seen[i];
            meta.validLeft=Fraction(0);meta.validRight=Fraction(1);
            meta.overBudget=-1;
            if(frames.Count>0){
                frames.Sort();
                float Q(float q)=>frames[Mathf.RoundToInt((frames.Count-1)*q)];
                meta.droppedEstimate=meta.hz>0?frames.Sum(x=>Math.Max(0,Mathf.RoundToInt(x*meta.hz/1000)-1)):-1;
                meta.p50=Q(.5f);meta.p95=Q(.95f);meta.p99=Q(.99f);
                meta.overBudget=meta.hz>0?(float)frames.Count(x=>x>1000/meta.hz)/frames.Count:-1;
            }
            string temp=Folder+".part/";
            meta.sha256=Digest(temp+"wrist.jsonl");
            var result=new Summary{seconds=t,match=session.Info.Match,end=reason,count=session.Done,
                rawSpan=m.FrameCount==0?null:m.Rom,samples=m.FrameCount,pairs=m.ValidPairs,
                exclusion=m.Exclusion,interruptions=session.Interruptions};
            log.Finish(result);
            meta.coreHash=Digest(Folder+"/samples.csv");
            File.WriteAllText(Folder+"/vr.json.part",JsonUtility.ToJson(meta,true));
            File.Move(Folder+"/vr.json.part",Folder+"/vr.json");
        }
        public static VrStep[] Review(string dir)
        {
            var meta=JsonUtility.FromJson<VrMeta>(File.ReadAllText(dir+"/vr.json"));
            if(meta.sha256!=Digest(dir+"/wrist.jsonl")||meta.coreHash!=Digest(dir+"/samples.csv"))throw new InvalidDataException("VR hash");
            var rows=File.ReadLines(dir+"/wrist.jsonl").Select(x=>JsonUtility.FromJson<VrStep>(x)).ToArray();
            using var check=new Timeline(dir);
            check.Advance(double.MaxValue);
            if(meta.session!=check.Info.id||rows.Length!=meta.rows||rows.Length!=check.Count||!check.Verified)throw new InvalidDataException("VR count");
            using var samples=File.OpenText(dir+"/samples.csv");samples.ReadLine();
            for(int i=0;i<rows.Length;i++){
                var r=rows[i];var fields=samples.ReadLine().Split(',');
                if(r.step!=i+1||i>0&&r.time<rows[i-1].time||
                    Math.Abs(r.time-double.Parse(fields[0],System.Globalization.CultureInfo.InvariantCulture))>1e-5||
                    r.leftSeq!=(fields[6]==""?0:long.Parse(fields[6]))||r.rightSeq!=(fields[10]==""?0:long.Parse(fields[10])))
                    throw new InvalidDataException("VR sequence "+(i+1));
                if(r.geometry&&(r.target!=check.Session.ObjectId||!(check.Info.hand==SeatedHandSide.Left?r.validL:r.validR)))
                    throw new InvalidDataException("VR contact "+(i+1));
            }
            return rows;
        }
        // Only use the embedded, allowlisted fixture. Never extract names supplied by the archive.
        public static string Sample(TextAsset data,string root)
        {
            var parent=Path.Combine(root,"Samples");
            Directory.CreateDirectory(parent);
            using var zip=new ZipArchive(new MemoryStream(data.bytes),ZipArchiveMode.Read);
            using var file=new StreamReader(zip.GetEntry("vr.json").Open());
            var id=JsonUtility.FromJson<VrMeta>(file.ReadToEnd()).session;
            if(string.IsNullOrEmpty(id)||id.Any(c=>!char.IsLetterOrDigit(c)&&c!='_'))throw new InvalidDataException("fixture");
            string path=Path.Combine(parent,id);
            if(!Directory.Exists(path)){
                var tmp=path+"."+Guid.NewGuid().ToString("N")+".part";Directory.CreateDirectory(tmp);
                foreach(var name in SessionFiles.Names.Concat(new[]{"manifest.json","vr.json","wrist.jsonl"})){
                    using var src=zip.GetEntry(name).Open();
                    using var dest=File.Create(Path.Combine(tmp,name));src.CopyTo(dest);
                }
                Directory.Move(tmp,path);
            }
            return path;
        }
        public static string Export(string source,string root)
        {
            Review(source);
            Directory.CreateDirectory(root);
            string dest=Path.Combine(root,Path.GetFileName(source));
            if(Directory.Exists(dest)){
                Review(dest);
                if(Digest(source+"/vr.json")!=Digest(dest+"/vr.json")||Digest(source+"/manifest.json")!=Digest(dest+"/manifest.json"))
                    throw new InvalidDataException("Different session with the same id");
                return dest;
            }
            string tmp=dest+"."+Guid.NewGuid().ToString("N")+".part";
            Directory.CreateDirectory(tmp);
            foreach(string n in SessionFiles.Names.Concat(new[]{"manifest.json","vr.json","wrist.jsonl"}))File.Copy(Path.Combine(source,n),Path.Combine(tmp,n));
            Directory.Move(tmp,dest);return dest;
        }
        public void Dispose(){wrists.Dispose();log.Dispose();}
    }
}
