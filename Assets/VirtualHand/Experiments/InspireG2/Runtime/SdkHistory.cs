using System;
using System.IO;
using Neuralife.Sdk;

namespace Neuralife.G2
{
    // Offline only. One SDK session per file. The clock is DEMO time, not GDF time.
    public sealed class SdkHistory : IDisposable
    {
        [Serializable] sealed class Metadata
        {
            public string subject,run,origin,source,value_kind,side,timeline_sha256;
            public bool virtual_only;
            public int trials,heartbeat_ms,display_hold_ms;
        }
        // Protect against accidental substitution or swapped runs. This is not a signature.
        public static SdkHistory Read(string file,string run)
        {
            var meta=Path.ChangeExtension(file,"json");
            if(!File.Exists(meta)||new FileInfo(meta).Length>128000||new FileInfo(file).Length>128000)
                throw new InvalidDataException("missing or oversized evidence");
            Metadata m;
            try{m=UnityEngine.JsonUtility.FromJson<Metadata>(File.ReadAllText(meta));}
            catch(ArgumentException){throw new InvalidDataException("invalid evidence");}
            var payload=File.ReadAllBytes(file);
            using var sha=System.Security.Cryptography.SHA256.Create();
            if(m==null||m.subject!="S02"||("R"+(m.run??"").PadLeft(2,'0'))!=run||
                m.origin!="public_historical_replay"||m.source!="PRED"||m.value_kind!="estimated"||
                m.side!="right"||!m.virtual_only||m.trials!=18||m.heartbeat_ms!=100||m.display_hold_ms!=2000||
                BitConverter.ToString(sha.ComputeHash(payload)).Replace("-","").ToLowerInvariant()!=m.timeline_sha256)
                throw new InvalidDataException("run or provenance mismatch");
            return new SdkHistory(System.Text.Encoding.UTF8.GetString(payload),run);
        }
        readonly LocalLab lab;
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
            Command=f.command;
            if(Command=="STOP")Termination="file_stop";
        }
        public void Pump(double seconds)
        {
            if(Termination!=null)return;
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
