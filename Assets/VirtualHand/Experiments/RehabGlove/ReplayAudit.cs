using System;
using System.IO;
using System.Globalization;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    // Verify file integrity first, then reproduce the observation path independently of the display columns.
    sealed class ReplayAudit : IDisposable
    {
        // Mono and IL2CPP can differ in the last digits of round-trip numeric fields.
        // Keep the schema, identifiers, missing values, outcomes and file hashes strict.
        internal static bool SameVrTrial(string row,string expected)
        {
            if(row==null)return false;
            var a=row.Split(',');var b=expected.Split(',');
            if(a.Length!=23||b.Length!=23)return false;
            for(int i=0;i<23;i++){
                if(a[i]==b[i])continue;
                if(i==0||i==1||i==7||i==16||a[i]==""||b[i]=="")return false;
                if(!double.TryParse(a[i],NumberStyles.Float,CultureInfo.InvariantCulture,out double x)||
                   !double.TryParse(b[i],NumberStyles.Float,CultureInfo.InvariantCulture,out double y)||
                   !double.IsFinite(x)||!double.IsFinite(y)||Math.Abs(x-y)>1e-8)return false;
            }
            return true;
        }
        readonly ExerciseSession score;
        SessionInfo Info=>score.Info;
        readonly ObservationPipeline pipeline;
        readonly StreamReader events,poses,trials,contacts;
        readonly PadContact[] pads=new PadContact[6];
        readonly GlovePerformanceAnalyzer metrics;
        readonly long[] seq=new long[2];
        readonly double[] stamps={double.NaN,double.NaN};
        readonly int[] epochs=new int[2];
        readonly float[] bounded=new float[5],channels=new float[20];
        string last="";
        int eventLine=1;
        readonly int main;
        readonly PracticeStage geometry;
        public int GeometryFrames {get;private set;}
        public ReplayAudit(string dir,ExerciseSession session,PracticeStage stage)
        {
            score=session;geometry=stage;
            main=Info.hand==SeatedHandSide.Left?0:1;
            pipeline=new ObservationPipeline(Info.smoothing);
            metrics=new GlovePerformanceAnalyzer(Info.hand,Info.kind==InputKind.Sensor?GloveProvenance.Measured:GloveProvenance.Preset);
            try
            {
                contacts=File.OpenText(Path.Combine(dir,"contacts.csv"));
                Check(contacts.ReadLine()==PracticeLog.ContactHeader,"contacts.csv",1,"schema");
                events=File.OpenText(Path.Combine(dir,"events.csv"));poses=File.OpenText(Path.Combine(dir,"poses.csv"));
                trials=File.OpenText(Path.Combine(dir,"trials.csv"));
                Check(events.ReadLine()==PracticeLog.EventHeader&&poses.ReadLine()==PracticeLog.PoseHeader&&trials.ReadLine()==TrialLedger.Header,"CSV header",1,"schema");
                Event(0,"start");
            }
            catch{Dispose();throw;}
        }
        public void Dispose(){contacts?.Dispose();events?.Dispose();poses?.Dispose();trials?.Dispose();}
        static void Check(bool ok,string file,int n,string expected)
        {
            if(!ok)throw new InvalidDataException($"{file}:{n} 预期 {expected}");
        }
        void Event(double t,string name)
        {
            string expected=PracticeLog.EventLine(score,t,name,true);
            // JsonUtility rounds the final double in result.json. Compare time numerically,
            // retaining exact equality for the whole event payload.
            string row=events.ReadLine();
            int comma=row?.IndexOf(',')??-1;
            Check(comma>0 && double.TryParse(row.Substring(0,comma),NumberStyles.Float,CultureInfo.InvariantCulture,out var actual)
                && Math.Abs(actual-t)<=1e-9 && row.Substring(comma)==expected.Substring(expected.IndexOf(',')),
                "events.csv",++eventLine,expected);
        }
        static double D(string s)=>double.Parse(s,CultureInfo.InvariantCulture);
        static void Vector(string text,float[] expected,int n,string label,string file="poses.csv")
        {
            var parts=text.Split('|');
            Check(parts.Length==expected.Length,file,n,label);
            for(int j=0;j<expected.Length;j++)
                if(!(Math.Abs(D(parts[j])-expected[j])<=1e-5))Check(false,file,n,$"{label}[{j}]={expected[j]:R}");
        }
        public void Apply(string[] r,int n,double t,float[] l,float[] right,float[] dl,float[] dr,float[] cl,float[] cr)
        {
            var p=poses.ReadLine()?.Split(',');
            Check(p?.Length==15&&p[11]=="1"&&double.IsFinite(D(p[14]))&&p[0]==r[0]&&p[12]=="fixed"&&p[13]==Info.mapping,"poses.csv",n,"time/map");
            Check(r[33]==Info.id&&r[30]==(Info.kind==InputKind.Mirror?GloveMirror.Other(Info.hand).ToString():""),"samples.csv",n,"session/role");
            GloveFrame Read(int i,float[] raw)
            {
                int start=4+4*i;
                if(raw==null)
                {
                    Check(r[14+i]==""&&r[start]==""&&p[1+i]==""&&p[5+i]=="","samples.csv",n,"missing");
                    return null;
                }
                var side=i==0?SeatedHandSide.Left:SeatedHandSide.Right;
                var origin=Info.kind==InputKind.Sensor?GloveProvenance.Measured:GloveProvenance.Preset;
                int epoch=int.Parse(r[31+i]);
                var f=GloveFrame.Neutral(side,D(r[start]),origin,Uri.UnescapeDataString(r[28+i]));
                f.Bend=raw;f.Sequence=long.Parse(r[start+2]);f.ReceivedS=D(r[start+1]);f.ValidMask=int.Parse(r[start+3]);
                f.Role=Uri.UnescapeDataString(r[26+i]);
                Check(f.Sane()&&f.Sequence>0&&f.SourceId==Info.source&&f.ReceivedS>=f.TimeS&&r[24+i]==origin.ToString()&&
                    (Info.kind==InputKind.Sensor?f.Role=="capture"||f.Role=="input":f.Role==Info.kind.ToString()),"samples.csv",n,"sourceId/role "+Info.source);
                if(epoch!=epochs[i])
                {
                    Check(epoch>epochs[i],"samples.csv",n,"connection epoch");
                    pipeline.Reset(i);epochs[i]=epoch;seq[i]=0;stamps[i]=double.NaN;
                }
                Check(f.Sequence>seq[i]&&(double.IsNaN(stamps[i])||f.TimeS>stamps[i])&&r[start+2]==p[1+i],"samples.csv",n,"sequence/time");
                if(f.TimeS-stamps[i]>Info.maxAge)pipeline.Reset(i);
                seq[i]=f.Sequence;stamps[i]=f.TimeS;
                var fit=i==main?Info.primaryFit:Info.secondaryFit;
                var value=pipeline.Process(f,fit,Info.maxRate);
                Vector(r[14+i],value.Bend,n,i==1?"filteredR":"filteredL","samples.csv");
                Vector(p[3+i],pipeline.Smooth[i],n,"smooth");
                Vector(p[5+i],value.Bend,n,"normalized");
                Vector(p[7+i],value.Bend,n,"display");
                Vector(r[16+i],value.Bend,n,"display","samples.csv");
                ObservationPipeline.Present(value.Bend,fit,Info.task,bounded,channels);
                Vector(r[22+i],channels,n,"channels","samples.csv");
                Vector(p[9+i],channels,n,"channels");
                if(i==main)metrics.Observe(f);
                return value;
            }
            var a=Read(0,l);var b=Read(1,right);
            if(Info.kind==InputKind.Mirror)
            {
                var active=main==0?a:b;
                if(active!=null)
                {
                    Check((main==0?b:a)==null,"samples.csv",n,"mirrored side must be unobserved");
                    var mirrored=GloveMirror.Mirror(active,GloveMirror.Other(active.Hand),Info.mirrorGain);
                    int copy=1-main;
                    Vector(r[16+copy],mirrored.Bend,n,"mirror","samples.csv");
                    Vector(p[7+copy],mirrored.Bend,n,"mirror");
                    ObservationPipeline.Present(mirrored.Bend,Info.secondaryFit,Info.task,bounded,channels);
                    Vector(r[22+copy],channels,n,"mirror channels","samples.csv");
                    Vector(p[9+copy],channels,n,"mirror channels");
                }
            }
            string reason=r[1];
            var primary=main==0?a:b;
            if(Info.contact&&primary!=null)
            {
                ContactRecord.Read(contacts,score,primary,n-1,pads);
                if(geometry!=null)
                {
                    geometry.Reconstruct(primary,Info.primaryFit,main==0?cl:cr,pads,n-1);
                    GeometryFrames++;
                }
            }
            if(reason=="pause"||reason=="disconnect"||reason=="device_lost"||reason=="invalid"||reason=="stale"||reason=="epoch"||reason=="overflow"||reason=="order"||reason=="missing")
            {
                score.Break(reason);
                for(int i=0;i<2;i++) pipeline.Reset(i);
            }
            else
            {
                var expected=score.Ingest(main==0?a:b,main==0?b:a);
                Check(expected==reason,"samples.csv",n,"reason "+expected);
            }
            Check(r[34]==score.Ledger.Number.ToString(),"samples.csv",n,"trialId");
            string state=reason+"."+score.Stage;
            if(state!=last){Event(t,reason==""?"advance":reason);last=state;}
        }
        public void Complete(Summary result)
        {
            Check(contacts.ReadLine()==null,"contacts.csv",result.frames,"end");
            score.End(result.end);
            Event(result.seconds,result.end);
            Check(events.ReadLine()==null&&poses.ReadLine()==null,"events.csv/poses.csv",eventLine,"end of stream");
            var m=metrics.Build();
            Check(result.exclusionPolicy==BaselinePolicy.Reject(Info,result,true) && result.level=="recorded","result.json",1,"baseline");
            if(!string.IsNullOrEmpty(result.independence))
                Check(m.ValidPairs==0 ? result.independence=="unknown" : Math.Abs(D(result.independence)-m.Individuation)<1e-5,"result.json",1,"pairs");

            Check(result.samples==m.FrameCount&&result.pairs==m.ValidPairs&&score.Ledger.Rows.Count==result.attempts&&
                result.count==score.Done&&result.interruptions==score.Interruptions&&
                result.contactCount==(Info.contact?score.Done:0)&&result.flexCount==(Info.contact?0:score.Done)&&
                Math.Abs(result.pairedSeconds-score.Ledger.Paired)<1e-5&&Math.Abs(result.jointHold-score.Ledger.JointHold)<1e-5,"result.json",1,"count/metrics");
            if(result.samples>0)
            {
                Check(result.rawSpan?.Length==5,"result.json",1,"span");
                for(int i=0;i<5;i++)Check(Math.Abs(m.Rom[i]-result.rawSpan[i])<1e-5,"result.json",1,"span "+i);
            }
            foreach(var trial in score.Ledger.Rows){
                var row=trials.ReadLine();var wanted=trial.Csv();
                Check(row==wanted||(Info.geometry=="vr-fixed-1"||Info.geometry==SessionInfo.GuardedSphere)&&SameVrTrial(row,wanted),"trials.csv",trial.id+1,wanted);
            }
            Check(trials.ReadLine()==null,"trials.csv",result.attempts+2,"end of trials");
        }
    }
}
