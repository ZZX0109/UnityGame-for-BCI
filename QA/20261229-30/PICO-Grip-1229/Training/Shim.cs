// This fixture runs off-device with synthetic observations. Geometry, XR hardware,
// Unity dynamics, frame scheduling and scoring are deliberately out of scope.
using System;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using System.Linq;
internal enum SeatedHandSide { Left,Right }
internal interface ITrackedJointEpochSource {}
internal struct TrackedJointSample { public int JointId; public bool IsValid; public Pose Pose; }
internal sealed class XRHandSubsystem {
  [Flags] internal enum UpdateSuccessFlags {None=0, LeftHandJoints=1,RightHandJoints=2,Both=3}
  internal enum UpdateType{Dynamic,BeforeRender}
  internal XRHand leftHand,rightHand;
}
internal struct XRHand {
  public bool isTracked;
  internal XRHandJointID missing;
  internal XRHandJoint GetJoint(XRHandJointID id)=>new XRHandJoint{valid=id!=missing,id=id};
}
internal struct XRHandJoint{
  public bool valid; public XRHandJointID id;
  public int trackingState=>valid?1:0;
  public bool TryGetRadius(out float r){ r=.008f;return valid; }
  public bool TryGetPose(out Pose p){
    var x=id==XRHandJointID.LittleProximal?.08f:id==XRHandJointID.IndexTip?.04f:0;
    p=new Pose(new Vector3(x,0,0),Quaternion.identity);
    return valid;
  }
}
namespace UnityEngine{
  public static class Time{ public static int frameCount;public static double realtimeSinceStartupAsDouble; }
  public static class Debug{ public static void Log(string s){} }
  public struct Pose{ public Vector3 position;public Quaternion rotation; public Pose(Vector3 p,Quaternion q){ position=p;rotation=q;} }
  public struct Vector3{
    public float x,y,z;
    public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
    public static Vector3 right=>new Vector3(1,0,0);
    public static Vector3 operator+(Vector3 a,Vector3 b)=>new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);
    public static Vector3 operator-(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
    public static Vector3 operator*(Vector3 a,float k)=>new Vector3(k*a.x,k*a.y,k*a.z);
    public static float Dot(Vector3 a,Vector3 b)=>a.x*b.x+a.y*b.y+a.z*b.z;
    public static float Distance(Vector3 a,Vector3 b){var p=a-b;return (float)Math.Sqrt(p.x*p.x+p.y*p.y+p.z*p.z);}
    public static bool operator==(Vector3 a,Vector3 b)=>Distance(a,b)==0;
    public static bool operator!=(Vector3 a,Vector3 b)=>!(a==b);
  }
  public struct Quaternion{
    public float x,y,z,w;
    public static Quaternion identity=>new Quaternion{w=1};
    public static float Dot(Quaternion a,Quaternion b)=>a.x*b.x+a.y*b.y+a.z*b.z+a.w*b.w;
    // Only identity rotation is part of this fixture. Never silently simulate wrist dynamics.
    static void RequireIdentity(Quaternion q){if (q.w!=1 || q.x!=0 || q.y!=0 || q.z!=0)throw new NotSupportedException();}
    public static Quaternion Normalize(Quaternion q){RequireIdentity(q);return q;}
    public static Quaternion Inverse(Quaternion q){RequireIdentity(q);return q;}
    public static Quaternion operator*(Quaternion q,Quaternion other){RequireIdentity(q);RequireIdentity(other);return q;}
    public static Vector3 operator*(Quaternion q,Vector3 v){RequireIdentity(q);return v;}
    public static bool operator==(Quaternion a,Quaternion b)=>a.w==b.w && a.x==b.x && a.y==b.y && a.z==b.z;
    public static bool operator!=(Quaternion a,Quaternion b)=>!(a==b);
    public static Quaternion FromToRotation(Vector3 a,Vector3 b)=>throw new NotSupportedException();
  }
  public static class Mathf{
    public static float Min(float a,float b)=>Math.Min(a,b);
    public static float Max(float a,float b)=>Math.Max(a,b);
    public static float Lerp(float a,float b,float t)=>a+(b-a)*t;
  }
}
namespace Training{
  internal sealed class Space {public Vector3 position; public Quaternion rotation=Quaternion.identity;}
  internal sealed class BilateralProp{
     public int Id,SupportMask;
     public SeatedHandSide? Holder,SecondHolder;
     public bool Held;
     public Space Body=new Space();
     public void ClearOwnership(){Holder=null;SecondHolder=null;Held=false;SupportMask=0;}
  }
  internal sealed partial class Entry{
    internal readonly BareHandTrackingSource Source=new BareHandTrackingSource{Epoch=8};
    internal TrackedDesk training=new TrackedDesk();
    Space space=new Space();
    Vector3 origin;
    Quaternion rotation=Quaternion.identity;
    long previousEpoch=-1,originId,last=-1;
    int step;
    bool leftValid,rightValid;
    System.IO.TextWriter writer=System.IO.TextWriter.Null;
    void Drive(){} // intentionally no physical simulation
    internal bool[] accepted=new bool[2];
    internal string[] kind={"hold","hold"};
    Admission.Gate[] gate={new Admission.Gate(),new Admission.Gate()};
    internal int probes;
    void Probe(int h,BareHandJointFrame input,BareHandJointFrame other,bool fresh,bool otherFresh){
       ++probes;
       var now=Time.realtimeSinceStartupAsDouble;
       input.TryGetJoint(XRHandJointID.IndexProximal,out var a);
       input.TryGetJoint(XRHandJointID.LittleProximal,out var b);
       float width=Vector3.Distance(a.position,b.position);
       bool valid=fresh && Timely(input,now);
       accepted[h]=gate[h].Accept(originId+Source.Epoch,input.Sequence,valid,width,input.PinchDistanceM);
       training.objects[h].Feed(h,accepted[h],now,kind[h]);
    }
    internal void Tick(double now){Time.realtimeSinceStartupAsDouble=now;ContactStep();}
  }
  internal sealed partial class TrackedDesk{
    internal Contact[] objects={new Contact(601),new Contact(602)};
    internal long DynamicSequence,LeftSequence,RightSequence,Epoch;
    internal bool isFresh,isStale;
    public string[] events=new string[2];
    public void ObserveKnifeSolve(){}
    public void Step(int step,bool fresh,double now,double dynamicAt){
       isFresh=fresh;isStale=!Recent(dynamicAt,now);
       for(int i=0;i<2;i++){
          var c=objects[i];events[i]=c.Pending;
          if(fresh)c.Resolve(false);
          if(!fresh||isStale)c.ExpireRecovery(now);
       }
    }
  }
}

