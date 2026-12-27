using System;
using System.IO;
using System.Collections.Generic;
using Neuralife.Sdk;

namespace Neuralife.G2
{
    // Scalar input identity for offline comparison only. Never retain signal
    // arrays or feed superseded decisions back into the execution gate.
    internal sealed class ReplayBatch : List<(int seq, int ms, string command, bool decision,
        string prediction, double? score, string reason)> { }

    // Offline only. One SDK session per file. The clock is DEMO time, not GDF time.
    public sealed class SdkHistory : IDisposable
    {
        [Serializable] sealed class Metadata
        {
            public string subject,run,origin,source,value_kind,side,timeline_sha256;
            public string schema,build,group,source_sha256;
            public Decision[] decisions;
            public bool virtual_only,test_only;
            public int trials,heartbeat_ms,display_hold_ms;
        }
        const string Version="hs-replay/1";
        [Serializable] sealed class Index { public string schema; public Entry[] runs; }
        [Serializable] sealed class Entry { public string run,csv,metadata,source; }
        [Serializable] sealed class Decision { public int seq,playback_ms; public string trial,command,prediction; public double score; public bool has_score; }
        static byte[] Bytes(string path)
        {
            if(!File.Exists(path))throw new InvalidDataException("缺文件 "+Path.GetFileName(path));
            using var stream=File.OpenRead(path);
            if(stream.Length>128000)throw new InvalidDataException("文件过大");
            using var reader=new BinaryReader(stream);
            return reader.ReadBytes((int)stream.Length);
        }
        static T Parse<T>(byte[] data) where T:class
        {
            try{return UnityEngine.JsonUtility.FromJson<T>(System.Text.Encoding.UTF8.GetString(data))
                ??throw new InvalidDataException("格式异常");}
            catch(ArgumentException){throw new InvalidDataException("格式异常");}
        }
        static string Digest(byte[] data)
        {
            using var sha=System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
        }
        static SdkHistory OpenOne(string folder,Entry entry,string id)
        {
            var bytes=Bytes(Path.Combine(folder,id+".csv"));
            var meta=Bytes(Path.Combine(folder,id+".json"));
            var m=Parse<Metadata>(meta);
            if(m.test_only||m.schema!=Version||m.build!="b05-v1")throw new InvalidDataException("版本不兼容");
            if(entry==null||entry.run!=id||m.subject!="S02"||m.run!=(id=="R09"?"9":"10")||
                m.group!="historical"||m.origin!="public_historical_replay"||m.source!="PRED"||
                m.value_kind!="estimated"||m.side!="right"||!m.virtual_only||m.trials!=18||
                m.heartbeat_ms!=100||m.display_hold_ms!=2000||m.decisions?.Length!=18||
                entry.source==null||entry.source.Length!=64||m.source_sha256!=entry.source)
                throw new InvalidDataException("来源或轮次不符");
            if(Digest(meta)!=entry.metadata||Digest(bytes)!=entry.csv||entry.csv!=m.timeline_sha256)
                throw new InvalidDataException("摘要不符");
            var csv=System.Text.Encoding.ASCII.GetString(bytes);
            var lines=csv.Replace("\r\n","\n").TrimEnd('\n').Split('\n');
            int last=-1;
            var trials=new System.Collections.Generic.HashSet<string>();
            for(int i=0;i<18;i++){
                var d=m.decisions[i];
                if(d==null||d.seq!=i||d.trial==null||!d.trial.StartsWith("0"+id.Substring(1)+"-",StringComparison.Ordinal)||
                   (d.has_score && (!(d.score>=0 && d.score<=1) ||
                    !(d.prediction is "OPEN" or "CLOSE" or "REST") || d.command!=(d.score<.6?"REJECT":d.prediction)))||
                   !trials.Add(d.trial)||d.playback_ms<=last||d.playback_ms%100!=0||
                   d.playback_ms/100+1>=lines.Length||
                   lines[d.playback_ms/100+1]!=$"{d.playback_ms/100},{d.playback_ms},{d.command}")
                    throw new InvalidDataException("决策时间线异常");
                last=d.playback_ms;
            }
            try{return new SdkHistory(csv,id){decisions=m.decisions};}
            catch(InvalidDataException ex){throw new InvalidDataException("时间线异常 "+ex.Message);}
        }
        public static SdkHistory Read(string file,string run)
        {
            if((run!="R09"&&run!="R10")||Path.GetFileName(file)!=run+".csv")
                throw new InvalidDataException("轮次不符");
            string folder=Path.GetDirectoryName(file);
            var index=Parse<Index>(Bytes(Path.Combine(folder,"manifest.json")));
            if(index.schema!=Version||index.runs?.Length!=2)throw new InvalidDataException("清单版本不兼容");
            SdkHistory selected=null;
            try{
                for(int i=0;i<2;i++){
                    string id=i==0?"R09":"R10";
                    try{
                        var next=OpenOne(folder,index.runs[i],id);
                        if(run==id)selected=next;else next.Dispose();
                    }catch(InvalidDataException e){throw new InvalidDataException(id+" "+e.Message,e);}
                }
                return selected;
            }catch{selected?.Dispose();throw;}
        }
        readonly LocalLab lab;
        internal readonly ReplayBatch Batch = new ReplayBatch();
        Decision[] decisions;
        public bool IsDecision {get;private set;}
        public double? Score {get;private set;}
        public string Prediction {get;private set;}
        double clock;
        public string Command {get; private set;}="REST";
        public string Termination {get; private set;}
        public int Sequence {get; private set;}=-1;
        public int SampleMs {get; private set;}
        public int EndMs {get;}
        public int StartMs {get;private set;}=-1;
        public string Profile {get;}
        public string Run {get;}
        public SdkHistory(string csv,string run,bool synthetic=false)
        {
            Run=run;
            Profile=synthetic?"SIM":"PRED";
            csv=csv?.Replace("\r\n","\n");
            if(csv==null || !csv.StartsWith("R2_INTENT,0,"+Profile+"\n",StringComparison.Ordinal))
                throw new InvalidDataException("unexpected profile");
            lab=new LocalLab(()=>clock);
            string error=lab.Start("HS21-"+run);
            if(error=="")error=lab.LoadReplay(csv,"right");
            if(error!=""){lab.Stop();throw new InvalidDataException(error);}
            string last=csv.TrimEnd('\n');
            EndMs=int.Parse(last.Substring(last.LastIndexOf('\n')+1).Split(',')[1]);
            lab.Received+=Receive;
        }
        void Receive(Frame f)
        {
            if(f.hand!="right" || f.source!="history" || f.nature!=(Profile=="PRED"?"estimated":"preset") ||
               f.profile!=Profile || f.seq!=Sequence+1){
                Cancel("source_mismatch");return;
            }
            Sequence=(int)f.seq;
            SampleMs=(int)Math.Round(f.sampleTime*1000);
            if(f.command=="HOLD" && StartMs<0){Cancel("orphan_hold");return;}
            if(f.command=="CLOSE" && StartMs<0)StartMs=SampleMs;
            if(f.command!="CLOSE" && f.command!="HOLD")StartMs=-1;
            var d=Array.Find(decisions??Array.Empty<Decision>(),x=>x.playback_ms==SampleMs);
            IsDecision=d!=null || decisions==null && f.command!=Command && f.command!="HOLD";
            if(IsDecision){
                Score=d?.has_score==true?(double?)d.score:null;
                Prediction=d?.prediction??(f.command=="REJECT"?null:f.command);
            }else if(f.command=="REST" && Command!="REST"){Score=null;Prediction=null;}
            Command=f.command;
            if(Command=="STOP")Termination="file_stop";
            else Batch.Add((Sequence,SampleMs,Command,IsDecision,Prediction,Score,
                Command=="REJECT"?"below_threshold":null));
        }
        public void Pump(double seconds)
        {
            if(Termination!=null)return;
            Batch.Clear();
            clock=seconds;
            string error=lab.Advance();
            if(error!="")Cancel(error);
            if(lab.SubscriberErrors!=0)Cancel("subscriber_error");
        }
        public void Cancel(string reason)
        {
            if(Termination==null)Termination=reason;
            lab.Received-=Receive;
            if(reason=="disconnected")lab.Disconnect();else lab.Stop();
            StartMs=-1; Command="STOP";
        }
        public void Dispose()=>Cancel("switch");
    }
}
