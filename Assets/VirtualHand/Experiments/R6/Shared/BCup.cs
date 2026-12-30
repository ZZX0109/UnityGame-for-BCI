using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using Neuralife.G2;

namespace Neuralife.Integration
{
    // B3. Analytical proxy only. No Transform, scene constraint or device is writable.
    public sealed class BCup
    {
        [Serializable] public class Tick
        {
            public int ms,sourceMs,seq,pads,lost,holdId,phase,settled;
            public bool held,table,open,released,complete;
            public string fault,reason;
            public Vector3 hand,goal,item,active,aid;
            public Quaternion wrist;
            public float[] q,request,assist;
            public float slip;
        }
        [Serializable] public class Comparison
        {
            public string inputName="";
            public string schema="joint-cup/1",sourceSession,revision,sha256,source;
            public string policies="none / need_time",clock="simulation_ms",feedback="analytical proxy";
            public int first=-1,failure=-1;
            public float strength;
            public BFit fit;
            public List<Tick> none=new List<Tick>(),need=new List<Tick>();
        }
        public static readonly string[] Stages={"待标定","已标定","接近","预成形","接触","稳定持有",
            "离桌","搬运","落桌支撑","主动释放","撤手"};
        readonly BFit fit;
        readonly float strength;
        readonly bool enabled,observe;
        readonly Vector3[] joints=new Vector3[26];
        readonly float[] q=new float[20],prior=new float[23],priorGoal=new float[23],
            gain=new float[23],stalled=new float[23];
        int streak,settled,holdId,phase,last=-10,pads;
        Vector3 hand,position,velocity,offset;
        bool held,released,lift;
        string fault="";
        public BCup(BFit profile,float s,bool assist,bool observePrevious=false){
            profile.Check();
            if(!(s>=0&&s<=1))throw new ArgumentException("强度范围");
            fit=profile;strength=s;enabled=assist;observe=observePrevious;
            hand=new Vector3(-.07f,.05f,.03f);
            for(int j=3;j<20;j+=4)q[j]=.5f;
        }
        // Explicit opt-in for an independent simulation. The manual and saved
        // joint-cup/1 replay constructors keep their original response functions.
        internal AdaptiveV2 adaptive;
        BProgressAid progress;
        bool experiment,pausedEffort,locked,limited;
        internal static BCup Study(BFit profile,float s,int policy,int dwellMs)
        {
            if(policy<0||policy>2)throw new ArgumentOutOfRangeException(nameof(policy));
            return new BCup(profile,s,policy!=0){experiment=true,
                progress=policy==2?new BProgressAid(dwellMs):null};
        }

        Tick lastObservation;
        internal Tick ReplayStep(DualPanel.InputRow input,int ms,bool stalled,bool tracked)
        {
            if(!experiment||locked)throw new InvalidOperationException("试次已锁止");
            string invalid=!tracked?"tracking_lost":input==null||ms-input.ms>250?"timeout":
                input.side!=fit.side?"side":input.command=="STOP"?"STOP":null;
            if(invalid!=null)
            {
                adaptive?.Halt(invalid);
                locked=true;
                if(lastObservation==null)throw new InvalidDataException(invalid);
                var stop=JsonUtility.FromJson<Tick>(JsonUtility.ToJson(lastObservation));
                stop.ms=ms;stop.reason="锁止，无新请求";stop.fault=invalid;
                stop.aid=stop.active=Vector3.zero;stop.complete=false;
                stop.assist=new float[20];stop.request=Array.Empty<float>();
                return stop;
            }
            pausedEffort=stalled;
            try{return lastObservation=Step(input,ms);}
            catch{locked=true;throw;}
        }
        float Response(int j,float actual,float goal,bool withdraw,out float active,out float aid){
            float error=goal-actual,limit=j<3?.001f:.008f;
            active=pausedEffort?0:error*strength;
            bool reverse=(goal-priorGoal[j])*error<0;
            bool slow=Mathf.Abs(error)>limit && (actual-prior[j])*Mathf.Sign(error)<Mathf.Abs(error)*.12f;
            float before=priorGoal[j]-prior[j];
            if(observe&&last>0&&gain[j]==0&&before*error>0&&Mathf.Abs(before)>1e-9f &&
               (actual-prior[j])/(.01f*before)>=8.5f)slow=false;
            bool allow=enabled && !withdraw && strength>0 && !reverse;
            if(adaptive!=null){
                float result=adaptive.Next(j,actual,goal,before,actual-prior[j],active,allow,out active,out aid);
                prior[j]=actual;priorGoal[j]=goal;limited|=adaptive.Limited;
                return result;
            }
            if(progress!=null)gain[j]=progress.Gain(j,error,before,actual-prior[j],allow);
            else
            {
                stalled[j]=allow && slow?stalled[j]+.01f:0;
                bool request=stalled[j]>=.05f || (gain[j]>0 && slow);
                gain[j]=allow?Mathf.MoveTowards(gain[j],request?.55f:0,request?.055f:.09f):0;
            }
            if(progress!=null&&progress.LimitRecovery(j,active))
            {
                limited=true;
                active=Mathf.Clamp(active,-.16f/18,.16f/18);
            }
            aid=error*gain[j];
            if(j<3)aid=Mathf.Sign(aid)*Mathf.Min(Mathf.Abs(aid),Mathf.Max(0,.16f/18-Mathf.Abs(active)));
            progress?.Delivered(j,aid*.18f);
            prior[j]=actual;priorGoal[j]=goal;
            return actual+Mathf.Clamp((active+aid)*.18f,-Mathf.Abs(error),Mathf.Abs(error));
        }
        public Tick Step(DualPanel.InputRow f,int ms){
            if(locked||f==null||fault!=""||ms!=last+10||f.ms>ms||ms-f.ms>250||f.side!=fit.side ||
               (f.command!="CLOSE" && f.command!="OPEN" && f.command!="HOLD"))
                throw new InvalidDataException("输入已失效");
            Validate(f);
            last=ms;
            var goal=new Vector3(f.wrist[0],f.wrist[1],f.wrist[2]);
            var rot=f.rotation==null||f.rotation.Length==0?Quaternion.identity:
                new Quaternion(f.rotation[0],f.rotation[1],f.rotation[2],f.rotation[3]);
            bool open=f.command=="OPEN",withdraw=held&&open;
            limited=false;
            adaptive?.Begin(ms,phase,pads,held,open,released,lastObservation?.slip??0,hand+offset-position,
                (goal-hand)*(pausedEffort?0:strength),goal,hand,held?hand.y+offset.y:float.NaN);
            progress?.Begin(phase,pads,held,open,released,lastObservation?.slip??0,hand+offset-position);
            var a=Vector3.zero;var b=Vector3.zero;
            for(int k=0;k<3;k++){
                hand[k]=Response(k,hand[k],goal[k],withdraw||released,out float active,out float aid);
                a[k]=active;b[k]=aid;
            }
            float[] extra=new float[20];
            for(int k=0;k<20;k++)
                q[k]=Response(3+k,q[k],f.controls[k],open||f.controls[k]<q[k],out _,out extra[k]);
            BHandRig.Solve(fit,q,joints,false);
            int previous=pads;pads=0;
            // Finite cup, 6 mm tip pads. This is a proximity approximation, not force feedback.
            for(int i=0;i<5;i++){
                Vector3 p=hand-position+rot*BHandRig.Basis*(joints[BHandRig.Root[i]+3]-BHandRig.Grip*fit.Scale);
                float r=Mathf.Sqrt(p.x*p.x+p.z*p.z)-.040f,h=Mathf.Abs(p.y)-.06875f;
                if(Mathf.Pow(Mathf.Max(0,r),2)+Mathf.Pow(Mathf.Max(0,h),2)<=.006f*.006f)pads|=1<<i;
            }
            bool priorOwner=held;
            float slip=held?Mathf.Max(0,(hand+offset-position).magnitude-.005f):0;
            if(held && pads!=0)velocity+=.01f*(1900*(hand+offset-position)-76*velocity);
            else velocity.y-=.0981f;
            position+=velocity*.01f;
            if(position.y<=0){position.y=velocity.y=0;if(!held)velocity*=.45f;}
            bool table=position.y<=.0001f && Mathf.Abs(velocity.y)<.005f;
            int count=0;
            for(int j=1;j<=4;j++)count+=(pads>>j)&1;
            bool support=(pads&1)!=0 && count>=3 && slip<.004f;
            streak=support&&!open?streak+1:0;
            if(held){
                if(open){
                    if(!table)fault="early_release";
                    if(pads==0){released=true;held=false;}
                }else if(!support){fault="lost_support";held=false;}
                else if(!table)lift=true;
            }else if(streak>=5){
                holdId++;held=true;offset=position-hand;released=lift=false;
                if(phase>=5)phase=4;
            }
            settled=released&&lift&&!held&&pads==0&&table&&velocity.magnitude<=.005f&&fault==""?settled+10:0;
            float d=Vector3.Distance(position,hand);
            bool placed=Vector3.Distance(position,new Vector3(.096f,0,0))<.01f;
            if(fault=="")switch(phase){
                case 0:phase++;break;
                case 1:if(d<.045f)phase++;break;
                case 2:if(!open && (q[0]>.15f||q[4]>.15f))phase++;break;
                case 3:if(pads!=0)phase++;break;
                case 4:if(held)phase++;break;
                case 5:if(held && position.y>.015f && !table)phase++;break;
                case 6:if(held && position.x>.04f && !table)phase++;break;
                case 7:if(held && table && placed)phase++;break;
                case 8:if(released&&!held&&table)phase++;break;
                case 9:if(settled>=400 && d>.04f)phase++;break;
            }
            return new Tick{ms=ms,sourceMs=f.ms,seq=f.seq,wrist=rot,q=(float[])q.Clone(),assist=extra,
                request=(float[])f.controls.Clone(),hand=hand,goal=goal,item=position,pads=pads,
                lost=priorOwner?previous&~pads:0,held=held,table=table,holdId=holdId,phase=phase,
                open=open,released=released,settled=settled,slip=slip,fault=fault,active=a,aid=b,
                reason=limited?"recovery_limit":open?"open":(b.sqrMagnitude>0||Array.Exists(extra,x=>x!=0))?"progress":"none",
                complete=phase==10&&settled>=400&&placed&&released&&fault==""};
        }
        public static void Validate(DualPanel.InputRow f){
            if(f==null)throw new InvalidDataException("缺少输入帧");
            BHandRig.Check(f.controls);
            if(f.wrist==null||f.wrist.Length!=3||Array.Exists(f.wrist,x=>!(Mathf.Abs(x)<=1))||
               f.ms<0 ||f.ms>60000 || f.seq<0 || f.side<0||f.side>1)
                throw new InvalidDataException("腕位或时间无效");
            if(f.rotation!=null && f.rotation.Length!=0){
                float norm=0;foreach(float v in f.rotation)norm+=v*v;
                if(f.rotation.Length!=4||!(Mathf.Abs(norm-1)<1e-5f))throw new InvalidDataException("腕姿无效");
            }
        }
        public static string Digest(byte[] raw){
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(raw)).Replace("-","").ToLowerInvariant();
        }
        // A replay trusts only verified input. Ignore stored render ticks and scores.
        public static Comparison ReadVerified(Comparison record,byte[] input){
            if(record==null||record.schema!="joint-cup/1"||input==null||Digest(input)!=record.sha256||
               record.fit==null||string.IsNullOrEmpty(record.revision)||
               (record.policies!="none / need_time"&&record.policies!="none / need_observed"))
                throw new InvalidDataException("采样摘要或策略与对照不符");
            var data=Compare(input,record.fit,record.strength,record.revision,record.policies=="none / need_observed");
            if(data.sourceSession!=record.sourceSession||data.source!=record.source)
                throw new InvalidDataException("采样会话或版本不符");
            data.inputName=record.inputName;
            return data;
        }
        // The selected tick is the first rejected command, not another hand sample.
        public static void Interrupt(Comparison copy,int index,int mode){
            if(copy==null||mode<0||mode>3||index<1||index>=Math.Min(copy.none.Count,copy.need.Count)
                ||(copy.failure>=0&&index*10>=copy.failure))
                throw new InvalidDataException("请选择两路都有效的第二帧至首次异常之前");
            string cause=new[]{"timeout","side","STOP","power_loss"}[mode];
            foreach(var trace in new[]{copy.none,copy.need}){
                trace.RemoveRange(index,trace.Count-index);
                var before=trace[index-1];
                var v=index<2?Vector3.zero:(before.item-trace[index-2].item)/.01f;
                var item=before.item;
                // Under loss of power remove support. For other stops report only
                // the last observation, without continuing the recorded command.
                int ticks=mode==3?50:1;
                for(int j=0;j<ticks;j++){
                    var t=JsonUtility.FromJson<Tick>(JsonUtility.ToJson(before));
                    t.ms=(index+j)*10;t.fault=cause;t.reason="锁止，无新请求";
                    t.complete=false;t.active=t.aid=Vector3.zero;
                    t.request=Array.Empty<float>();t.assist=new float[20];
                    if(mode==3){
                        v.y-=.0981f;item+=v*.01f;
                        if(item.y<=0){item.y=0;v=Vector3.zero;}
                        t.item=item;t.lost=j==0?before.pads:0;t.pads=0;
                        t.table=item.y<=0;t.held=t.released=false;t.settled=0;
                        t.reason="断能 · 无支撑自由落体估计";
                    }
                    trace.Add(t);
                }
            }
            copy.failure=index*10;
            if(copy.first>=copy.failure)copy.first=-1;
        }
        public static Comparison Compare(byte[] raw,BFit m,float strength,string revision,bool observe=false){
            var doc=JsonUtility.FromJson<DualPanel.Snapshot>(System.Text.Encoding.UTF8.GetString(raw));
            if(doc==null||doc.schema!="dual-hand/1"||doc.page!=0||doc.stopped||doc.missing||!doc.sealedPath||
               doc.side!=m.side||string.IsNullOrEmpty(doc.session)||string.IsNullOrEmpty(doc.revision)||
               doc.recorded==null||doc.recorded.Count<2||doc.channels==null||
               !System.Linq.Enumerable.SequenceEqual(doc.channels,HandSyncTrial.Channels))
                throw new InvalidDataException("记录未完成、错侧或来源无效");
            var rows=doc.recorded;
            for(int j=0;j<rows.Count;j++){
                var f=rows[j];Validate(f);
                if(f.seq!=j||f.side!=m.side||(j==0?f.ms!=0:f.ms<=rows[j-1].ms||f.ms-rows[j-1].ms>250)||
                   (f.command!="OPEN"&&f.command!="HOLD"&&f.command!="CLOSE"))
                    throw new InvalidDataException("序号、手侧、指令或采样间断");
            }
            var result=new Comparison{sourceSession=doc.session,sha256=Digest(raw),revision=revision,
                strength=strength,source=doc.revision,fit=JsonUtility.FromJson<BFit>(JsonUtility.ToJson(m))};
            if(observe)result.policies="none / need_observed";
            var a=new BCup(m,strength,false);var b=new BCup(m,strength,true,observe);
            int i=0;
            for(int t=0;t<=rows[rows.Count-1].ms;t+=10){
                while(i+1<rows.Count && rows[i+1].ms<=t)i++;
                Tick x=null,y=null;
                if(result.none.Count==0||result.none[result.none.Count-1].fault=="")result.none.Add(x=a.Step(rows[i],t));
                if(result.need.Count==0||result.need[result.need.Count-1].fault=="")result.need.Add(y=b.Step(rows[i],t));
                if(x==null&&y==null)break;
                if(result.failure<0&&(x?.fault!=""||y?.fault!=""))result.failure=t;
                if(result.first<0&&(x==null||y==null||x.hand!=y.hand||
                    !System.Linq.Enumerable.SequenceEqual(x.q,y.q)||x.pads!=y.pads))result.first=t;
            }
            return result;
        }
    }
}
