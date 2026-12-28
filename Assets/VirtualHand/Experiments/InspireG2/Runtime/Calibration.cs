using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    [Serializable] public sealed class Calibration
    {
        public const int WindowSize=8;
        public const float MinSpan=.10f, MaxAngleSd=.04f, MaxRatioSd=.025f;
        public string version="bench-v1",inputSource="",sampleSource="";
        public float open=1.08333f,closed=.19444f;
        public float[] neutral,half,flex,splay,opposed;
        public int[] firstFrame,lastFrame;
        public double[] firstTime,lastTime;
        public float[] angleSd,ratioSd,ratios;

        public Calibration Copy()
        {
            var c=(Calibration)MemberwiseClone();
            c.neutral=Dup(neutral);c.half=Dup(half);c.flex=Dup(flex);
            c.splay=Dup(splay);c.opposed=Dup(opposed);
            c.firstFrame=Dup(firstFrame);c.lastFrame=Dup(lastFrame);
            c.firstTime=Dup(firstTime);c.lastTime=Dup(lastTime);
            c.angleSd=Dup(angleSd);c.ratioSd=Dup(ratioSd);c.ratios=Dup(ratios);
            return c;
        }
        static T[] Dup<T>(T[] a)=>a==null?null:(T[])a.Clone();

        // Retained for v1 callers. A single raw vector cannot prove frame uniqueness
        // or stability. This method never writes into the active profile.
        public bool Capture(int i,float[] q,float ratio)=>false;

        internal static string Kind(string source)
        {
            switch(source)
            {
                case "SYNTHETIC":case "Points":return "Points";
                case "OPENXR_RIGHT":case "OpenXR":return "OpenXR";
                case "CONTACT_IMPORT":case "SYNTHETIC_CONTACT":case "Contact":return "Contact";
                case "MANUAL":case "Manual":return "Manual";
                case "DB8_LEFT_MIRRORED":case "DB8":return "DB8";
                default:return "";
            }
        }
        internal static bool Reject(string message,out string reason){reason=message;return false;}
        static bool Empty(Array value)=>value==null||value.Length==0;
        static bool Angles(float[] v)=>v?.Length==13&&Array.TrueForAll(v,x=>float.IsFinite(x)&&Abs(x)<=PI+.00001f);

        public bool Validate(string source,out string reason)
        {
            reason="";
            string expected=Kind(source);
            if(!float.IsFinite(open)||!float.IsFinite(closed)||open>5||closed<0||open-closed<MinSpan)
                return Reject("张手与对指间距反序或跨度不足 0.10 掌宽",out reason);
            if(version=="bench-v1")
            {
                // Original default recordings predate capture metadata and may
                // have an empty inputSource. Fitted v1 data cannot be verified.
                if(!string.IsNullOrEmpty(sampleSource)||
                   !string.IsNullOrEmpty(inputSource)&&(expected==""||Kind(inputSource)!=expected))
                    return Reject("标定来源不匹配",out reason);
                if(Abs(open-1.08333f)>1e-6f||Abs(closed-.19444f)>1e-6f||
                    !Empty(neutral)||!Empty(half)||!Empty(flex)||!Empty(splay)||!Empty(opposed)||
                    !Empty(firstFrame)||!Empty(lastFrame)||!Empty(firstTime)||!Empty(lastTime)||
                    !Empty(angleSd)||!Empty(ratioSd)||!Empty(ratios))
                    return Reject("旧版非默认标定缺少稳定窗，请重新采集",out reason);
                return true;
            }
            if(version!="bench-v2")return Reject("未知标定版本",out reason);
            if((expected!="OpenXR"&&expected!="Points"&&expected!="Contact")||Kind(inputSource)!=expected)
                return Reject("标定来源不匹配",out reason);
            // The Contact menu accepts both imported and synthesized recordings.
            // Binding only to its menu label would let a synthetic profile cross over.
            if(Kind(sampleSource)!=expected||sampleSource==expected||
               source!=expected&&sampleSource!=source)
                return Reject("标定与当前原始输入来源不一致",out reason);
            if(!Angles(neutral)||!Angles(half)||!Angles(flex)||!Angles(splay)||!Angles(opposed))
                return Reject("标定角度维度或数值错误",out reason);
            if(firstFrame?.Length!=5||lastFrame?.Length!=5||firstTime?.Length!=5||lastTime?.Length!=5||
               angleSd?.Length!=5||ratioSd?.Length!=5||ratios?.Length!=5)
                return Reject("缺少五个标定窗的证据",out reason);
            for(int i=0;i<5;i++)
            {
                double elapsed=lastTime[i]-firstTime[i];
                if(firstFrame[i]<0||lastFrame[i]-firstFrame[i]<WindowSize-1||lastFrame[i]<firstFrame[i]||
                   !double.IsFinite(elapsed)||firstTime[i]<0||elapsed<.05||elapsed>1.05000001||
                   (i>0&&(firstFrame[i]<=lastFrame[i-1]||firstTime[i]<=lastTime[i-1])))
                    return Reject("标定帧重用、乱序或时长异常",out reason);
                if(!(angleSd[i]>=0&&angleSd[i]<=MaxAngleSd&&ratioSd[i]>=0&&ratioSd[i]<=MaxRatioSd&&
                    ratios[i]>=0&&ratios[i]<=5))
                    return Reject("标定窗不稳定或含无效数值",out reason);
            }
            if(Abs(open-ratios[0])>1e-6f||Abs(closed-ratios[4])>1e-6f)
                return Reject("标定端点与采样记录不符",out reason);
            for(int i=1;i<5;i++)if(!Ordered(i,out reason))return false;
            return true;
        }
        internal bool Ordered(int i,out string reason)
        {
            reason="";
            if(i==1||i==2)
            {
                // A small but distinct intermediate pose is needed on each
                // non-thumb flexion channel before we apply piecewise mapping.
                for(int d=0;d<10;d++)if(d!=3&&d!=5)
                {
                    if(half[d]-neutral[d]<.03f || i==2&&flex[d]-half[d]<.03f)
                        return Reject("屈曲顺序或跨度不足，通道 "+(d+1),out reason);
                }
            }
            if(i==3&&Max(Abs(splay[3]-neutral[3]),Abs(splay[5]-neutral[5]))<.03f)
                return Reject("侧摆不足，请重新采集",out reason);
            if(i==4&&open-closed<MinSpan)return Reject("对指需比张手至少缩小 0.10 掌宽",out reason);
            return true;
        }
        public float Apply(int i,float v,Mechanism m)
        {
            if(neutral?.Length!=13)return v;
            float a=neutral[i];
            if(i==3||i==5)return Abs(splay[i]-a)>.02f?(v-a)*m.hi[i]/Abs(splay[i]-a):v;
            var end=i>=10?opposed:flex;
            if(end[i]<=a+.03f)return v;
            if(half[i]>a+.01f && half[i]<end[i]-.01f)
                return .5f*m.hi[i]*(v<=half[i]?InverseLerp(a,half[i],v):1+InverseLerp(half[i],end[i],v));
            return m.hi[i]*InverseLerp(a,end[i],v);
        }
    }

    public partial class Retarget
    {
        const int N=Calibration.WindowSize;
        readonly float[,] observations=new float[N,14];
        readonly int[] frames=new int[N];
        readonly double[] times=new double[N];
        int count,cursor,stage;
        Calibration draft;
        void InvalidateWindow()
        {
            prior=filtered=raw=null;
            count=cursor=stage=0;draft=null;
        }
        void Observe(float[] angles,float ratio,int index,double stamp)
        {
            for(int d=0;d<13;d++)observations[cursor,d]=angles[d];
            observations[cursor,13]=ratio;
            frames[cursor]=index;times[cursor]=stamp;
            cursor=(cursor+1)%N;count=Min(N,count+1);
        }
        public void ResetCalibration(string inputSource)
        {
            cal=new Calibration{inputSource=inputSource};
            InvalidateWindow();
        }
        public bool TryLoad(Calibration c,string inputSource,out string reason)
        {
            if(c==null)return Calibration.Reject("缺少标定",out reason);
            if(!c.Validate(inputSource,out reason))return false;
            if(source!=null&&!c.Validate(source,out reason))return false;
            cal=c.Copy();InvalidateWindow();reason="已读取标定 "+cal.version;return true;
        }
        public bool TryCapture(int i,out string reason)
        {
            if(i<0||i>=5||i!=0&&i!=stage)return Calibration.Reject("请按顺序采集，下一项 "+(stage+1),out reason);
            if(count!=N||raw==null)return Calibration.Reject("需连续 8 帧有效右手关键点",out reason);
            if(draft!=null&&stage>0&&frames[cursor]<=draft.lastFrame[stage-1])
                return Calibration.Reject("标定不能重复或重叠使用同一帧",out reason);
            double span=time-times[cursor];
            if(span<.05||span>1.05000001)return Calibration.Reject("标定窗时长异常",out reason);
            float[] avg=new float[13];
            float ratio=0,sdRatio=0,sdAngles=0;
            for(int d=0;d<14;d++)
            {
                double mean=0,sum=0;
                for(int j=0;j<N;j++)mean+=observations[j,d]/(double)N;
                for(int j=0;j<N;j++){double e=observations[j,d]-mean;sum+=e*e;}
                float sd=(float)Math.Sqrt(sum/N);
                if(d==13){ratio=(float)mean;sdRatio=sd;}
                else {avg[d]=(float)mean;sdAngles=Max(sdAngles,sd);}
            }
            if(sdAngles>Calibration.MaxAngleSd||sdRatio>Calibration.MaxRatioSd||!(ratio>=0&&ratio<=5))
                return Calibration.Reject($"请稳住 8 帧，角度波动 {sdAngles:F3} rad，间距波动 {sdRatio:F3} 掌宽",out reason);
            var candidate=i==0?new Calibration{
                version="bench-v2",inputSource=Calibration.Kind(source),sampleSource=source,
                firstFrame=new int[5],lastFrame=new int[5],firstTime=new double[5],lastTime=new double[5],
                angleSd=new float[5],ratioSd=new float[5],ratios=new float[5]}:draft.Copy();
            candidate.firstFrame[i]=frames[cursor];candidate.lastFrame[i]=frame;
            candidate.firstTime[i]=times[cursor];candidate.lastTime[i]=time;
            candidate.ratios[i]=ratio;candidate.angleSd[i]=sdAngles;candidate.ratioSd[i]=sdRatio;
            if(i==0){candidate.neutral=avg;candidate.open=ratio;}
            if(i==1)candidate.half=avg;
            if(i==2)candidate.flex=avg;
            if(i==3)candidate.splay=avg;
            if(i==4){candidate.opposed=avg;candidate.closed=ratio;}
            if(!candidate.Ordered(i,out reason))return false;
            if(i==4)
            {
                if(!candidate.Validate(source,out reason))return false;
                cal=candidate;InvalidateWindow();
                reason="五点标定已生效 "+cal.version;
            }
            else
            {
                draft=candidate;stage=i+1;
                reason=$"已暂存 {stage}/5，仍使用上一版，角度波动 {sdAngles:F3} rad";
            }
            return true;
        }
    }
}
