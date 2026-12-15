using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.RehabGlove
{
    // Offline format for observations. A partial frame never becomes a five-channel measurement.
    public sealed class ObservationImport
    {
        public const string Header="source,role,side,epoch,seq,t_us,kind,unit,channel,value,valid";
        public const string Extended=Header+",frame_id,mask";
        public sealed class Point
        {
            public long time,seq,frame,epoch;
            public int mask;
            public bool valid,discontinuity;
            public string action;
            public float[] values;
            public string Display=>!valid?"缺失   ·   保持已清零":action??string.Join("    ",values.Select(v=>float.IsNaN(v)?"—":v.ToString("P0")));
        }
        public string Origin,Role,Side,Kind,Unit;
        public int Rows,Missing,Gaps;
        public readonly List<Point> Points=new();
        public bool Five=>Kind=="bend" && Points.Exists(p=>p.mask==31&&p.valid);
        public string Scope=>Role=="actuator"?"仅执行反馈":Kind=="event"?"仅阶段示意":Kind=="whole"?"仅整手开合":Five?"五指归一化预览":"通道不完整，仅预览";
        public string Report=>$"{Origin}  /  {Role}  /  {Side}   ·   {Unit}\n{Rows} 行    有效 {Rows-Missing}    缺失 {Missing}    断点 {Gaps}    ·    {Scope}";
        public int At(long us)
        {
            int l=0,r=Points.Count;
            while(l<r){int mid=l+(r-l)/2;if(Points[mid].time<=us)l=mid+1;else r=mid;}
            return l-1;
        }
        static long Natural(string s)=>long.Parse(s,NumberStyles.None,CultureInfo.InvariantCulture);
        public static ObservationImport Read(TextReader file)
        {
            var data=new ObservationImport();
            string h=file.ReadLine();
            bool grouped=h==Extended;
            if(!grouped&&h!=Header)throw new InvalidDataException("未知列名或协议");
            Point prev=null;
            int seen=0;
            long lastSeq=0;
            string line;
            try
            {
                while((line=file.ReadLine())!=null)
                {
                    data.Rows++;
                    string[] c=line.Split(',');
                    if(c.Length!=(grouped?13:11)||data.Rows>300000||line.Length>1024)throw new FormatException();
                    if(c[0]!="synthetic"&&c[0]!="offline" || c[1]!="capture"&&c[1]!="actuator" ||
                        c[2]!="R"&&c[2]!="L" || c[10]!="0"&&c[10]!="1")throw new FormatException();
                    if(prev==null){data.Origin=c[0];data.Role=c[1];data.Side=c[2];data.Kind=c[6];data.Unit=c[7];}
                    if(data.Origin!=c[0]||data.Role!=c[1]||data.Side!=c[2]||data.Kind!=c[6]||data.Unit!=c[7])throw new FormatException();
                    long epoch=Natural(c[3]),seq=Natural(c[4]),us=Natural(c[5]),frame=grouped?Natural(c[11]):seq;
                    if(epoch<1||seq<1||frame<1||us>86400000000L)throw new FormatException();
                    bool multi=c[6]=="bend",evt=c[6]=="event",valid=c[10]=="1";
                    int digit=multi?Array.IndexOf(new[]{"thumb","index","middle","ring","little"},c[8]):0;
                    if(digit<0||!multi && (grouped||c[8]!="hand"||!evt && c[6]!="whole")||c[7]!=(evt?"state":"normalized"))throw new FormatException();
                    int bit=1<<digit,mask=grouped?checked((int)Natural(c[12])):bit;
                    if((mask&bit)==0||mask>31)throw new FormatException();
                    bool same=prev!=null&&prev.epoch==epoch;
                    if(prev!=null&&(prev.epoch>epoch||us<prev.time||same&&(seq<=lastSeq||frame<prev.frame)))throw new FormatException();
                    if(same&&prev.frame==frame)
                    {
                        if(!grouped||prev.mask!=mask||prev.time!=us||(seen&bit)!=0||seq!=lastSeq+1)throw new FormatException();
                    }
                    else
                    {
                        if(prev!=null && (prev.mask!=seen||us==prev.time))throw new FormatException();
                        bool gap=prev!=null&&(!same||lastSeq+1!=seq||prev.frame+1!=frame||us-prev.time>300000||!prev.valid);
                        if(gap)data.Gaps++;
                        data.Points.Add(prev=new Point{time=us,epoch=epoch,frame=frame,seq=seq,mask=mask,valid=true,
                            discontinuity=gap,values=Enumerable.Repeat(float.NaN,multi?5:1).ToArray()});
                        seen=0;
                    }
                    seen|=bit;lastSeq=seq;
                    if(!valid)
                    {
                        if(c[9]!="")throw new FormatException();
                        data.Missing++;prev.valid=false;continue;
                    }
                    if(evt)
                    {
                        if(c[9]!="OPEN"&&c[9]!="CLOSE"&&c[9]!="REST")throw new FormatException();
                        prev.action=c[9];continue;
                    }
                    float v=float.Parse(c[9],NumberStyles.Float,CultureInfo.InvariantCulture);
                    if(!float.IsFinite(v)||v<0||v>1)throw new FormatException();
                    prev.values[digit]=v;
                }
                if(prev==null||prev.mask!=seen)throw new FormatException();
                return data;
            }
            catch(Exception e)when(e is FormatException||e is OverflowException)
            {throw new InvalidDataException($"第 {data.Rows+1} 行来源、指序、时钟或数值无效",e);}
        }
    }

    // The shared EEG reader is pinned to Game04 4ec3feb0. References never enter this lane.
    public static class PredictionPreview
    {
        public static EegRecording Load(string path)
        {
            var run=EegDecisionReader.Load(path);
            if(run.Mode=="legacy")throw new InvalidDataException("需要 eeg-hand/1 预测");
            return run;
        }
        public static EegDecision At(EegRecording data,double seconds)
        {
            if(!double.IsFinite(seconds))return null;
            int l=0,r=data.Decisions.Count;
            while(l<r){int m=l+(r-l)/2;if(data.Decisions[m].Time<=seconds)l=m+1;else r=m;}
            return l==0||seconds>=data.Decisions[l-1].End?null:data.Decisions[l-1];
        }
        public static double? Difference(EegRecording data,string dataset,string subject,string session,string run,
            string trial,string side,bool sameClock,double sourceSeconds,float observation)
        {
            if(!sameClock||side!="R"||dataset!=data.Dataset||subject!=data.Subject||session!=data.Session||run!=data.Run ||
               !float.IsFinite(observation)||observation<0||observation>1)return null;
            var item=At(data,sourceSeconds);
            if(item==null||item.TrialId!=trial||item.Grip<0)return null;
            return item.Grip-observation;
        }
    }
}
