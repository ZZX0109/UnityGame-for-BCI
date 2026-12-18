using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Offline only. No wrist writes, ownership, hardware output or score callbacks.
    public sealed class R2Replay
    {
        internal static readonly string[] Sources={"MANUAL","SIM","FAULT","CUE","PRED"};
        readonly System.Collections.Generic.List<int> times=new System.Collections.Generic.List<int>();
        readonly System.Collections.Generic.List<string> commands=new System.Collections.Generic.List<string>();
        double start,last;
        int cursor;
        public bool Enabled {get;private set;}
        public bool DrivePose {get;private set;}
        public bool Closed {get;private set;}
        public string Command {get;private set;}="REST";
        public string Source {get;private set;}="MANUAL";
        public string Error {get;private set;}="";
        public void Stop(string reason)
        {
            Closed=false;
            Command="STOP";
            Error=reason;
        }
        public void Clear()
        {
            times.Clear();
            commands.Clear();
            cursor=0;
            start=last=-1;
            Enabled=DrivePose=Closed=false;
            Source="MANUAL";
            Command="REST";
            Error="";
        }
        // Editor simulation opts in using a local file. Never applied to tracking or measured data.
        public void BeginSimulation()
        {
            Clear();
#if UNITY_EDITOR
            var path=System.Environment.GetEnvironmentVariable("NEURALIFE_R2_REPLAY");
            if(!string.IsNullOrEmpty(path)) Begin(-1,0,path);
#endif
        }
        static readonly string[] Tasks={"PourMilk","CutPotato","UnscrewLid","CapPen","CarryTray"};
        public void Begin(int expected,int source,string localFile=null)
        {
            Clear();
            var file=localFile ?? System.Environment.GetEnvironmentVariable("NEURALIFE_R2_REPLAY");
            if(source==0 && string.IsNullOrEmpty(file)) return;
            Enabled=true;
            Source=source==0?"SYNTHETIC_R2":Sources[source];
            try
            {
                if(source!=0 && localFile==null)
                {
                    var folder=System.Environment.GetEnvironmentVariable("NEURALIFE_R2_INPUTS");
                    if(string.IsNullOrWhiteSpace(folder))
                        folder=System.IO.Path.Combine(Application.streamingAssetsPath,"R2Inputs");
                    file=System.IO.Path.Combine(folder,Source,Tasks[expected]+".csv");
                }
                if(!System.IO.File.Exists(file)) { Stop("缺少回放文件"); return; }
                var size=new System.IO.FileInfo(file).Length;
                if(size>128000) throw new System.FormatException();
                var lines=System.IO.File.ReadAllLines(file);
                var header=lines[0].Split(',');
                if(localFile!=null && expected==-1 && header.Length==3)
                {
                    expected=int.Parse(header[1]);
                    if(header[0]=="R2_INTENT")
                    {
                        source=System.Array.IndexOf(Sources,header[2]);
                        if(source<=0) throw new System.FormatException();
                        Source=Sources[source];
                    }
                }
                bool legacy=source==0;
                if(legacy && size>64000) throw new System.FormatException();
                if(header.Length!=3 || header[0]!=(legacy?"SYNTHETIC_R2":"R2_INTENT") ||
                   header[2]!=(legacy?"5":Source) || int.Parse(header[1])!=expected ||
                   expected<0 || expected>4 || lines.Length<3) throw new System.FormatException();
                int prev=-1;
                bool held=false;
                for(int i=1;i<lines.Length;i++)
                {
                    var v=lines[i].Split(',');
                    if(v.Length!=(legacy?4:3) || int.Parse(v[0])!=i-1) throw new System.FormatException();
                    int ms=int.Parse(v[1]);
                    if(ms<=prev || ms>600000 || (i==1 && ms!=0) ||
                       (i>1 && ms-prev>(legacy && i==2?1000:200))) throw new System.FormatException();
                    string cmd=v[2];
                    if(legacy)
                    {
                        int good=int.Parse(v[2]),target=int.Parse(v[3]);
                        if(good<0 || good>1 || target<0 || target>good) throw new System.FormatException();
                        cmd=target==1?"CLOSE":good==1?"OPEN":"REJECT";
                    }
                    if((i==1 && (legacy?cmd=="CLOSE":cmd!="REST")) ||
                       (cmd=="HOLD" && !held) || (cmd=="STOP" && i!=lines.Length-1) ||
                       (cmd!="REST" && cmd!="OPEN" && cmd!="CLOSE" && cmd!="HOLD" && cmd!="REJECT" && cmd!="STOP"))
                        throw new System.FormatException();
                    held=cmd=="CLOSE" || cmd=="HOLD";
                    times.Add(ms);
                    commands.Add(cmd);
                    prev=ms;
                }
                if(legacy ? prev!=18000 || held : commands[commands.Count-1]!="STOP")
                    throw new System.FormatException();
                DrivePose=!legacy;
            }
            catch(System.Exception e) when(e is System.IO.IOException || e is System.FormatException ||
                e is System.UnauthorizedAccessException || e is System.OverflowException ||
                e is System.IndexOutOfRangeException || e is System.ArgumentException)
            {
                Stop("文件格式或任务不符");
            }
        }
        public bool Advance(double now)
        {
            if(!Enabled || Command=="STOP") return false;
            if(double.IsNaN(now) || double.IsInfinity(now) || now<0 || now<last ||
               (last>=0 && now-last>.25)) { Stop("时钟异常或断连"); return false; }
            if(start<0) start=now;
            last=now;
            double t=(now-start)*1000;
            if(t>=times[times.Count-1]) { Stop("回放结束"); return false; }
            while(cursor<times.Count && times[cursor]<=t)
            {
                Command=commands[cursor++];
                if(Command=="CLOSE") Closed=true;
                else if(Command!="HOLD") Closed=false;
            }
            return Closed;
        }
    }
}
