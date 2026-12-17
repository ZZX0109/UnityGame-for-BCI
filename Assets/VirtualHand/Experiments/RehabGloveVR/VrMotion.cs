using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.GloveVR
{
    public enum WristInput { Optical, Simulated, Fixed }
    public enum DigitInput { Demo, Optical, Manual, Device, Mirror, MirrorOptical }
    public struct WristSample
    {
        public long seq,epoch;
        public double time;
        public bool valid;
        public Pose pose;
        public static WristSample At(long seq,long epoch,double time,Pose pose)=>new WristSample{
            seq=seq,epoch=epoch,time=time,pose=pose,valid=double.IsFinite(time)&&
            float.IsFinite(pose.position.sqrMagnitude)&&Math.Abs(Quaternion.Dot(pose.rotation,pose.rotation)-1)<.002f};
    }
    // All poses here are tracking-space metres. Never borrow a later pose for an older sample.
    public sealed class WristHistory
    {
        readonly WristSample[] buffer=new WristSample[64];
        int next,count;
        public long received,lost,reacquired;
        public double longestLoss,jump,invalidAt=-1;
        public WristSample Latest=>count==0?default:buffer[(next+63)%64];
        public void Reset(){count=next=0;}
        public void Add(WristSample p)
        {
            var last=Latest;
            if(count>0 && last.epoch!=p.epoch)Reset();
            if(count>0&&(p.seq<=last.seq||p.time<=last.time))return;
            received++;
            if(!p.valid)
            {
                lost++;if(invalidAt<0)invalidAt=p.time;
                Reset();
            }
            else
            {
                if(invalidAt>=0){longestLoss=Math.Max(longestLoss,p.time-invalidAt);reacquired++;invalidAt=-1;}
                if(count>0&&last.valid)jump=Math.Max(jump,Vector3.Distance(last.pose.position,p.pose.position));
            }
            buffer[next]=p;next=(next+1)%64;count=Math.Min(count+1,64);
        }
        public bool Match(double t,double uncertainty,out WristSample w)
        {
            w=default;
            if(!double.IsFinite(t)||!(uncertainty>=0&&uncertainty<=.05))return false;
            for(int n=0;n<count;n++){
                var r=buffer[(next+63-n)%64];
                if(r.time>t+1e-7)continue;
                if(!r.valid||t-r.time+uncertainty>.05)return false;
                w=r;return true;
            }
            return false;
        }
    }

    // Only an authorised, independently synchronised adapter may enqueue a decoded observation.
    public sealed class VrReadOnly
    {
        public readonly ReadOnlyGlove Source=new ReadOnlyGlove("verified-five",256);
        public int Refused {get;private set;}
        public int Submitted,Delivered,Flushed,Accepted;
        public volatile bool Invalidated;
        public readonly struct Stamp
        {
            public readonly double device,received,error;
            public Stamp(double a,double b,double c){device=a;received=b;error=c;}
        }
        readonly Dictionary<(int,long),Stamp> stamps=new();
        public bool Submit(GloveFrame f,double receiveUnity,double offset,double uncertainty)
        {
            lock(stamps){
            Submitted++;
            if(f==null||!Source.IsConnected||!double.IsFinite(receiveUnity)||!double.IsFinite(offset)||
               !(uncertainty>=0&&uncertainty<=.05)||f.Origin!=GloveProvenance.Measured||f.Mirror||
               !f.Sane()||f.SourceId!=Source.Name||f.Provenance!=Source.Provenance)
            {Invalidated=true;Refused++;return false;}
            var x=f.Clone();x.TimeS+=offset;x.ReceivedS=receiveUnity;
            int dropped=Source.Overwrites;
                var ok=Source.Submit(x);
                if(Source.Overwrites!=dropped){
                    foreach(var key in new List<(int,long)>(stamps.Keys))
                        if(key.Item1==(int)x.Hand)stamps.Remove(key);
                }
                if(ok){stamps[((int)x.Hand,x.Sequence)]=new Stamp(f.TimeS,receiveUnity,uncertainty);Accepted++;}
                else {Refused++;if(Source.LatestIssue=="invalid")Invalidated=true;}
                return ok;
            }
        }
        public bool Pop(SeatedHandSide hand,double now,out GloveFrame f,out Stamp stamp)
        {
            lock(stamps){
                stamp=default;
                if(!Source.TryReadFrame(hand,now,out f))return false;
                if(!string.IsNullOrEmpty(f.Fault))return true;
                Delivered++;
                var key=((int)hand,f.Sequence);
                if(!stamps.TryGetValue(key,out stamp)&&string.IsNullOrEmpty(f.Fault))f.Fault="invalid";
                stamps.Remove(key);return true;
            }
        }
        public void Flush(){lock(stamps){Flushed+=stamps.Count;Source.Discard();stamps.Clear();Invalidated=false;}}
    }

    public sealed class Dwell
    {
        public float Fill {get;private set;}
        string last;
        bool latched;
        public bool Selecting=>last!=null&&!latched;
        public bool Step(string key,float dt)
        {
            if(key==null){last=null;latched=false;Fill=0;return false;}
            if(latched)return false;
            if(key!=last){last=key;Fill=0;}
            Fill=Mathf.Min(1,Fill+Mathf.Clamp(dt,0,.1f)/.85f);
            if(Fill<1)return false;
            latched=true;return true;
        }
    }

    [Serializable] public sealed class WristFit
    {
        public string model="Elena-2",source;
        public int side;
        public Vector3 translation;
        public Quaternion rotation=Quaternion.identity;
        public Pose Apply(Pose raw)=>new Pose(raw.position+raw.rotation*translation,raw.rotation*rotation);
        public bool Align(Pose raw,Pose desired)
        {
            var delta=Quaternion.Inverse(raw.rotation)*(desired.position-raw.position);
            var q=Quaternion.Inverse(raw.rotation)*desired.rotation;
            if(!(delta.magnitude<=.085f&&Quaternion.Angle(q,Quaternion.identity)<50))return false;
            translation=delta;rotation=q;return true;
        }
    }
    // A short stationary observation, independent of display refresh and head dwell time.
    internal sealed class CurlWindow
    {
        const int N=64;
        readonly double[] ts=new double[N];
        readonly float[,] samples=new float[N,5];
        int pos,count;
        public void Reset(){count=pos=0;}
        public void Add(double t,float[] raw)
        {
            if(!double.IsFinite(t)||raw==null||raw.Length!=5){Reset();return;}
            if(count>0){
                var dt=t-ts[(pos+N-1)%N];
                if(dt<=0)return;
                if(dt>.1)Reset();
            }
            for(int i=0;i<5;i++){
                if(!(raw[i]>=0&&raw[i]<=1)){Reset();return;}
                samples[pos,i]=raw[i];
            }
            ts[pos]=t;pos=(pos+1)%N;count=Math.Min(count+1,N);
        }
        public bool Read(double time,out float[] median)
        {
            median=new float[5];
            if(count<8||time<ts[(pos+N-1)%N]||time-ts[(pos+N-1)%N]>.12)return false;
            int n=0;
            while(n<count&&time-ts[(pos+N-1-n)%N]<=.45)n++;
            if(n<8||ts[(pos+N-1)%N]-ts[(pos+N-n)%N]<.25)return false;
            float[] values=new float[n];
            for(int i=0;i<5;i++){
                for(int j=0;j<n;j++)values[j]=samples[(pos+N-1-j)%N,i];
                Array.Sort(values);
                if(values[n-1-n/10]-values[n/10]>.09f)return false;
                median[i]=values[n/2];
                if(Mathf.Abs(samples[(pos+N-1)%N,i]-median[i])>.09f)return false;
            }
            return true;
        }
    }
    public static class VrMath
    {
        public static Pose Anchor(Pose head,float below,float distance)
        {
            var flat=Vector3.ProjectOnPlane(head.rotation*Vector3.forward,Vector3.up);
            if(flat.sqrMagnitude<.01f)throw new InvalidOperationException("请平视前方再对齐");
            var q=Quaternion.LookRotation(flat.normalized,Vector3.up);
            return new Pose(head.position+q*new Vector3(0,-below,distance),q);
        }
        internal static bool Optical(BareHandJointFrame f,float[] values)
        {
            for(int i=0;i<5;i++)
            {
                var start=BareHandJointFrame.FingerStarts[i];
                for(int j=0;j<(i==0?4:5);j++)if(!f.TryGetJoint(start+j,out _))return false;
                var a=f.GetFingerAngles(i);
                if(!float.IsFinite(a.Middle+a.Distal+a.Base))return false;
                values[i]=Mathf.Clamp01((Mathf.Abs(a.Base)+Mathf.Abs(a.Middle)+Mathf.Abs(a.Distal))/(i==0?150:220));
            }
            return true;
        }
        public static float Wave(double seconds)
        {
            float t=(float)(seconds%3.65);
            return Mathf.SmoothStep(0,1,Mathf.InverseLerp(.38f,.78f,t))*Mathf.SmoothStep(1,0,Mathf.InverseLerp(2.08f,2.47f,t));
        }
        public static float[] Demo(Exercise task,int index,float amount)
        {
            var a=new float[5];
            for(int j=0;j<5;j++)a[j]=task==Exercise.Finger?(index==j?amount:0):
                task==Exercise.Opposition?(j<=1?amount:0):task==Exercise.Cup?.65f*amount:amount;
            return a;
        }
    }
}
