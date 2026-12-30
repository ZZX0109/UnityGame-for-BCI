#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    // Editor-only collision telemetry. Never writes body state or contact data.
    public sealed class PicoTableContactProbe : MonoBehaviour
    {
        [Serializable] struct Hit
        {
            public double fixedTime;
            public bool enter;
            public int count,basePoints,wallPoints;
            public float separationMm;
            public Vector3 point,normal,impulse,relativeVelocity,position,velocity,spin;
            public Quaternion rotation;
        }
        readonly List<Hit> hits=new List<Hit>(256);
        [Serializable] struct Detail
        {
            public int hit,index;
            public float separationMm;
            public Vector3 point,normal;
            public bool disc;
        }
        readonly List<Detail> points=new List<Detail>(256);
        internal bool ObserveManifold;
        internal double LastImpulse { get; private set; }=double.NegativeInfinity;
        internal float NormalImpulse { get; private set; }
        public Collider Table;
        public Rigidbody Body;
        void OnCollisionEnter(Collision collision)=>Capture(collision,true);
        void OnCollisionStay(Collision collision)=>Capture(collision,false);
        void Capture(Collision c,bool enter)
        {
            if(!Table||!Body||c.collider!=Table||c.contactCount==0)return;
            var hit=new Hit{fixedTime=Time.fixedTimeAsDouble,enter=enter,count=c.contactCount,
                impulse=c.impulse,relativeVelocity=c.relativeVelocity,position=Body.position,
                rotation=Body.rotation,velocity=Body.velocity,spin=Body.angularVelocity};
            for(int i=0;i<c.contactCount;i++)
            {
                var point=c.GetContact(i);
                if(ObserveManifold)
                    points.Add(new Detail{hit=hits.Count,index=i,point=point.point,normal=point.normal,
                        separationMm=point.separation*1000,disc=point.thisCollider is MeshCollider});
                if(point.thisCollider is MeshCollider)hit.basePoints++;
                if(point.thisCollider is BoxCollider)hit.wallPoints++;
                if(i>0 && point.separation*1000>=hit.separationMm)continue;
                hit.separationMm=point.separation*1000;
                hit.point=point.point;
                hit.normal=point.normal;
            }
            if(ObserveManifold && hit.basePoints>0 && Vector3.Dot(hit.impulse,Table.transform.up)>0)
            {
                LastImpulse=hit.fixedTime;
                NormalImpulse=Vector3.Dot(hit.impulse,Table.transform.up);
            }
            hits.Add(hit);
        }
        public void Save(string file)
        {
            using var output=new StreamWriter(File.Open(file,FileMode.CreateNew));
            foreach(var hit in hits)output.WriteLine(JsonUtility.ToJson(hit));
            if(!ObserveManifold)return;
            using var detail=new StreamWriter(File.Open(Path.Combine(Path.GetDirectoryName(file),"manifold.ndjson"),FileMode.CreateNew));
            foreach(var point in points)detail.WriteLine(JsonUtility.ToJson(point));
        }
    }

    // Isolated editor experiment. No velocity or pose assignments. Apply at most
    // one bounded resistive torque per actual cup-base impulse, after release.
    public sealed class PicoRollingProbe : MonoBehaviour
    {
        public PicoTableContactProbe Contact;
        public float Rate;
        public bool Released;
        public int Steps;
        public float PeakAcceleration;
        // Eligibility is evaluated identically in both arms. One free fall,
        // at most one pulse. Never replay an expired contact.
        public MeshCollider PulseBase;
        public bool PulseOnly;
        public double GateTime;
        public float Arc,Offset,Impulse,NormalSpeed,Returning;
        double consumed=double.NegativeInfinity;
        void FixedUpdate()
        {
            if(!Released || !Contact || !Contact.Body || !Contact.Table)return;
            double hit=Contact.LastImpulse;
            if(hit<=consumed)return;
            consumed=hit;
            if(Math.Abs(Time.fixedTimeAsDouble-hit-Time.fixedDeltaTime)>1e-6)return;
            Rigidbody rb=Contact.Body;
            if(rb.isKinematic || !rb.useGravity || rb.IsSleeping() || rb.TryGetComponent<ConfigurableJoint>(out _))return;
            Vector3 roll=Vector3.ProjectOnPlane(rb.angularVelocity,Contact.Table.transform.up);
            if(PulseOnly)
            {
                if(GateTime>0 || !PulseBase || !PulseBase.enabled || PulseBase.attachedRigidbody!=rb ||
                   !PulseBase.sharedMesh || !Contact.Table.enabled || !rb.detectCollisions)return;
                var up=Contact.Table.transform.up;
                var dt=Time.fixedDeltaTime;
                float radius=PulseBase.transform.TransformVector(Vector3.right*PulseBase.sharedMesh.bounds.extents.x).magnitude;
                float delta=radius*roll.magnitude*dt;
                float threshold=PulseBase.contactOffset+Contact.Table.contactOffset;
                float impulse=Contact.NormalImpulse;
                float speed=Vector3.Dot(rb.velocity,up);
                float returning=Vector3.Dot(Vector3.Cross(roll,rb.rotation*Vector3.up),up);
                if(!(threshold>0 && delta>threshold && impulse>rb.mass*Mathf.Max(0,-Vector3.Dot(Physics.gravity,up))*dt &&
                     speed<0 && returning>0))return;
                GateTime=hit;
                Arc=delta;
                Offset=threshold;
                Impulse=impulse;
                NormalSpeed=speed;
                Returning=returning;
            }
            if(roll.sqrMagnitude<=1e-8f || !(Rate>0 && Rate*Time.fixedDeltaTime<1))return;
            Vector3 alpha=-Rate*roll;
            rb.AddTorque(alpha,ForceMode.Acceleration);
            Steps++;
            PeakAcceleration=Mathf.Max(PeakAcceleration,alpha.magnitude);
        }
    }

    /// <summary>
    /// Exercise the real ADL5 scene and tracked replay route. The only writes to
    /// the lab select its offline source, Pour and the chosen guard configuration.
    /// Only explicit diagnostic trials change a local profile or the step interval.
    /// No change to gravity, the host, or the object's pose/ownership.
    /// Explicit landing tests vary a solver setting or a collider's contact
    /// envelope or partition the same closed base without changing its outline.
    /// Editor fault injection changes only the proposed anchor after contact.
    /// </summary>
    public sealed class PicoGripJourneyTests
    {
        const string ScenePath="Assets/VirtualHand/Experiments/BareHandFreedom/DailyTaskLab.unity";
        const string Assembly=", Neuralife.VirtualHand.BareHandFreedom";
        const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        const int Rate=72, Start=70;
        static readonly Type Lab=Type.GetType("Neuralife.VirtualHand.DailyTaskLab"+Assembly,true);
        static readonly Type Interaction=Type.GetType("Neuralife.VirtualHand.DailyInteraction"+Assembly,true);
        static readonly FieldInfo Hook=Interaction.GetField("TestAnchor",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
        static object Get(object o,string name)
        {
            var t=o.GetType();
            var p=t.GetProperty(name,Fields);
            if(p!=null)return p.GetValue(o);
            return t.GetField(name,Fields).GetValue(o);
        }

        enum Action { Calibration, Spike, Sustained, Lift, Stationary, Translate, Rotate, Release, TableRelease, SlowTranslate, ImmediateLift, TiltedRelease, SwitchFinger, RollOpen, ReverseOpen, BottleReturn, BandProbe, Band0, Band30, Band50, Band65, ModerateImpact, Little, Thumb, Wrist, Whole, Focus, Impact }
        [Serializable] sealed class Input
        {
            public string side;
            public int frame;
            public double time;
            public Pose head=Pose.identity;
            public Pose[] tracked=new Pose[26];
            public bool[] valid=new bool[26];
        }

        // Synthetic millimetre landmarks around PourTask's unchanged 90 mm
        // outer cup and bottle walls. Mirror in the world sagittal plane. The
        // fingers approach the walls from opposite sides, open and withdraw.
        static float press;
        static Vector3 Local(int j,float open)
        {
            if(j==0)return new Vector3(-60,80,-82);
            if(j==1)return new Vector3(-60,80,-35);
            if(j==2)return new Vector3(-44,100,-58);
            if(j==3)return new Vector3(-16,109,-59-7*open);
            if(j==4)return new Vector3(6,108,-54-19*open);
            if(j==5)return new Vector3(26,104,-43-35*open);
            int finger=(j-6)/5;
            float y=108-20*finger;
            switch((j-6)%5)
            {
                case 0:return new Vector3(-60,80+(y-80)*.55f,-49);
                case 1:return new Vector3(-57,y,6);
                case 2:return new Vector3(-43-11*open,y,39);
                case 3:return new Vector3(-19-23*open,y,52+10*open);
                default:return new Vector3(6-36*open,y,49+30*open-(finger==0||finger==3?press*(1-open):0));
            }
        }
        const float BandDisplacement=6.4f;
        static bool IsBand(Action a)=>a==Action.Band0 || a==Action.Band30 || a==Action.Band50 || a==Action.Band65;
        static bool Interruption(Action action)=>(int)action>=(int)Action.Little;
        static bool Two(Action action)=>Interruption(action)||action==Action.ModerateImpact||action==Action.Spike||action==Action.Sustained||action==Action.Calibration;
        static float Transit(int i,int start,int ticks)=>Mathf.InverseLerp(start,start+ticks,i);
        static int Roll(Action a)=>a==Action.RollOpen?1:a==Action.ReverseOpen?-1:0;
        static int Begin(Action action)=>action==Action.ImmediateLift?35:Start;
        static int OpenAt(Action action)
        {
            int at=Begin(action)+84;
            switch(action)
            {
                case Action.BandProbe:return at+280;
                case Action.Stationary:return at+Rate*10;
                case Action.SlowTranslate:return at+2*Rate+20;
                case Action.Translate:return at+Rate+20;
                case Action.Rotate:return at+2*Rate+20;
                case Action.BottleReturn:
                case Action.TableRelease:return at+Rate+20;
                default:return at;
            }
        }
        static Input Synthetic(Action action,int i,bool right)
        {
            float sign=right?-1:1;
            var sample=new Input{frame=i,time=i/(double)Rate,side=right?"Right":"Left"};
            float open=1-Transit(i,16,16)+Transit(i,OpenAt(action),15);
            float h=.10f*Transit(i,Begin(action),Rate);
            int move=Begin(action)+84;
            float dx=0,angle=0;
            if(action==Action.TableRelease||action==Action.BottleReturn)h-=.10f*Transit(i,move,Rate);
            if(action==Action.Translate||action==Action.SlowTranslate)
                dx=-.20f*Transit(i,move,action==Action.SlowTranslate?2*Rate:Rate);
            if(action==Action.Rotate)
                angle=45*(Transit(i,move,Rate)-Transit(i,move+Rate,Rate));
            if(right&&!Two(action)&&action!=Action.BottleReturn){h=dx=angle=0;open=1;}
            var origin=new Vector3(-sign*.103f+dx,-.355f+h,.395f);
            if(right&&!Two(action)&&action!=Action.BottleReturn)origin+=new Vector3(.10f,.05f,-.04f);
            var q=Quaternion.AngleAxis(angle,Vector3.up);
            if(!right && action==Action.TiltedRelease)
                q=Quaternion.AngleAxis(6*Transit(i,90,52),Vector3.forward);
            // Open during, rather than after, signed wrist rotation. Keep
            // the original wrist pivot, aperture ramp and approach unchanged.
            if(!right && Roll(action)!=0)
                q=Quaternion.AngleAxis(Roll(action)*6*Transit(i,OpenAt(action)-8,16),Vector3.forward);
            var wrist=Vector3.Scale(Local(0,0),new Vector3(sign,1,1))*.001f;
            for(int j=0;j<26;j++)
            {
                float roll=action==Action.SwitchFinger&&!right&&j>=6&&j<=10?
                    Transit(i,70,12)-Transit(i,122,12):0;
                var raw=Local(j,Mathf.Max(open,roll));
                if(!right && j>=2 && j<=5)
                {
                    // Input jitter only, never modify any contact, body or decision.
                    if(action==Action.BandProbe && i>=80 && i<400 && (i-80)%16==0)
                        raw.z-=1+(i-80)/16;
                    if(IsBand(action) && i>=90 && i<93)raw.z-=BandDisplacement;
                }
                raw.x*=sign;
                sample.tracked[j].position=origin+wrist+q*(raw*.001f-wrist);
                sample.valid[j]=true;
            }
            for(int j=0;j<26;j++)
            {
                bool tip=j==5||j>=10&&j%5==0;
                int a=j<2?0:tip?j-1:j;
                var forward=(sample.tracked[j<2?12:a+1].position-sample.tracked[a].position).normalized;
                var hint=j>=2&&j<=5?-Vector3.forward:Vector3.forward;
                if(j<2||j>=6&&!tip&&(j-6)%5<=1)hint=Vector3.left*sign;
                sample.tracked[j].rotation=Quaternion.LookRotation(forward,q*hint);
            }
            if(!right && i>=90 && i<93)
            {
                if(action==Action.Little)sample.valid[25]=false;
                if(action==Action.Thumb)sample.valid[5]=false;
                if(action==Action.Wrist)sample.valid[0]=false;
                if(action==Action.Whole)Array.Clear(sample.valid,0,sample.valid.Length);
            }
            return sample;
        }

        [Serializable] sealed class Tick
        {
            public int frame,mask,target,scoredSteps;
            public string panelHint,panelState;
            public float tablePenetrationMm,bodyPenetrationMm,baseDepthMm,wallDepthMm,tableTopY;
            public float baseContactOffset;
            public int velocityIterations,basePieces,distalMask,rollingSteps;
            public float rollingRate,peakAcceleration;
            public double gateTime;
            public float rollArc,rollOffset,rollImpulse,rollSpeed,rollReturning;
            public Vector3 velocity,spin;
            public Pose rendered;
            public bool hasJoint,releaseOption,palmOption;
            public string drive;
            public bool originalOpening;
            public float cupTiltDeg;
            public Quaternion desiredRotation,secondRotation;
            public string secondDrive;
            public bool secondReleased;
            public float secondDepthMm,fixedDelta,linearSpring;
            public Vector3 secondGoal;
            public string ccd;
            public bool success,protection;
            public long revision,scoredRevision;
            public double fixedTime,sampleUs,executorUs;
            public double readSkinUs,contactUs;
            public int walls,narrow,skippedVertices;
            public long sampleBytes,executorBytes,editorFrameBytes;
            public ulong physicsStep;
            public bool bound,other,released;
            public ulong generation,secondGeneration;
            public string owner,secondOwner;
            public float thumbMm,indexMm,middleMm,ringMm,littleMm,slipMm,angleError;
            public Vector3 position,goal,secondPosition;
            public Quaternion rotation;
            public string fault;
        }

        // Partition the original convex cylinder into exact, closed sectors.
        // The rendered profile, total volume and external ring are unchanged.
        // Multiple contact manifolds can support opposite edges of a rocking cup.
        static void SplitBase(MeshCollider disc,List<Object> owner,int count)
        {
            Assert.IsTrue(disc && disc.convex && disc.sharedMesh && disc.sharedMesh.isReadable);
            Assert.AreEqual("Base",disc.name);
            var mesh=disc.sharedMesh;
            float originalOffset=disc.contactOffset;
            var ring=new List<Vector3>();
            foreach(var point in mesh.vertices)
            {
                Vector3 flat=new Vector3(point.x,0,point.z);
                if(flat.sqrMagnitude<1e-9f)continue;
                Assert.AreEqual(.5f,flat.magnitude,1e-4f);
                if(!ring.Exists(v=>(v-flat).sqrMagnitude<1e-10f))ring.Add(flat);
            }
            ring.Sort((a,b)=>Mathf.Atan2(a.z,a.x).CompareTo(Mathf.Atan2(b.z,b.x)));
            Assert.GreaterOrEqual(ring.Count,12);
            Assert.AreEqual(0,ring.Count%count);
            int arc=ring.Count/count;
            for(int sector=0;sector<count;sector++)
            {
                int edge=arc+2;
                var verts=new Vector3[edge*2];
                for(int i=0;i<edge;i++)
                {
                    var xz=i==0?Vector3.zero:ring[(sector*arc+i-1)%ring.Count];
                    verts[i]=xz+Vector3.up*mesh.bounds.min.y;
                    verts[i+edge]=xz+Vector3.up*mesh.bounds.max.y;
                }
                var faces=new List<int>();
                for(int i=1;i<=arc;i++)
                {
                    faces.AddRange(new[]{0,i,i+1,edge,edge+i+1,edge+i});
                }
                for(int i=0;i<edge;i++)
                {
                    int next=(i+1)%edge;
                    faces.AddRange(new[]{i,i+edge,next+edge,i,next+edge,next});
                }
                var piece=new Mesh{name="Vessel base sector "+sector};
                owner.Add(piece);
                piece.vertices=verts;piece.SetTriangles(faces,0);
                MeshCollider col=disc;
                if(sector!=0)
                {
                    var node=new GameObject(piece.name);
                    node.layer=disc.gameObject.layer;
                    node.transform.SetParent(disc.transform,false);
                    col=node.AddComponent<MeshCollider>();
                    col.convex=true;
                }
                col.sharedMesh=piece;
                // A new PhysX shape adopts the scene default during assignment.
                col.contactOffset=originalOffset;
            }
        }

        [Serializable] sealed class SkinLine
        {
            public long revision;
            public bool display;
            public Vector3 rendererScale;
            public int vertices,visible,inside,cavity,deepest=-1,nearest=-1;
            public string nearestBone,deepestBone;
            public int tableVertex=-1;
            public float wallMm,tableMm,minEnvelopeMm=100,skinDeltaMm,boneErrorMm,alternateErrorMm;
            public int[] inWall=new int[6];
            public float[] minimumMm={100,100,100,100,100,100};
            public Vector3 atDepth,atMinimum;
        }

        // Sample all left-hand vertices independently. No access to mutable
        // sampler snapshots and no change to any contact, score or transform.
        sealed class SkinStudy : IDisposable
        {
            internal Transform body;
            internal SkinnedMeshRenderer renderer;
            internal IReadOnlyList<int> digit;
            internal BoxCollider[] walls;
            internal BoxCollider worktop;
            readonly Mesh baked=new Mesh();
            readonly List<Vector3> points=new List<Vector3>(), compare=new List<Vector3>();
            readonly Matrix4x4[] boxFromCup=new Matrix4x4[16];
            readonly Vector3[] scales=new Vector3[16];
            readonly Vector3[] centers=new Vector3[16], halfSize=new Vector3[16];
            readonly List<SkinLine> history=new List<SkinLine>();
            bool[] visible;
            string[] labels;
            internal bool includeApproach;
            internal string exportPrefix;
            internal SkinnedMeshRenderer cuff,proximal;
            // Save the two actual skinned surfaces and the unmodified colliders
            // in the same world frame for independent face/box clipping.
            void ExportSkin(long revision)
            {
                using var b=new BinaryWriter(File.Open(exportPrefix+"-"+revision+".skinbin",FileMode.CreateNew));
                void V(Vector3 v){b.Write(v.x);b.Write(v.y);b.Write(v.z);}
                void Box(BoxCollider c)
                {
                    var inverse=c.transform.worldToLocalMatrix;
                    for(int r=0;r<3;r++)for(int k=0;k<4;k++)b.Write(inverse[r,k]);
                    V(c.center);V(c.size*.5f);
                    var s=c.transform.lossyScale;
                    V(new Vector3(Mathf.Abs(s.x),Mathf.Abs(s.y),Mathf.Abs(s.z)));
                }
                void Geometry(SkinnedMeshRenderer skin,List<Vector3> vertices)
                {
                    b.Write(vertices.Count);
                    var matrix=skin.transform.localToWorldMatrix;
                    foreach(var v in vertices)V(matrix.MultiplyPoint3x4(v));
                    var triangles=skin.sharedMesh.triangles;
                    b.Write(triangles.Length);
                    foreach(int i in triangles)b.Write(i);
                }
                b.Write(1416);b.Write((int)revision);b.Write(walls.Length+1);
                foreach(var wall in walls)Box(wall);
                Box(worktop);
                Geometry(renderer,points);
                Assert.True(cuff && cuff.enabled && !cuff.forceRenderingOff);
                cuff.BakeMesh(baked,true);
                baked.GetVertices(compare);
                Geometry(cuff,compare);
                if(proximal)
                {
                    Assert.True(proximal.enabled && !proximal.forceRenderingOff);
                    // Keep the original hand + wrist evidence format intact. Export
                    // the additional proximal mesh separately for weld/table checks.
                    using var armFile=new BinaryWriter(File.Open(exportPrefix+"-"+revision+".armbin",FileMode.CreateNew));
                    proximal.BakeMesh(baked,true);
                    baked.GetVertices(compare);
                    var localToWorld=proximal.transform.localToWorldMatrix;
                    armFile.Write((int)revision);
                    armFile.Write(compare.Count);
                    foreach(var v in compare)
                    {
                        var pos=localToWorld.MultiplyPoint3x4(v);
                        armFile.Write(pos.x);armFile.Write(pos.y);armFile.Write(pos.z);
                    }
                    var indices=proximal.sharedMesh.triangles;
                    armFile.Write(indices.Length);
                    foreach(var index in indices)armFile.Write(index);
                    cuff.BakeMesh(baked,true);
                    baked.GetVertices(compare);
                }
                if(revision!=33 && revision!=111 && revision!=226)return;
                var tags=cuff.sharedMesh.uv3;
                var active=new List<Vector3>();
                for(int i=0;i<points.Count;i++)if(visible[i])
                    active.Add(renderer.transform.TransformPoint(points[i]));
                float maxGap=0;
                int rim=0;
                for(int i=0;i<tags.Length;i++)
                {
                    if(tags[i]!=Vector2.up)continue;
                    ++rim;
                    float best=float.PositiveInfinity;
                    var v=cuff.transform.TransformPoint(compare[i]);
                    foreach(var u in active)best=Mathf.Min(best,(v-u).sqrMagnitude);
                    maxGap=Mathf.Max(maxGap,Mathf.Sqrt(best));
                }
                Debug.Log(FormattableString.Invariant($"[WristRim] {exportPrefix} revision={revision} vertices={rim} maxMm={1000*maxGap:F6}"));
                Assert.Greater(rim,24);
                Assert.Less(maxGap,.001f,"Open seam between wrist and palm");
            }
            public void Observe(long revision,bool display)
            {
                if(proximal)
                {
                    Assert.AreEqual(renderer.enabled,proximal.enabled,"Proximal arm visibility");
                    if(revision>=1)Assert.True(proximal.enabled && proximal.gameObject.activeInHierarchy &&
                        !proximal.forceRenderingOff,"Hidden proximal arm at tracked slot "+revision);
                }
                if(revision<(includeApproach?1:25) || !renderer.enabled)return;
                if(visible==null)
                {
                    var model=renderer.sharedMesh;
                    visible=new bool[model.vertexCount];
                    foreach(int index in model.triangles)visible[index]=true;
                    var weights=model.boneWeights;
                    var bones=renderer.bones;
                    labels=new string[visible.Length];
                    for(int n=0;n<labels.Length;n++)
                        if(visible[n])labels[n]=bones[weights[n].boneIndex0].name;
                }
                var row=new SkinLine{revision=revision,display=display,rendererScale=renderer.transform.lossyScale};
                // Match ElenaSkinContactSampler and independently verify
                // against world bone matrices on the mirrored import.
                renderer.BakeMesh(baked,true);
                baked.GetVertices(points);
                bool checkScale=history.Count<2 || revision==154;
                if(checkScale)
                {
                    renderer.BakeMesh(baked,false);
                    baked.GetVertices(compare);
                    var mesh=renderer.sharedMesh;
                    var v=mesh.vertices;
                    var w=mesh.boneWeights;
                    var bind=mesh.bindposes;
                    var bones=renderer.bones;
                    for(int k=0;k<bind.Length;k++)
                        if(bones[k])bind[k]=bones[k].localToWorldMatrix*bind[k];
                    for(int k=0;k<v.Length;k++)
                    {
                        var weights=w[k];
                        Vector3 q=bind[weights.boneIndex0].MultiplyPoint3x4(v[k])*weights.weight0
                            +bind[weights.boneIndex1].MultiplyPoint3x4(v[k])*weights.weight1
                            +bind[weights.boneIndex2].MultiplyPoint3x4(v[k])*weights.weight2
                            +bind[weights.boneIndex3].MultiplyPoint3x4(v[k])*weights.weight3;
                        row.boneErrorMm=Mathf.Max(row.boneErrorMm,
                            Vector3.Distance(q,renderer.transform.TransformPoint(points[k]))*1000);
                        row.alternateErrorMm=Mathf.Max(row.alternateErrorMm,
                            Vector3.Distance(q,renderer.transform.TransformPoint(compare[k]))*1000);
                    }
                }
                row.vertices=points.Count;
                var cup=body.worldToLocalMatrix;
                var toTable=worktop.transform.worldToLocalMatrix;
                var halfTable=worktop.size*.5f;
                var tableCenter=worktop.center;
                var tableScale=worktop.transform.lossyScale;
                var world=renderer.transform.localToWorldMatrix;
                for(int q=0;q<walls.Length;q++)
                {
                    boxFromCup[q]=walls[q].transform.worldToLocalMatrix*body.localToWorldMatrix;
                    scales[q]=walls[q].transform.lossyScale;
                    centers[q]=walls[q].center;
                    halfSize[q]=walls[q].size*.5f;
                }
                for(int i=0;i<points.Count;i++)
                {
                    if(!visible[i])continue;
                    row.visible++;
                    Vector3 p=world.MultiplyPoint3x4(points[i]);
                    if(checkScale)row.skinDeltaMm=Mathf.Max(row.skinDeltaMm,
                        Vector3.Distance(p,world.MultiplyPoint3x4(compare[i]))*1000);
                    // A vertex below the infinite plane may lie outside
                    // the actual top. Measure overlap with the finite box.
                    Vector3 q=toTable.MultiplyPoint3x4(p)-tableCenter;
                    float tableDepth=1000*Mathf.Min((halfTable.x-Mathf.Abs(q.x))*tableScale.x,
                        Mathf.Min((halfTable.y-Mathf.Abs(q.y))*tableScale.y,(halfTable.z-Mathf.Abs(q.z))*tableScale.z));
                    if(tableDepth>row.tableMm)
                    {
                        row.tableMm=tableDepth;
                        row.tableVertex=i;
                    }
                    Vector3 pos=cup.MultiplyPoint3x4(p);
                    float r2=pos.x*pos.x+pos.z*pos.z;
                    if(pos.y<-.05f || pos.y>.24f || r2>.01f)continue;
                    int f=digit[i]<0?5:digit[i];
                    float radial=Mathf.Sqrt(r2)-.045f;
                    float y=Mathf.Abs(pos.y-.094f)-.094f;
                    float gap=Mathf.Max(y,radial);
                    if(y>0 && radial>0)gap=Mathf.Sqrt(y*y+radial*radial);
                    gap*=1000;
                    row.minimumMm[f]=Mathf.Min(row.minimumMm[f],gap);
                    if(gap<row.minEnvelopeMm)
                    {
                        row.minEnvelopeMm=gap;
                        row.nearest=i;
                        row.nearestBone=labels[i];
                        row.atMinimum=pos;
                    }
                    if(pos.y<.00399f || pos.y>.18801f || r2>.047f*.047f)continue;
                    if(r2<.04199f*.04199f){row.cavity++;continue;}
                    float depth=0;
                    for(int k=0;k<walls.Length;k++)
                    {
                        Vector3 local=boxFromCup[k].MultiplyPoint3x4(pos)-centers[k];
                        Vector3 half=halfSize[k];
                        float dz=half.z-Mathf.Abs(local.z);
                        if(dz<=0)continue;
                        float dx=half.x-Mathf.Abs(local.x);
                        if(dx<=0)continue;
                        float dy=half.y-Mathf.Abs(local.y);
                        Vector3 s=scales[k];
                        depth=Mathf.Max(depth,Mathf.Min(dx*s.x,Mathf.Min(dy*s.y,dz*s.z)));
                    }
                    if(depth<=0)continue;
                    row.inside++;
                    row.inWall[f]++;
                    if(depth*1000<=row.wallMm)continue;
                    row.wallMm=depth*1000;
                    row.deepest=i;
                    row.deepestBone=labels[i];
                    row.atDepth=pos;
                }
                history.Add(row);
                if(display && exportPrefix!=null &&
                    (revision==12 || revision==25 || revision==33 || revision==69 || revision==90 ||
                     revision==111 || revision==154 || revision==226 || revision==242 || revision==270))
                    ExportSkin(revision);
            }

            public bool HasDisplayOverlap => !history.Exists(x=>x.display) ||
                history.Exists(x=>x.display && (x.wallMm>0 || x.tableMm>0));

            public void Write(string path,string filename="skin.ndjson")
            {
                using var f=new StreamWriter(Path.Combine(path,filename));
                foreach(var row in history)f.WriteLine(JsonUtility.ToJson(row));
            }
            public void Dispose()=>Object.DestroyImmediate(baked);
        }

        [Serializable] sealed class DriveRecord
        {
            public long revision;
            public bool active,window,reversal;
            public long peakRevision;
            public float clearance,available,riseFraction,riseMps;
            public bool risingOnly;
            public Vector3 preload;
            public Quaternion relative;
            public Pose raw, drive, palm, filtered, actual;
        }

        // Editor-only: compare a genuine unconsumed reversal with the normal
        // last-sample drive. Never change the input, the authority or translation.
        [Serializable] struct TurnObservation
        {
            public long revision,epoch;
            public ulong generation,step;
            public double time;
            public bool valid;
            public Quaternion palm;
        }

        // Isolate a bounded spring preload in the editor. Never move the palm,
        // modify gravity, change the drive's force budget or grant a binding.
        // Unlike an offset on the moving anchor this cannot inject anchor velocity.
        sealed class VesselPreloadStudy
        {
            internal Rigidbody cup;
            internal Collider table;
            internal Collider[] colliders;
            internal float diameter;
            internal bool risingOnly;
            float previousHeight,remaining;
            long consumed;
            double stamp;
            ulong generation;
            long epoch;
            bool ready;

            public void Apply(PhysicalGraspBindingSnapshot b, bool eligible, bool enable, float dt, DriveRecord log)
            {
                var joint=b.Joint;
                bool fresh=eligible && b.SourceRevision>consumed;
                bool continuous=ready && fresh && b.SourceRevision-consumed<=2 &&
                    b.AnchorTimestampS>stamp && b.AnchorTimestampS-stamp<.030 &&
                    b.BindingGeneration==generation && b.SourceEpoch==epoch;
                log.risingOnly=risingOnly;
                float height=b.DesiredWorldPositionM.y;
                float rise=continuous?(float)((height-previousHeight)/(b.AnchorTimestampS-stamp)):0f;
                previousHeight=height;
                float prior=remaining;
                // All invalidations, including a change of owner or loss of fresh
                // support, cancel the decay as well as the requested load.
                remaining=0;
                ready=fresh;
                consumed=b.SourceRevision; stamp=b.AnchorTimestampS;
                generation=b.BindingGeneration; epoch=b.SourceEpoch;
                if(!joint)return;
                joint.targetPosition=Vector3.zero;
                if(!continuous || !cup || cup.isKinematic || !cup.useGravity || !table || !table.enabled ||
                   joint.configuredInWorldSpace || joint.connectedBody!=b.AnchorBody ||
                   joint.axis!=Vector3.right || joint.secondaryAxis!=Vector3.up ||
                   !b.AnchorBody || Vector3.Dot(cup.rotation*Vector3.up,Vector3.up)<.999f)return;
                float low=float.PositiveInfinity;
                foreach(var c in colliders)
                {
                    if(!c || c.isTrigger || !c.enabled || c.attachedRigidbody!=cup)return;
                    low=Mathf.Min(low,c.bounds.min.y);
                }
                var gravity=Physics.gravity;
                float k=joint.yDrive.positionSpring;
                float limit=b.AppliedForceLimitN;
                if(!(low<float.PositiveInfinity && gravity.y<0 && gravity.x==0 && gravity.z==0 &&
                     k>0f && joint.xDrive.positionSpring==k && joint.zDrive.positionSpring==k &&
                     limit>0f && limit<float.PositiveInfinity && cup.mass>0f))return;
                log.clearance=low-table.bounds.max.y;
                // Fade out before the cup meets the table. Remain compliant:
                // at most 90% of weight, 5% of the drive budget and 1 mm.
                float u=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.005f,.020f,log.clearance));
                float load=Mathf.Min(-gravity.y*cup.mass*.90f,limit*.05f);
                float maximum=Mathf.Min(.001f,load/k);
                if(!(diameter>0f && maximum>0f))return;
                // A tilted rim spans a height range of diameter * sin(tilt).
                // Fade the upright-only preload before this exceeds its stroke.
                // Look at BOTH the accepted intent and the still-lagging body.
                Vector3 requested=b.DesiredWorldRotationXyzw*Vector3.up;
                Vector3 actual=cup.rotation*Vector3.up;
                if(!(requested.y>0f))return;
                float span=diameter*Mathf.Max(Vector3.Cross(requested,Vector3.up).magnitude,
                    Vector3.Cross(actual,Vector3.up).magnitude);
                float upright=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f*maximum,maximum,span));
                float offset=maximum*u*upright;
                if(!(offset>0 && offset<=.001f))return;
                if(risingOnly)
                {
                    // Explicit editor trial. Infer ascent only from successive
                    // accepted targets. Never consult the future opening frame.
                    if(float.IsNaN(rise) || float.IsInfinity(rise))return;
                    log.riseMps=rise;
                    float fraction=rise*dt>maximum?1f:prior;
                    log.riseFraction=Mathf.SmoothStep(0f,1f,fraction);
                    remaining=rise*dt>maximum?1f:Mathf.Max(0f,fraction-dt/.08f);
                    offset*=log.riseFraction;
                    if(!(offset>0f))return;
                }
                log.available=offset;
                if(!enable)return;
                log.active=true;
                joint.targetPosition=Quaternion.Inverse(cup.rotation)*(Vector3.down*offset);
                log.preload=joint.targetPosition;
            }
        }

        sealed class TurnStudy
        {
            internal readonly List<TurnObservation> samples=new List<TurnObservation>(512);
            public VesselPreloadStudy load;
            TurnObservation start,peak,end;
            long consumed;
            bool lastEligible;

            public void Observe(long revision,PhysicalGraspExecutor executor,object left)
            {
                bool bound=executor.TryGetBinding(1,out var b);
                bool valid=bound && b.Valid && !b.Separated && (int)b.OwnerHand==0 &&
                    b.SourceRevision==revision && (bool)Get(left,"fresh") && (bool)Get(left,"accepted") &&
                    !(bool)Get(left,"openingVessel") && !(bool)Get(left,"withdrawing") &&
                    (string)Get(left,"motion")=="accepted";
                var sample=new TurnObservation{revision=revision,valid=valid,epoch=b.SourceEpoch,
                    generation=b.BindingGeneration,step=executor.LastPhysicsStepSequence,
                    time=valid?b.AnchorTimestampS:0d,palm=valid?((Pose)Get(left,"palm")).rotation.normalized:Quaternion.identity};
                samples.Add(sample);
                start=peak; peak=end; end=sample;
            }

            static Vector3 Increment(Quaternion a,Quaternion b)
            {
                Quaternion q=b*Quaternion.Inverse(a);
                return new Vector3(q.x,q.y,q.z)*(q.w<0f?-1f:1f);
            }

            public Pose Resolve(PhysicalGraspBindingSnapshot b,Pose raw,float dt,bool enable,DriveRecord log)
            {
                bool usable=b.Valid && !b.Separated && !b.HasPendingRelativeTarget && (int)b.OwnerHand==0 &&
                    b.SourceRevision==end.revision && b.SourceEpoch==end.epoch && end.valid &&
                    b.BindingGeneration==end.generation && b.AnchorTimestampS==end.time;
                if(load!=null)
                {
                    load.Apply(b,usable && dt>0f && dt<=.025f,enable,dt,log);
                    return raw;
                }
                bool window=usable && lastEligible && start.valid && peak.valid &&
                    start.epoch==end.epoch && peak.epoch==end.epoch &&
                    start.generation==end.generation && peak.generation==end.generation &&
                    start.revision==consumed && peak.revision==consumed+1 && end.revision==consumed+2 &&
                    start.step+1==peak.step && peak.step==end.step && dt>0f && dt<=.025f &&
                    peak.time>start.time && end.time>peak.time && end.time-peak.time<=dt && peak.time-start.time<=dt;
                consumed=b.SourceRevision;
                lastEligible=usable;
                log.window=window;
                log.relative=b.PalmRelativeRotationXyzw;
                if(!window)return raw;
                Vector3 before=Increment(start.palm,peak.palm),after=Increment(peak.palm,end.palm);
                // Suppress quaternion noise and large discontinuities. The last
                // authorized sample stays authoritative for all guard decisions.
                const float lower=.0008726645f,upper=.017452407f; // half-angles for 0.1 and 2 degrees
                if(!(before.sqrMagnitude>=lower*lower && after.sqrMagnitude>=lower*lower &&
                    before.sqrMagnitude<=upper*upper && after.sqrMagnitude<=upper*upper &&
                    Vector3.Dot(before,after)<-.5f*before.magnitude*after.magnitude))return raw;
                log.reversal=true;
                log.peakRevision=peak.revision;
                if(!enable)return raw;
                log.active=true;
                log.filtered.rotation=peak.palm;
                raw.rotation=(peak.palm*b.PalmRelativeRotationXyzw).normalized;
                return raw;
            }
        }

        // Validate one factor at a time in the real physics solver. The
        // 72 Hz wrist recording, grip input and unfiltered slip check stay intact.
        sealed class DriveStudy
        {
            internal string variant;
            internal TurnStudy turns;
            internal int until;
            internal readonly List<DriveRecord> records=new List<DriveRecord>();
            readonly List<(double time,Pose pose)> recent=new List<(double,Pose)>(4);
            PhysicalGraspBindingSnapshot last;
            Pose output;
            double clock;
            public Pose Apply(PhysicalGraspBindingSnapshot b,Pose palm,float dt)
            {
                var raw=new Pose(b.DesiredWorldPositionM,b.DesiredWorldRotationXyzw);
                if(b.ObjectId!=1)return raw;
                long k=b.SourceRevision;
                if(turns!=null)
                {
                    var log=new DriveRecord{revision=k,raw=raw,palm=palm,filtered=palm,
                        actual=new Pose(b.ActualWorldPositionM,b.ActualWorldRotationXyzw)};
                    log.drive=turns.Resolve(b,raw,dt,variant=="Turn" || variant=="Preload",log);
                    records.Add(log);
                    return log.drive;
                }
                double t=b.AnchorTimestampS;
                bool valid=k>=144 && k<until && b.Valid && !b.Separated && !b.HasPendingRelativeTarget &&
                    !double.IsNaN(t) && !double.IsInfinity(t) && dt>0 && dt<=.025f;
                bool continuous=valid && recent.Count>0 && b.BindingGeneration==last.BindingGeneration &&
                    b.SourceEpoch==last.SourceEpoch && b.OwnerHand==last.OwnerHand &&
                    k>last.SourceRevision && k<=last.SourceRevision+2 &&
                    t>last.AnchorTimestampS && t-last.AnchorTimestampS<.030;
                if(!continuous)
                {
                    output=palm;
                    recent.Clear();
                    clock=t;
                }
                if(valid)
                {
                    if(recent.Count==4)recent.RemoveAt(0);
                    recent.Add((t,palm));
                }
                bool active=continuous && variant!="Raw";
                Pose filtered=palm;
                if(active)
                {
                    if(variant=="Step")filtered.position=Vector3.MoveTowards(output.position,palm.position,.2f*dt);
                    else if(variant=="Smooth")filtered.rotation=Quaternion.Slerp(output.rotation,palm.rotation,1-Mathf.Exp(-dt/.02f));
                    else if(variant=="Sync")
                    {
                        clock+=dt;
                        double sample=clock-1d/Rate;
                        // No extrapolation and no borrowing from a later step.
                        for(int q=1;q<recent.Count;q++)
                        {
                            var a=recent[q-1]; var c=recent[q];
                            if(sample<a.time || sample>c.time)continue;
                            float alpha=(float)((sample-a.time)/(c.time-a.time));
                            filtered=new Pose(Vector3.Lerp(a.pose.position,c.pose.position,alpha),
                                Quaternion.Slerp(a.pose.rotation,c.pose.rotation,alpha));
                            break;
                        }
                    }
                    else Assert.Fail(variant);
                }
                last=b;
                output=filtered;
                var drive=raw;
                if(active)
                {
                    if(filtered.rotation.Equals(palm.rotation))
                        drive.position+=filtered.position-palm.position;
                    else
                    {
                        var rotation=filtered.rotation.normalized;
                        drive=new Pose(filtered.position+rotation*b.PalmRelativePositionM,
                            (rotation*b.PalmRelativeRotationXyzw).normalized);
                    }
                }
                records.Add(new DriveRecord{revision=k,active=active,raw=raw,drive=drive,palm=palm,
                    filtered=filtered,actual=new Pose(b.ActualWorldPositionM,b.ActualWorldRotationXyzw)});
                return drive;
            }
        }

        [Serializable] sealed class ReleaseRecord
        {
            public string stage;
            public int frame;
            public ulong step;
            public double fixedTime;
            public Pose body,screen;
            public Vector3 velocity,spin;
            public bool attached,free,gravity,unbounded;
            // A disabled drive can still report float.MaxValue as its cap.
            // Sum in double and keep the axis order explicit for diagnosis.
            public double spring,damper,maximum;
            public int finiteAxes,unboundedAxes,invalidAxes;
            public ReleaseRecord(string phase,Rigidbody rb,ConfigurableJoint joint,ulong sequence)
            {
                stage=phase; step=sequence;
                frame=Time.frameCount;fixedTime=Time.fixedTimeAsDouble;
                body=new Pose(rb.position,rb.rotation);
                screen=new Pose(rb.transform.position,rb.transform.rotation);
                velocity=rb.velocity; spin=rb.angularVelocity;
                gravity=rb.useGravity && !rb.isKinematic;
                if(!joint)return;
                attached=joint.connectedBody!=null;
                free=joint.xMotion==ConfigurableJointMotion.Free && joint.yMotion==ConfigurableJointMotion.Free &&
                    joint.zMotion==ConfigurableJointMotion.Free && joint.angularXMotion==ConfigurableJointMotion.Free &&
                    joint.angularYMotion==ConfigurableJointMotion.Free && joint.angularZMotion==ConfigurableJointMotion.Free;
                AddDrive(joint.xDrive,1);
                AddDrive(joint.yDrive,2);
                AddDrive(joint.zDrive,4);
                AddDrive(joint.slerpDrive,8);
                AddDrive(joint.angularXDrive,16);
                AddDrive(joint.angularYZDrive,32);
            }

            void AddDrive(JointDrive drive,int bit)
            {
                float k=drive.positionSpring,c=drive.positionDamper,cap=drive.maximumForce;
                if(float.IsNaN(k)||float.IsInfinity(k)||float.IsNaN(c)||float.IsInfinity(c)||
                    float.IsNaN(cap)||cap<0)
                {
                    invalidAxes|=bit;
                    return;
                }
                spring+=k;
                damper+=c;
                if(float.IsPositiveInfinity(cap))
                {
                    unbounded=true;
                    unboundedAxes|=bit;
                    return;
                }
                finiteAxes|=bit;
                maximum+=cap;
            }
        }

        static IEnumerator Once(Action action,string dest,int attempt,bool legacy=false,bool priorOpening=false,string study=null,bool align=false,string landing=null,string driveTrial=null,float? padding=null,bool palmProbe=false,bool? retire=null,bool palmEnabled=false,bool safety=false,int capDigits=-1,float rolling=-1,bool pulse=false,bool? fullScan=null,bool stallHost=false,bool? skinFit=null,bool? tapered=null,bool fullArm=false)
        {
            var path=Path.Combine(dest,action+"-"+attempt);
            Directory.CreateDirectory(path);
            var source=Path.Combine(path,"synthetic-pair.jsonl");
            int open=OpenAt(action),length=open+65;
            press=action==Action.Calibration?1.1f+.9f*(attempt-1):2f;
            using(var f=new StreamWriter(File.Open(source,FileMode.CreateNew)))
                for(int i=1;i<=length+3;i++)
                {
                    f.WriteLine(JsonUtility.ToJson(Synthetic(action,i,false)));
                    f.WriteLine(JsonUtility.ToJson(Synthetic(action,i,true)));
                }
            Component lab=null;
            void Configure(Scene scene, LoadSceneMode mode)
            {
                if(scene.path!=ScenePath)return;
                lab=(Component)Object.FindObjectOfType(Lab);
                Lab.GetField("replayPath").SetValue(lab,source);
                if(legacy)Lab.GetField("guardGrip").SetValue(lab,false);
                Lab.GetField("preserveReleasePose").SetValue(lab,retire==true || safety);
                // The candidate uses scene defaults. Only the control arm
                // requests the former independent wrist and palm settings.
                if(skinFit!=true) Lab.GetField("protectVesselPalm").SetValue(lab,palmEnabled || safety);
                if(skinFit.HasValue)
                {
                    var arms=Get(lab,"arms");
                    if(!fullArm)arms.GetType().GetField("ShortWrist",Fields).SetValue(arms,true);
                    Assert.AreEqual(!fullArm,(bool)Get(arms,"ShortWrist"));
                    if(!skinFit.Value)arms.GetType().GetField("CompactWrist",Fields).SetValue(arms,false);
                    Assert.AreEqual(skinFit.Value,(bool)Get(arms,"CompactWrist"));
                    if(tapered==false)arms.GetType().GetField("TaperWrist",Fields).SetValue(arms,false);
                    Assert.AreEqual(tapered!=false,(bool)Get(arms,"TaperWrist"));
                    Assert.AreEqual(0,(int)Get(lab,"practiceRecoveryMs"));
                }
                if(action==Action.SwitchFinger || action==Action.BandProbe)Lab.GetField("practiceRecoveryMs").SetValue(lab,50);
                if(study=="Firm"||study=="Normal")
                {
                    Lab.GetField("practiceRecoveryMs").SetValue(lab,50);
                    Lab.GetField("firmVessels").SetValue(lab,study=="Firm");
                }
                if(IsBand(action))Lab.GetField("practiceRecoveryMs").SetValue(lab,int.Parse(action.ToString().Substring(4)));
                if(Environment.GetEnvironmentVariable("NEURALIFE_GRIP_METRICS")=="1")
                    Lab.GetField("recordMetrics").SetValue(lab,true);
                var field=Lab.GetField("initialTask");
                field.SetValue(lab,Enum.Parse(field.FieldType,"Pour"));
            }
            SceneManager.sceneLoaded+=Configure;
            float oldDelta=Time.captureDeltaTime, oldStep=Time.fixedDeltaTime;
            int strikes=0,firstStrike=0;
            PhysicalGraspExecutor executor=null;
            var ticks=new List<Tick>(length);
            PicoTableContactProbe contactProbe=null;
            PicoRollingProbe rollingProbe=null;
            SkinStudy meshProbe=null,rightProbe=null;
            DriveStudy probe=null;
            PropertyInfo driveHook=null,releaseHook=null;
            var retirement=retire.HasValue?new List<ReleaseRecord>(4):null;
            FieldInfo sectorHook=null;
            int pieces=landing=="Sector4"?4:landing=="Sector2"?2:1;
            try
            {
                if(align)
                {
                    // No replay scene is active yet. Phase the editor clock once
                    // before loading. 72 inputs/s and 50 steps/s have 36 slots.
                    // The same slot is used by both arms, including reversed order.
                    Assert.AreEqual(.02f,oldStep);
                    Assert.AreEqual(1f,Time.timeScale);
                    int slot=(attempt-1)*13%36;
                    double phaseTarget=(slot+.5)*oldStep/36;
                    double offset=Time.timeAsDouble-Time.fixedTimeAsDouble;
                    Time.captureDeltaTime=(float)(oldStep+(phaseTarget-offset+oldStep)%oldStep);
                    yield return null;
                    Time.captureDeltaTime=1f/Rate;
                }
                if(pieces>1)
                {
                    var hook=Type.GetType("Neuralife.VirtualHand.DailyFinish"+Assembly,true)
                        .GetField("TestCupBase",BindingFlags.NonPublic|BindingFlags.Static);
                    Assert.NotNull(hook);
                    Assert.IsNull(hook.GetValue(null));
                    sectorHook=hook;
                    hook.SetValue(null,(Action<MeshCollider,List<Object>>)((disc,owner)=>SplitBase(disc,owner,pieces)));
                }
                if(study=="Clock")Time.fixedDeltaTime=1f/Rate;
                EditorSceneManager.LoadSceneInPlayMode(ScenePath,new LoadSceneParameters(LoadSceneMode.Single));
                for(int wait=0;wait<12&&(!lab||Get(lab,"World")==null);wait++)yield return null;
                Assert.IsTrue(lab&& (bool)Get(lab,"Offline"));
                var world=Get(lab,"World");
                var bodies=(Dictionary<int,Rigidbody>)Get(world,"Bodies");
                var cup=bodies[1].GetComponent<PhysicalGraspBody>();
                if(study=="Firm"||study=="Normal")
                {
                    bool active=study=="Firm" && action!=Action.Band0;
                    Assert.AreEqual(active,(bool)Get(world,"FirmVessels"));
                    foreach(int id in new[]{1,2})
                    {
                        var profile=bodies[id].GetComponent<PhysicalGraspBody>();
                        Assert.AreEqual(active?14000f:1200f,profile.linearSpring);
                        Assert.AreEqual(2*Mathf.Sqrt(profile.linearSpring*profile.massKg),profile.linearDamper,1e-4f);
                        Assert.True(bodies[id].useGravity);
                        Assert.AreEqual(80f,profile.maxForceN);
                        Assert.AreEqual(.08f,profile.maxSlipM);
                    }
                }
                if(study=="Spring")
                {
                    // Isolated stiffness probe, never shipped or used for normal acceptance.
                    Assert.AreEqual(1200f,cup.linearSpring);
                    cup.linearSpring=2400f;
                    cup.linearDamper=2*Mathf.Sqrt(cup.linearSpring*cup.massKg);
                }
                if(study=="Cylinder")
                {
                    foreach(int id in new[]{1,2})
                    {
                        var profile=bodies[id].GetComponent<PhysicalGraspBody>();
                        Assert.AreEqual(1200f,profile.linearSpring);
                        // Compare the existing bilateral cylinder stiffness with the ADL baseline.
                        profile.linearSpring=14000f;
                        profile.linearDamper=2*Mathf.Sqrt(profile.linearSpring*profile.massKg);
                    }
                }
                executor=(PhysicalGraspExecutor)Get(world,"Executor");
                bool releaseOption=(bool)Get(world,"PreserveReleasePose");
                bool palmOption=(bool)Get(world,"ProtectPalm");
                Assert.AreEqual(retire==true || safety,releaseOption);
                Assert.AreEqual(palmEnabled || safety,palmOption);
                foreach(int id in new[]{1,2})
                    Assert.AreEqual(releaseOption,bodies[id].GetComponent<PhysicalGraspBody>().PreserveReleasePose);
                if(retire.HasValue)
                {
                    releaseHook=typeof(PhysicalGraspExecutor).GetProperty("ReleaseObserver",Fields);
                    releaseHook.SetValue(executor,(System.Action<string,Rigidbody,ConfigurableJoint>)((stage,rb,joint)=>{
                        if(rb==bodies[1])retirement.Add(new ReleaseRecord(stage,rb,joint,executor.LastPhysicsStepSequence));
                    }));
                }
                if(driveTrial!=null)
                {
                    driveHook=typeof(PhysicalGraspExecutor).GetProperty("ReplayDrive",Fields);
                    Assert.NotNull(driveHook);
                    Assert.IsNull(driveHook.GetValue(executor));
                    probe=new DriveStudy{variant=driveTrial,until=open};
                    driveHook.SetValue(executor,(Func<PhysicalGraspBindingSnapshot,Pose,float,Pose>)probe.Apply);
                }
                var interaction=Get(lab,"Interaction");
                Interaction.GetProperty("TestOriginalOpening",Fields).SetValue(interaction,priorOpening);
                var leftState=((Array)Get(interaction,"hands")).GetValue(0);
                var rightState=((Array)Get(interaction,"hands")).GetValue(1);
                if(driveTrial=="Turn" || driveTrial=="TurnRaw" || driveTrial=="Preload" || driveTrial=="PreloadRaw")
                {
                    Assert.IsFalse(padding.HasValue);
                    probe.turns=new TurnStudy();
                    if(driveTrial=="Preload" || driveTrial=="PreloadRaw")
                    {
                        probe.turns.load=new VesselPreloadStudy{cup=bodies[1],table=(Collider)Get(world,"Table"),
                            risingOnly=System.Environment.GetEnvironmentVariable("NEURALIFE_GRIP_RISE_ONLY")=="1",
                            colliders=bodies[1].GetComponentsInChildren<Collider>()};
                        var bottom=Array.Find(probe.turns.load.colliders,c=>c is MeshCollider && c.name=="Base") as MeshCollider;
                        Assert.NotNull(bottom);
                        probe.turns.load.diameter=bottom.transform.TransformVector(
                            Vector3.right*bottom.sharedMesh.bounds.size.x).magnitude;
                    }
                    var slot=Interaction.GetProperty("TestSkin",Fields);
                    Assert.IsNull(slot.GetValue(interaction));
                    slot.SetValue(interaction,(System.Action<long,bool>)((seq,display)=>{
                        if(!display)probe.turns.Observe(seq,executor,leftState);
                    }));
                }
                var stamp=Interaction.GetMethod("Timestamp",Fields);
                var gap=Interaction.GetMethod("SkinGap",Fields);
                var revision=Interaction.GetMethod("Revision",Fields);
                var mask=Interaction.GetMethod("Mask",Fields);
                var target=Interaction.GetMethod("Target",Fields);
                var released=world.GetType().GetMethod("Released",Fields);
                var table=(Collider)Get(world,"Table");
                if(align)
                {
                    contactProbe=bodies[1].gameObject.AddComponent<PicoTableContactProbe>();
                    contactProbe.Table=table;
                    contactProbe.Body=bodies[1];
                    if(rolling>=0)
                    {
                        contactProbe.ObserveManifold=true;
                        rollingProbe=bodies[1].gameObject.AddComponent<PicoRollingProbe>();
                        rollingProbe.Contact=contactProbe;
                        rollingProbe.Rate=rolling;
                    }
                }
                var colliders=bodies[1].GetComponentsInChildren<Collider>();
                if(pulse)
                {
                    Assert.NotNull(rollingProbe);
                    rollingProbe.PulseOnly=true;
                    rollingProbe.PulseBase=Array.Find(colliders,c=>c is MeshCollider && c.name=="Base") as MeshCollider;
                    Assert.NotNull(rollingProbe.PulseBase);
                    Assert.AreEqual(.0008f,rollingProbe.PulseBase.contactOffset,1e-7f);
                    Assert.AreEqual(.0008f,table.contactOffset,1e-7f);
                }
                var surfaces=Get(world,"Surfaces");
                if(fullScan.HasValue)
                {
                    Assert.IsTrue((bool)Get(lab,"guardGrip"));
                    var flag=surfaces.GetType().GetProperty("TestFullScan",Fields);
                    Assert.NotNull(flag);
                    flag.SetValue(surfaces,fullScan.Value);
                    Assert.AreEqual(fullScan.Value,(bool)flag.GetValue(surfaces));
                    File.WriteAllText(Path.Combine(path,"query.txt"),fullScan.Value?"FullScan":"Grouped");
                }
                int actualDigits=(int)Get(surfaces,"VesselTipMask");
                Assert.AreEqual(palmOption ? 18 : 0,actualDigits);
                if(padding.HasValue)
                {
                    var sampler=Get(leftState,"skin");
                    var boxes=bodies[1].GetComponentsInChildren<BoxCollider>();
                    Assert.AreEqual(16,boxes.Length);
                    Assert.Less(Vector3.Distance(bodies[1].transform.lossyScale,Vector3.one),1e-5f);
                    foreach(var box in boxes)Assert.IsTrue(box.enabled && box.name=="Wall");
                    meshProbe=new SkinStudy{renderer=(SkinnedMeshRenderer)Get(sampler,"skinRenderer"),
                        digit=(IReadOnlyList<int>)Get(sampler,"DistalFingerByVertex"),
                        body=bodies[1].transform,walls=boxes,worktop=(BoxCollider)table};
                    if(capDigits>=0)
                    {
                        surfaces.GetType().GetProperty("TestDistalDigits",Fields).SetValue(surfaces,capDigits);
                        actualDigits=(int)Get(surfaces,"VesselTipMask");
                        Assert.AreEqual(capDigits,actualDigits);
                    }
                    surfaces.GetType().GetProperty(palmProbe?"TestPalmPadding":"TestVesselPadding",Fields).SetValue(surfaces,padding.Value);
                    if(action==Action.BottleReturn)
                    {
                        var rightSkin=Get(rightState,"skin");
                        var otherWalls=bodies[2].GetComponentsInChildren<BoxCollider>();
                        Assert.AreEqual(16,otherWalls.Length);
                        foreach(var box in otherWalls)Assert.IsTrue(box.enabled && box.name=="Wall");
                        rightProbe=new SkinStudy{renderer=(SkinnedMeshRenderer)Get(rightSkin,"skinRenderer"),
                            digit=(IReadOnlyList<int>)Get(rightSkin,"DistalFingerByVertex"),
                            body=bodies[2].transform,walls=otherWalls,worktop=(BoxCollider)table};
                    }
                    if(skinFit.HasValue)
                    {
                        var twist=Get(Get(lab,"arms"),"forearmTwist");
                        void ConfigureProbe(SkinStudy s,string side)
                        {
                            if(s==null)return;
                            s.includeApproach=true;
                            s.cuff=(SkinnedMeshRenderer)Get(twist,side+"ForearmSkin");
                            var bend=Get(Get(Get(lab,"arms"),"_"+side),"wristBend");
                            var origin=(Vector3)Get(bend,"bindWrist");
                            var axis=-(Vector3)Get(bend,"bindAxis");
                            var vertices=s.cuff.sharedMesh.vertices;
                            var tags=s.cuff.sharedMesh.uv3;
                            var arm=Get(Get(lab,"arms"),"_"+side);
                            var upper=(SkinnedMeshRenderer)Get(arm,"_upperSkin");
                            Assert.AreEqual(!fullArm,upper.forceRenderingOff);
                            if(fullArm)
                            {
                                // Setup runs after the untracked bind pose, before slot 1.
                                Assert.AreEqual(s.renderer.enabled,upper.enabled,"Initial tracking visibility");
                                var palm=(SkinnedMeshRenderer)Get(arm,"_palmSkin");
                                void CheckPublished(string key, Mesh mesh)
                                {
                                    var original=(Mesh)Get(Get(bend,key),"Original");
                                    CollectionAssert.AreEqual(original.vertices,mesh.vertices,key+" contour");
                                    CollectionAssert.AreEqual(original.normals,mesh.normals,key+" normals");
                                    CollectionAssert.AreEqual(original.triangles,mesh.triangles,key+" topology");
                                }
                                CheckPublished("palm",palm.sharedMesh);
                                CheckPublished("graft",s.cuff.sharedMesh);
                                s.proximal=upper;
                            }
                            int endCount=0;
                            for(int k=0;k<vertices.Length;k++)
                            {
                                if(tags[k]!=Vector2.right)continue;
                                ++endCount;
                                Assert.AreEqual(fullArm ? .085f : !skinFit.Value ? .071f : tapered==false ? .051f : .046f,
                                    Vector3.Dot(vertices[k]-origin,axis),.00001f,
                                    "Unexpected cuff end. Check for a local W02 profile.");
                            }
                            Assert.AreEqual(40,endCount);
                            if(attempt==1 && Environment.GetEnvironmentVariable("NEURALIFE_GRIP_IMAGES")=="1")
                                s.exportPrefix=Path.Combine(path,side);
                        }
                        ConfigureProbe(meshProbe,"left");
                        ConfigureProbe(rightProbe,"right");
                    }
                    Interaction.GetProperty("TestSkin",Fields).SetValue(interaction,(System.Action<long,bool>)((seq,display)=>{
                        meshProbe.Observe(seq,display);
                        if(rightProbe!=null)
                        {
                            long right=(long)revision.Invoke(interaction,new object[]{1});
                            Assert.AreEqual(seq,right);
                            rightProbe.Observe(right,display);
                        }
                    }));
                }
                var floorDisc=landing==null?null:Array.Find(colliders,c=>c is MeshCollider && c.name=="Base");
                if(landing!=null)
                {
                    Assert.NotNull(floorDisc);
                    Assert.AreEqual(16+pieces,colliders.Length);
                    foreach(var col in colliders)
                    {
                        Assert.IsTrue(col.enabled && !col.isTrigger && col.attachedRigidbody==bodies[1]);
                        Assert.AreEqual(.0008f,col.contactOffset,1e-7f);
                    }
                    Assert.AreEqual(.0008f,floorDisc.contactOffset,1e-7f);
                    Assert.AreEqual(6,bodies[1].solverVelocityIterations);
                    Assert.AreEqual(16,bodies[1].solverIterations);
                    Assert.AreEqual(1200f,cup.linearSpring);
                }
                var bottle=action==Action.BottleReturn?bodies[2].GetComponentsInChildren<Collider>():null;
                if(Two(action)&&!Interruption(action)&&action!=Action.ModerateImpact)
                {
                    Assert.NotNull(Hook,"The editor-only TestAnchor hook must be present in both snapshots");
                    Assert.IsNull(Hook.GetValue(null));
                    Hook.SetValue(null,(Func<int,Pose,Pose>)((id,pose)=>{
                        int k=Mathf.RoundToInt((float)(double)stamp.Invoke(interaction,new object[]{0})*Rate);
                        if(id==1&&k>=Start+20&&k<Start+20+(action==Action.Sustained?14:1))
                        {
                            if(strikes++==0)firstStrike=k;
                            pose.position+=Vector3.up*.12f;
                        }
                        return pose;
                    }));
                }
                using var gc=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
                for(int n=0;n<length+5;n++)
                {
                    yield return null;
                    int k=Mathf.RoundToInt((float)(double)stamp.Invoke(interaction,new object[]{0})*Rate);
                    if(k<=0)continue;
                    float Gap(int j)=>1000*(float)gap.Invoke(interaction,new object[]{0,j});
                    bool bound=executor.TryGetBinding(1,out var b),other=executor.TryGetBinding(2,out var rb);
                    var frame=new Tick{
                        frame=k,revision=(long)revision.Invoke(interaction,new object[]{0}),
                        fixedTime=Time.fixedTimeAsDouble,mask=(int)mask.Invoke(interaction,new object[]{0}),
                        target=(int)target.Invoke(interaction,new object[]{0}),bound=bound,other=other,
                        released=(bool)released.Invoke(world,new object[]{1}),
                        owner=bound?b.OwnerHand.ToString():"",secondOwner=other?rb.OwnerHand.ToString():"",
                        generation=b.BindingGeneration,secondGeneration=rb.BindingGeneration,
                        slipMm=b.PositionErrorM*1000,angleError=b.AngularErrorDeg,
                        thumbMm=Gap(0),indexMm=Gap(1),middleMm=Gap(2),ringMm=Gap(3),littleMm=Gap(4),
                        position=bodies[1].position,secondPosition=bodies[2].position,rotation=bodies[1].rotation,
                        goal=b.DesiredWorldPositionM,fault=(string)Get(lab,"Error")};
                    frame.fixedDelta=Time.fixedDeltaTime;
                    frame.releaseOption=releaseOption;
                    frame.palmOption=palmOption;
                    frame.distalMask=actualDigits;
                    if(rollingProbe)
                    {
                        Assert.True(bodies[1].useGravity && bodies[1].detectCollisions);
                        if(bound)Assert.Zero(rollingProbe.Steps,"Unexpected torque while bound");
                        rollingProbe.Released=!bound && frame.released;
                        frame.rollingRate=rollingProbe.Rate;
                        frame.rollingSteps=rollingProbe.Steps;
                        frame.peakAcceleration=rollingProbe.PeakAcceleration;
                        frame.gateTime=rollingProbe.GateTime;
                        frame.rollArc=rollingProbe.Arc;
                        frame.rollOffset=rollingProbe.Offset;
                        frame.rollImpulse=rollingProbe.Impulse;
                        frame.rollSpeed=rollingProbe.NormalSpeed;
                        frame.rollReturning=rollingProbe.Returning;
                    }
                    if(align)
                    {
                        // Explicit diagnostics only. Isolate the free rigid body,
                        // after the real release. No changes while held or to inputs.
                        if(landing!=null)
                        {
                            if(!bound && frame.released && ticks.Count>0 && ticks[ticks.Count-1].bound)
                            {
                                if(landing=="Base12")floorDisc.contactOffset=.0012f;
                                else if(landing=="Base16")floorDisc.contactOffset=.0016f;
                                else if(landing=="Velocity12")bodies[1].solverVelocityIterations=12;
                                else if(pieces==1)Assert.AreEqual("Stock",landing);
                            }
                            frame.basePieces=pieces;
                            frame.baseContactOffset=floorDisc.contactOffset;
                            frame.velocityIterations=bodies[1].solverVelocityIterations;
                        }
                        if(retire.HasValue)
                        {
                            var tr=bodies[1].transform;
                            frame.rendered=new Pose(tr.position,tr.rotation);
                            frame.hasJoint=bodies[1].TryGetComponent<ConfigurableJoint>(out _);
                        }
                        frame.velocity=bodies[1].velocity;
                        frame.spin=bodies[1].angularVelocity;
                        frame.tableTopY=table.bounds.max.y;
                    }
                    frame.linearSpring=cup.linearSpring;
                    frame.desiredRotation=b.DesiredWorldRotationXyzw;
                    if(bottle!=null)
                    {
                        var body=bodies[2];
                        frame.secondGoal=rb.DesiredWorldPositionM;
                        frame.secondRotation=body.rotation;
                        frame.secondDrive=(string)Get(rightState,"motion");
                        frame.secondReleased=(bool)released.Invoke(world,new object[]{2});
                        var adjust=body.rotation*Quaternion.Inverse(body.transform.rotation);
                        foreach(var col in bottle)
                        {
                            if(!col.enabled||col.isTrigger)continue;
                            var pos=body.position+adjust*(col.transform.position-body.transform.position);
                            if(Physics.ComputePenetration(col,pos,adjust*col.transform.rotation,
                                table,table.transform.position,table.transform.rotation,out _,out float depth))
                                frame.secondDepthMm=Mathf.Max(frame.secondDepthMm,depth*1000);
                        }
                    }
                    frame.editorFrameBytes=gc.Valid&&gc.Count>0?gc.LastValue:-1;
                    frame.sampleUs=(double)Get(lab,"sampleUs");
                    if(fullScan.HasValue)
                    {
                        double us=1000000d/System.Diagnostics.Stopwatch.Frequency;
                        frame.readSkinUs=us*((long)Get(leftState,"readTicks")+(long)Get(rightState,"readTicks"));
                        frame.contactUs=us*((long)Get(leftState,"contactTicks")+(long)Get(rightState,"contactTicks"));
                        frame.walls=(int)Get(leftState,"wallQueries")+(int)Get(rightState,"wallQueries");
                        frame.narrow=(int)Get(leftState,"narrowQueries")+(int)Get(rightState,"narrowQueries");
                        frame.skippedVertices=(int)Get(leftState,"skippedVertices")+(int)Get(rightState,"skippedVertices");
                    }
                    frame.executorUs=(double)Get(lab,"executorUs");
                    frame.sampleBytes=(long)Get(lab,"sampleBytes");
                    frame.executorBytes=(long)Get(lab,"executorBytes");
                    frame.physicsStep=executor.LastPhysicsStepSequence;
                    frame.protection=(bool)Get(lab,"guardGrip");
                    frame.success=(bool)Get(Get(lab,"Result"),"success");
                    frame.scoredSteps=(int)Get(lab,"steps");
                    frame.scoredRevision=(long)Get(leftState,"scoredRevision");
                    frame.originalOpening=(bool)Get(interaction,"TestOriginalOpening");
                    if(fullScan.HasValue && (k==95 || k==165 || k==length-1))
                    {
                        var panel=Get(lab,"panel");
                        frame.panelHint=(string)Get(Get(panel,"hint"),"text");
                        frame.panelState=(string)Get(Get(panel,"state"),"text");
                    }
                    frame.drive=(string)Get(leftState,"motion");
                    frame.cupTiltDeg=Vector3.Angle(frame.rotation*Vector3.up,Vector3.up);
                    frame.ccd=bodies[1].collisionDetectionMode.ToString();
                    var correction=frame.rotation*Quaternion.Inverse(bodies[1].transform.rotation);
                    foreach(var col in colliders)
                    {
                        if(!col.enabled||col.isTrigger)continue;
                        var pos=frame.position+correction*(col.transform.position-bodies[1].transform.position);
                        if(Physics.ComputePenetration(col,pos,correction*col.transform.rotation,
                            table,table.transform.position,table.transform.rotation,out _,out float raw))
                        {
                            frame.bodyPenetrationMm=Mathf.Max(frame.bodyPenetrationMm,raw*1000);
                            if(col is MeshCollider)frame.baseDepthMm=Mathf.Max(frame.baseDepthMm,raw*1000);
                            if(col is BoxCollider)frame.wallDepthMm=Mathf.Max(frame.wallDepthMm,raw*1000);
                        }
                        if(!col.bounds.Intersects(table.bounds))continue;
                        if(Physics.ComputePenetration(col,col.transform.position,col.transform.rotation,
                            table,table.transform.position,table.transform.rotation,out _,out float depth))
                            frame.tablePenetrationMm=Mathf.Max(frame.tablePenetrationMm,depth*1000);
                    }
                    ticks.Add(frame);
                    if(Environment.GetEnvironmentVariable("NEURALIFE_GRIP_IMAGES")=="1" &&
                        attempt==1 && ((padding.HasValue && (k==154 || k==open+4 || k==226)) || k==69 || k==90 || k==111 || k==open+30 || (fullScan.HasValue && k==95 && (Interruption(action)||action==Action.Sustained)) || ((Roll(action)!=0||bottle!=null) && k==open+2)))
                    {
                        var cam=(Camera)Get(lab,"view");
                        var previous=cam.targetTexture;var active=RenderTexture.active;
                        var rt=RenderTexture.GetTemporary(1600,1100,24);
                        var image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                        try
                        {
                            cam.targetTexture=rt;
                            cam.Render();
                            RenderTexture.active=rt;
                            image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                            image.Apply();
                            File.WriteAllBytes(Path.Combine(path,"scene-"+k+".png"),image.EncodeToPNG());
                            var obj=new GameObject("Grip test inspection camera");
                            try
                            {
                                var inspection=obj.AddComponent<Camera>();
                                inspection.CopyFrom(cam);
                                inspection.enabled=false;
                                inspection.stereoTargetEye=StereoTargetEyeMask.None;
                                inspection.targetTexture=rt;
                                // Synthetic heads can be level while both hands sit below
                                // the task camera. Keep that original render and record a
                                // second view from the very same head position and slot.
                                if(fullScan.HasValue || skinFit.HasValue)
                                {
                                    inspection.transform.SetPositionAndRotation(cam.transform.position,
                                        cam.transform.rotation*Quaternion.Euler(28,0,0));
                                    inspection.aspect=(float)rt.width/rt.height;
                                    inspection.fieldOfView=70;
                                    inspection.Render();
                                    RenderTexture.active=rt;
                                    image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                                    image.Apply();
                                    File.WriteAllBytes(Path.Combine(path,"overview-"+k+".png"),image.EncodeToPNG());
                                }
                                if(skinFit.HasValue && (k==111 || k==226))
                                {
                                    inspection.transform.position=new Vector3(0,.18f,-.38f);
                                    inspection.transform.LookAt(new Vector3(0,-.32f,.16f));
                                    inspection.fieldOfView=56;
                                    inspection.Render();
                                    RenderTexture.active=rt;
                                    image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                                    image.Apply();
                                    File.WriteAllBytes(Path.Combine(path,"arms-"+k+".png"),image.EncodeToPNG());
                                }
                                inspection.transform.position=new Vector3(.045f,.14f,-.064f);
                                inspection.transform.LookAt(new Vector3(0,-.25f,.392f));
                                inspection.fieldOfView=42;
                                inspection.Render();
                                RenderTexture.active=rt;
                                image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                                image.Apply();
                                File.WriteAllBytes(Path.Combine(path,"hands-"+k+".png"),image.EncodeToPNG());
                                if((padding.HasValue || fullScan.HasValue) && (k==111 || k==226 || k==open+4))
                                {
                                    var center=bodies[1].transform.TransformPoint(Vector3.up*.094f);
                                    inspection.transform.position=center+new Vector3(-.135f,.056f,.315f);
                                    inspection.transform.LookAt(center);
                                    inspection.Render();
                                    RenderTexture.active=rt;
                                    image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                                    image.Apply();
                                    File.WriteAllBytes(Path.Combine(path,"back-"+k+".png"),image.EncodeToPNG());
                                    if(rightProbe!=null)
                                    {
                                        center=bodies[2].transform.TransformPoint(Vector3.up*.094f);
                                        inspection.transform.position=center+new Vector3(.135f,.056f,.315f);
                                        inspection.transform.LookAt(center);
                                        inspection.Render();
                                        RenderTexture.active=rt;
                                        image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                                        image.Apply();
                                        File.WriteAllBytes(Path.Combine(path,"bottle-"+k+".png"),image.EncodeToPNG());
                                    }
                                }
                            }
                            finally {Object.DestroyImmediate(obj);}
                        }
                        finally
                        {
                            cam.targetTexture=previous;RenderTexture.active=active;
                            RenderTexture.ReleaseTemporary(rt);Object.DestroyImmediate(image);
                        }
                    }
                    // Only the explicit host-stall test delays the runner. Keep
                    // every recorded timestamp, applied impulse and pose unchanged.
                    if(stallHost && k==91)
                    {
                        stallHost=false;
                        System.Threading.Thread.Sleep(300);
                    }
                    if(k==89 && strikes==0 && (action==Action.Focus || action==Action.Impact || action==Action.ModerateImpact))
                    {
                        strikes=1;firstStrike=k;
                        if(action==Action.Focus)Lab.GetMethod("SuspendSession",Fields).Invoke(lab,null);
                        else bodies[1].AddForce(Vector3.left*(action==Action.Impact?65:7),ForceMode.VelocityChange);
                    }
                    if(frame.fault!=null||k>=length|| (bool)Get(lab,"Finished"))break;
                }
            }
            finally
            {
                if(releaseHook!=null && executor)
                {
                    releaseHook.SetValue(executor,null);
                    using var data=new StreamWriter(Path.Combine(path,"retire.ndjson"));
                    foreach(var sample in retirement)data.WriteLine(JsonUtility.ToJson(sample));
                }
                if(driveHook!=null && executor && probe!=null)
                {
                    driveHook.SetValue(executor,null);
                    if(probe.turns!=null)
                    {
                        if(lab)Interaction.GetProperty("TestSkin",Fields).SetValue(Get(lab,"Interaction"),null);
                        using var turns=new StreamWriter(File.Open(Path.Combine(path,"turn.ndjson"),FileMode.CreateNew));
                        foreach(var row in probe.turns.samples)turns.WriteLine(JsonUtility.ToJson(row));
                    }
                    using var data=new StreamWriter(Path.Combine(path,"drive.ndjson"));
                    foreach(var sample in probe.records)data.WriteLine(JsonUtility.ToJson(sample));
                }
                if(meshProbe!=null)
                {
                    if(lab)Interaction.GetProperty("TestSkin",Fields).SetValue(Get(lab,"Interaction"),null);
                    try
                    {
                        meshProbe.Write(path);
                        rightProbe?.Write(path,"right-skin.ndjson");
                    }
                    finally {meshProbe.Dispose();rightProbe?.Dispose();}
                }
                if(sectorHook!=null)sectorHook.SetValue(null,null);
                if(Two(action)&&Hook!=null)Hook.SetValue(null,null);
                SceneManager.sceneLoaded-=Configure;
                if(executor)File.WriteAllText(Path.Combine(path,"executor.ndjson"),executor.BuildNdjson());
                using(var stream=new StreamWriter(Path.Combine(path,"trace.ndjson")))
                    foreach(var t in ticks)stream.WriteLine(JsonUtility.ToJson(t));
                if(rollingProbe)Object.DestroyImmediate(rollingProbe);
                if(contactProbe)
                {
                    contactProbe.Save(Path.Combine(path,"table.ndjson"));
                    Object.DestroyImmediate(contactProbe);
                }
                if(lab)Object.DestroyImmediate(lab);
                if(study=="Clock")Time.fixedDeltaTime=oldStep;
                Time.captureDeltaTime=oldDelta;
            }
            bool missing=action==Action.Little || action==Action.Thumb || action==Action.Wrist || action==Action.Whole;
            if(align)
            {
                // Compare every input slot and physics step including revoked
                // input. A tracking sample may legitimately have no new identity.
                bool focusStop=action==Action.Focus;
                Assert.AreEqual(focusStop ? 90 : length,ticks.Count);
                var cadence=new StringBuilder(length);
                for(int i=0;i<ticks.Count;i++)
                {
                    bool revoked=(missing || focusStop) && i>=89 && i<=91;
                    Assert.AreEqual(revoked ? 89 : i+1,ticks[i].frame);
                    if(missing || focusStop)
                    {
                        Assert.AreEqual(revoked ? 89 : i>=92 ? i-2 : i+1,ticks[i].revision);
                        if(revoked)
                        {
                            Assert.False(ticks[i].bound || ticks[i].released);
                            Assert.LessOrEqual(ticks[i].scoredRevision,89);
                            if(missing)Assert.AreEqual(0,ticks[i].mask);
                        }
                    }
                    Assert.AreEqual(oldStep,ticks[i].fixedDelta);
                    if(i==0)continue;
                    double dt=ticks[i].fixedTime-ticks[i-1].fixedTime;
                    Assert.IsTrue(dt==0 || Math.Abs(dt-oldStep)<1e-7);
                    cadence.Append(dt==0?'0':'1');
                }
                File.WriteAllText(Path.Combine(path,"cadence.txt"),cadence.ToString());
            }
            var first=ticks.Find(t=>t.bound);
            var last=ticks.Count==0?null:ticks[ticks.Count-1];
            var drop=ticks.Find(t=>first!=null&&t.frame>first.frame&&!t.bound);
            var rebound=ticks.Find(t=>drop!=null&&t.frame>drop.frame&&t.bound);
            var before=ticks.Find(t=>t.frame==Start+19);
            var after=ticks.Find(t=>t.frame==Start+42);
            float lift=0,shift=0,rot=0,err=0,ang=0;
            foreach(var t in ticks)
            {
                if(t.frame>open||first==null)continue;
                lift=Mathf.Max(lift,t.position.y-first.position.y);
                shift=Mathf.Max(shift,first.position.x-t.position.x);
                rot=Mathf.Max(rot,Quaternion.Angle(t.rotation,first.rotation));
                err=Mathf.Max(err,t.slipMm);
                ang=Mathf.Max(ang,t.angleError);
            }
            if(padding.HasValue)
            {
                var firstRow=JsonUtility.FromJson<SkinLine>(File.ReadAllLines(Path.Combine(path,"skin.ndjson"))[0]);
                Assert.Less(firstRow.boneErrorMm,.02f,"Baked world vertices disagree with bone skinning");
            }
            if(pulse)
            {
                var pulseEnd=ticks[ticks.Count-1];
                Assert.LessOrEqual(pulseEnd.rollingSteps,1);
                Assert.AreEqual(pulseEnd.gateTime>0 && rolling>0 ? 1 : 0,pulseEnd.rollingSteps);
                if(pulseEnd.gateTime>0)
                {
                    Assert.Greater(pulseEnd.rollArc,pulseEnd.rollOffset);
                    Assert.Greater(pulseEnd.rollImpulse,0f);
                    Assert.Less(pulseEnd.rollSpeed,0f);
                    Assert.Greater(pulseEnd.rollReturning,0f);
                }
            }
            if(rolling>0 && (Roll(action)!=0 || action==Action.TiltedRelease))
                Assert.Greater(ticks[ticks.Count-1].rollingSteps,0,"No post-release impulse received");
            if(retire.HasValue)
            {
                Assert.AreEqual(4,retirement.Count,"Left cup must reach a real release");
                Assert.IsTrue(retirement.TrueForAll(r=>r.gravity));
                foreach(var row in retirement)
                {
                    Assert.AreEqual(0,row.invalidAxes,row.stage);
                    int observed=row.stage=="retired" ? 0 : 63;
                    Assert.AreEqual(observed,row.finiteAxes|row.unboundedAxes,row.stage);
                    Assert.IsFalse(double.IsInfinity(row.maximum)||double.IsNaN(row.maximum),row.stage);
                    if(row!=retirement[0])
                    {
                        Assert.AreEqual(observed,row.finiteAxes,row.stage);
                        Assert.AreEqual(0d,row.spring+row.damper+row.maximum,row.stage);
                    }
                }
                Assert.IsTrue(retirement[1].free && retirement[2].free && !retirement[1].unbounded);
                if(retire.Value)
                {
                    Assert.AreEqual(retirement[0].body,retirement[3].body,"Release changed the physical pose");
                    Assert.AreEqual(retirement[0].velocity,retirement[3].velocity);
                    Assert.AreEqual(retirement[0].spin,retirement[3].spin);
                }
                Assert.AreEqual(0,retirement[1].spring+retirement[1].damper+retirement[1].maximum);
                Assert.AreEqual(retire.Value,retirement[2].attached);
                Assert.IsFalse(ticks.Exists(t=>t.released && t.hasJoint),"Joint survived into a later frame");
            }
            var state=ticks.Find(t=>t.frame==Start-1)??last;
            var check=new List<string>();
            if(palmEnabled && (meshProbe==null || meshProbe.HasDisplayOverlap ||
                action==Action.BottleReturn && (rightProbe==null || rightProbe.HasDisplayOverlap)))
                check.Add("missing-or-intersecting-display");
            if(first==null||first.frame>Begin(action)||first.owner!="Left")check.Add("no-acquisition");
            if(ticks.Exists(t=>t.success))check.Add("wrong-task-score");
            if(ticks.Exists(t=>t.protection==legacy))check.Add("wrong-mode");
            if(action!=Action.Focus && (last==null||last.fault!=null||last.frame<length))check.Add("interrupted");
            if(Two(action))
            {
                if(before==null||!before.other||!before.bound||before.secondOwner!="Right")check.Add("not-both");
                if(!Interruption(action)&&strikes==0)check.Add("not-injected");
                if(action!=Action.Focus && (before==null||after==null||ticks.Exists(t=>t.frame>=Start+19&&t.frame<open&&(!t.other||t.secondGeneration!=before.secondGeneration))))
                    check.Add("peer-lost");
                if(action==Action.Spike&&strikes!=1)check.Add("injection-count");
            }
            if(fullScan.HasValue && (missing || action==Action.Impact || action==Action.Sustained))
            {
                var shown=ticks.Find(t=>t.frame==95);
                string reason=action==Action.Impact?"物理滑脱":action==Action.Sustained?"目标偏差过大":
                    action==Action.Little?"小指缺失":action==Action.Thumb?"拇指缺失":
                    action==Action.Wrist?"腕部失追":"整手失追";
                if(shown==null || shown.panelHint!="左手杯子已脱手 · "+reason ||
                    shown.panelState==null || !shown.panelState.Contains("右手持壶") ||
                    shown.panelState.Contains("已抓稳"))check.Add("wrong-interruption-notice");
                var peerOpen=ticks.Find(t=>t.frame==165);
                if(peerOpen==null || peerOpen.other || peerOpen.panelHint!="左手杯子已脱手 · "+reason ||
                    peerOpen.panelState==null || !peerOpen.panelState.Contains("未持物"))
                    check.Add("notice-lost-on-peer-release");
                var later=ticks.Find(t=>t.frame==length-1);
                if(later==null || string.IsNullOrEmpty(later.panelHint) ||
                    later.panelHint.Contains("已脱手"))check.Add("stale-interruption-notice");
            }
            if(Interruption(action))
            {
                if(drop==null || drop.frame<89 || drop.frame>98 || drop.released)check.Add("missing-cancel");
                if(action==Action.Focus && (last==null || last.other || last.bound || last.fault==null ||
                    !last.fault.Contains("SessionLost")))check.Add("session-retained");
                if(action==Action.Impact && !File.ReadAllText(Path.Combine(path,"executor.ndjson")).Contains("SlipDropped"))
                    check.Add("missing-physical-drop");
            }
            else if(action==Action.Sustained)
            {
                if(after==null||after.bound)check.Add("persistent-not-stopped");
            }
            else
            {
                if(drop==null||drop.frame<open||drop.frame>=length||!drop.released)check.Add("not-natural-release");
                if(first!=null&&ticks.Exists(t=>t.frame>first.frame&&t.frame<open&&(!t.bound||t.generation!=first.generation)))check.Add("lost-binding");
                if(lift<.09f)check.Add("no-lift");
                if((action==Action.Translate||action==Action.SlowTranslate)&&shift<.19f)check.Add("no-travel");
                if(action==Action.Rotate)
                {
                    var returned=ticks.Find(t=>t.frame==open);
                    if(rot<40||returned==null||first==null||Quaternion.Angle(returned.rotation,first.rotation)>5)check.Add("no-rotation-or-return");
                }
                if(action==Action.Stationary)
                {
                    var from=ticks.Find(t=>t.frame==Begin(action)+84);
                    var to=ticks.Find(t=>t.frame==open);
                    if(from==null||to==null||first==null||to.fixedTime-from.fixedTime<9.999||
                        ticks.Exists(t=>t.frame>=Begin(action)+84&&t.frame<=open&&t.position.y-first.position.y<.09f))check.Add("insufficient-static-hold");
                }
            }
            if(action==Action.SwitchFinger && !ticks.Exists(t=>t.frame>=82 && t.frame<=122 &&
                t.bound && (t.mask&2)==0 && (t.mask&1)!=0 && (t.mask&28)!=0))check.Add("no-finger-switch");
            if(IsBand(action))
            {
                var band=ticks.Find(t=>t.frame==90);
                if(band==null||band.thumbMm<4f||band.thumbMm>=5f)check.Add("wrong-band");
                // 93 is the first restored input. Depending on the render
                // phase it can already have scored. Check the consumed identity.
                if(band==null||ticks.Exists(t=>t.bound && t.scoredRevision>=90 && t.scoredRevision<=92))
                    check.Add("weak-score");
            }
            if(ticks.Exists(t=>t.originalOpening!=priorOpening))check.Add("wrong-opening-policy");
            if(action==Action.TiltedRelease && !ticks.Exists(t=>t.bound && t.frame>=142 &&
                t.frame<=open && t.cupTiltDeg>=5.9f))check.Add("no-real-wrist-tilt");
            if(!legacy && !priorOpening && (action==Action.TableRelease || action==Action.SwitchFinger))
            {
                if(!ticks.Exists(t=>t.bound && t.drive=="opening"))check.Add("no-opening-detected");
                if(ticks.Exists(t=>t.bodyPenetrationMm>=.1f))check.Add("base-penetration");
            }
            if(Roll(action)!=0 && !priorOpening && !legacy)
            {
                var at=ticks.Find(t=>t.frame==open);
                var moving=ticks.FindLast(t=>t.frame>open && t.bound && t.drive=="opening");
                if(at==null||moving==null||moving.frame<=open+1)check.Add("no-concurrent-opening");
                else
                {
                    float Signed(Quaternion from,Quaternion to)=>
                        Roll(action)*Vector3.SignedAngle(from*Vector3.up,to*Vector3.up,Vector3.forward);
                    if(Signed(at.desiredRotation,moving.desiredRotation)<=0)check.Add("stale-wrist-goal");
                    if(Signed(at.rotation,moving.rotation)<=0)check.Add("wrist-not-followed");
                }
            }
            if(action==Action.BottleReturn)
            {
                var start=ticks.Find(t=>t.other);
                var stop=ticks.Find(t=>start!=null && t.frame>start.frame && !t.other);
                if(start==null || start.frame>Begin(action) || start.secondOwner!="Right" ||
                    ticks.Exists(t=>t.frame>=start.frame&&t.frame<=open&&(!t.other||t.secondGeneration!=start.secondGeneration)))
                    check.Add("right-binding");
                if(start==null || !ticks.Exists(t=>t.other&&t.secondPosition.y-start.secondPosition.y>=.09f))check.Add("right-lift");
                if(stop==null || stop.frame<=open || !stop.secondReleased || ticks.Exists(t=>t.frame>stop.frame&&t.other))check.Add("right-release");
                if(!legacy&&!priorOpening)
                {
                    if(!ticks.Exists(t=>t.frame>open&&t.other&&t.secondDrive=="opening"))check.Add("right-no-opening");
                    if(ticks.Exists(t=>t.secondDepthMm>=.1f || t.bodyPenetrationMm>=.1f))check.Add("bilateral-depth");
                }
            }
            if(action==Action.SwitchFinger&&!priorOpening&&!legacy&&
                (!ticks.Exists(t=>t.frame>=71&&t.frame<=82&&t.drive=="opening")||
                 !ticks.Exists(t=>t.frame>open&&t.bound&&t.drive=="opening")))check.Add("missing-distinct-openings");
            if(rebound!=null)check.Add("reattached");
            var status=check.Count==0?"ok":string.Join(",",check);
            string result=FormattableString.Invariant($"[PicoGrip] source=SYNTHETIC_REPLAY task=Pour item=1 side=Left case={action} run={attempt} pressMm={press:F1} acquired={first?.frame} last={last?.frame} open={open} drop={drop?.frame} normal={drop?.released} strike={firstStrike} count={strikes} liftMm={lift*1000:F3} shiftMm={shift*1000:F3} rotDeg={rot:F3} maxErrorMm={err:F3} maxAngleDeg={ang:F3} mask={state?.mask} gaps={state?.thumbMm:F2}/{state?.indexMm:F2}/{state?.middleMm:F2}/{state?.ringMm:F2}/{state?.littleMm:F2} result={status}");
            File.WriteAllText(Path.Combine(path,"result.txt"),result);
            Debug.Log(result);
        }

        IEnumerator Run(Action action,string study=null,bool stallHost=false)
        {
            string destination=Environment.GetEnvironmentVariable("NEURALIFE_DAILY_OUTPUT");
            if(string.IsNullOrWhiteSpace(destination))Assert.Ignore("Requires NEURALIFE_DAILY_OUTPUT for synthetic-only observations");
            // Diagnostics can share the exact action with acceptance trials.
            // Keep both arms below their own experiment directory.
            if(Environment.GetEnvironmentVariable("NEURALIFE_GRIP_COMPARE_FIRM")=="1")
            {
                Assert.IsNull(study,"Compare only one drive setting at a time");
                study="Firm";
            }
            if(study!=null)destination=Path.Combine(destination,"Probe"+study);
            destination=Path.Combine(destination,"PicoGrip");
            var failures=new List<string>();
            int runs=3;
            string configured=Environment.GetEnvironmentVariable("NEURALIFE_GRIP_TRIALS");
            if(action!=Action.Calibration&&!string.IsNullOrWhiteSpace(configured))
            {
                Assert.True(configured=="3"||configured=="10","Choose a 3-run screen or a 10-run software repeat.");
                runs=int.Parse(configured);
            }
            bool paired=Environment.GetEnvironmentVariable("NEURALIFE_GRIP_PAIRED")=="1" &&
                !Interruption(action)&&action!=Action.Calibration;
            bool compareOpening=Environment.GetEnvironmentVariable("NEURALIFE_GRIP_COMPARE_OPEN")=="1";
            Assert.LessOrEqual((paired?1:0)+(compareOpening?1:0)+(study==null?0:1),1,"Compare one change at a time");
            for(int i=1;i<=runs;i++)
            for(int order=0;order<(paired||compareOpening||study!=null?2:1);order++)
            {
                bool legacy=paired && (i+order)%2==1;
                bool priorOpening=compareOpening && (i+order)%2==1;
                bool reference=study!=null && (i+order)%2==1;
                string root=legacy || priorOpening || reference?Path.Combine(Path.GetDirectoryName(destination),
                    legacy?"Legacy":"Reference","PicoGrip"):destination;
                bool compareLanding=study=="Sector4" || study=="Sector2" || study=="Base12" || study=="Base16" || study=="Velocity12";
                bool motion=study=="Step" || study=="Smooth" || study=="Sync" || study=="Turn" || study=="Preload";
                bool full=study=="FullArm";
                bool contour=study=="Contour" || full;
                bool shape=study=="Shape" || contour;
                bool skinStudy=study=="Skin" || study=="Palm" || study=="Palm51" || study=="SamePalm";
                bool rolling=study=="P8Roll" || study=="P8Pulse";
                bool cap=study=="P8Tip" || study=="P8Edge";
                bool retirement=study=="Retire" || rolling;
                bool palmPair=study=="V7Palm" || cap,safetyPair=study=="V7Safety";
                skinStudy|=palmPair;
                bool align=shape || study=="Cadence" || study=="Surface" || compareLanding || motion || skinStudy || retirement || safetyPair;
                string arm=study=="Cadence"?"Firm":study;
                string landing=compareLanding?(reference?"Stock":study):null;
                string drive=study=="Surface"||compareLanding||motion||skinStudy||retirement||safetyPair?"Normal":reference?(arm=="Firm"?"Normal":null):arm;
                float? padding=shape?0f:(float?)null;
                if(skinStudy)padding=reference || palmPair || study=="SamePalm" ? 0f :
                    study=="Palm51" ? .0051f : study=="Palm" ? .0042f : .0015f;
                yield return Once(action,root,i,legacy,priorOpening,drive,align,landing,
                    motion?(reference?(study=="Turn"?"TurnRaw":study=="Preload"?"PreloadRaw":"Raw"):study):null,padding,study=="Palm" || study=="Palm51" || study=="SamePalm",
                    retirement ? (rolling || !reference) : (bool?)null,cap || contour || ((palmPair || shape) && !reference),safetyPair && !reference,
                    study=="P8Tip" && !reference ? 31 : (study=="V7Palm" || cap && reference ? 0 : -1),
                    rolling ? (reference?0f:6f) : -1f,study=="P8Pulse",study=="Surface"?reference:(bool?)null,stallHost,shape?(contour || !reference):(bool?)null,
                    contour?(full || !reference):(bool?)null,full && !reference);
                if(align && order==1)
                {
                    var key=action+"-"+i;
                    var pathA=Path.Combine(Path.GetDirectoryName(destination),"Reference","PicoGrip",key);
                    var pathB=Path.Combine(destination,key);
                    foreach(string file in new[]{"synthetic-pair.jsonl","cadence.txt"})
                        if(File.ReadAllText(Path.Combine(pathA,file))!=File.ReadAllText(Path.Combine(pathB,file)))
                            failures.Add(key+" mismatched "+file);
                }
                string result=File.ReadAllText(Path.Combine(root,action+"-"+i,"result.txt"));
                bool success=result.EndsWith("result=ok",StringComparison.Ordinal);
                if(legacy && (action==Action.Spike || action==Action.Sustained))
                {
                    // Positive reproduction is required for the unguarded control arm.
                    if(success || !result.Contains("interrupted") || !result.Contains("peer-lost") ||
                        !result.Contains("strike=90"))failures.Add(result);
                }
                else if(!success)failures.Add(result);
            }
            Assert.IsEmpty(failures,string.Join("\n",failures));
        }

        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceLift()=>Run(Action.Lift,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceImmediateLift()=>Run(Action.ImmediateLift,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceReverseOpen()=>Run(Action.ReverseOpen,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceRollOpen()=>Run(Action.RollOpen,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceTiltedRelease()=>Run(Action.TiltedRelease,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceStationary()=>Run(Action.Stationary,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceTranslate()=>Run(Action.Translate,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceSlowTranslate()=>Run(Action.SlowTranslate,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceRotate()=>Run(Action.Rotate,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceTableRelease()=>Run(Action.TableRelease,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceSwitchFinger()=>Run(Action.SwitchFinger,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceSpike()=>Run(Action.Spike,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceSustained()=>Run(Action.Sustained,"Surface");
        [UnityTest,Explicit("Match the released Elena forearms in ADL"),Timeout(900000)] public IEnumerator FullArmBottleReturn()=>Run(Action.BottleReturn,"FullArm");
        [UnityTest,Explicit("Match the released Elena forearms in ADL"),Timeout(900000)] public IEnumerator FullArmLift()=>Run(Action.Lift,"FullArm");
        [UnityTest,Explicit("Match the released Elena forearms in ADL"),Timeout(900000)] public IEnumerator FullArmRotate()=>Run(Action.Rotate,"FullArm");
        [UnityTest,Explicit("Match the released Elena forearms in ADL"),Timeout(900000)] public IEnumerator FullArmReverseOpen()=>Run(Action.ReverseOpen,"FullArm");
        [UnityTest,Explicit("Match the released Elena forearms in ADL"),Timeout(900000)] public IEnumerator FullArmTiltedRelease()=>Run(Action.TiltedRelease,"FullArm");
        [UnityTest,Explicit("Compare only the ADL wrist contour"),Timeout(900000)] public IEnumerator ContourBottleReturn()=>Run(Action.BottleReturn,"Contour");
        [UnityTest,Explicit("Compare only the ADL wrist contour"),Timeout(900000)] public IEnumerator ContourRotate()=>Run(Action.Rotate,"Contour");
        [UnityTest,Explicit("Compare only the ADL wrist contour"),Timeout(900000)] public IEnumerator ContourLift()=>Run(Action.Lift,"Contour");
        [UnityTest,Explicit("Compare only the ADL wrist contour"),Timeout(900000)] public IEnumerator ContourReverseOpen()=>Run(Action.ReverseOpen,"Contour");
        [UnityTest,Explicit("Compare only the ADL wrist contour"),Timeout(900000)] public IEnumerator ContourTiltedRelease()=>Run(Action.TiltedRelease,"Contour");
        [UnityTest,Explicit("Skinned default vessels"),Timeout(900000)] public IEnumerator ShapeLift()=>Run(Action.Lift,"Shape");
        [UnityTest,Explicit("Skinned default vessels"),Timeout(900000)] public IEnumerator ShapeRotate()=>Run(Action.Rotate,"Shape");
        [UnityTest,Explicit("Skinned default vessels"),Timeout(900000)] public IEnumerator ShapeReverseOpen()=>Run(Action.ReverseOpen,"Shape");
        [UnityTest,Explicit("Skinned default vessels"),Timeout(900000)] public IEnumerator ShapeBottleReturn()=>Run(Action.BottleReturn,"Shape");
        [UnityTest,Explicit("Skinned default vessels"),Timeout(900000)] public IEnumerator ShapeTiltedRelease()=>Run(Action.TiltedRelease,"Shape");
        [UnityTest,Explicit("Offline replay paused after impact"),Timeout(900000)] public IEnumerator ReplayHostPause()=>Run(Action.Impact,"Surface",true);
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceImpact()=>Run(Action.Impact,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceLittle()=>Run(Action.Little,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceThumb()=>Run(Action.Thumb,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceWrist()=>Run(Action.Wrist,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceWhole()=>Run(Action.Whole,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceFocus()=>Run(Action.Focus,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceBand0()=>Run(Action.Band0,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceBand30()=>Run(Action.Band30,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceBand50()=>Run(Action.Band50,"Surface");
        [UnityTest,Explicit("Matched vessel query replay"),Timeout(900000)] public IEnumerator SurfaceBand65()=>Run(Action.Band65,"Surface");

        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetySpike()=>Run(Action.Spike,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetySustained()=>Run(Action.Sustained,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyLittle()=>Run(Action.Little,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyThumb()=>Run(Action.Thumb,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyWrist()=>Run(Action.Wrist,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyWhole()=>Run(Action.Whole,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyImpact()=>Run(Action.Impact,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyFocus()=>Run(Action.Focus,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyModerateImpact()=>Run(Action.ModerateImpact,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyBand50()=>Run(Action.Band50,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyBand65()=>Run(Action.Band65,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetySwitchFinger()=>Run(Action.SwitchFinger,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyTranslate()=>Run(Action.Translate,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetySlowTranslate()=>Run(Action.SlowTranslate,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyStationary()=>Run(Action.Stationary,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyImmediateLift()=>Run(Action.ImmediateLift,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyLift()=>Run(Action.Lift,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyRotate()=>Run(Action.Rotate,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyTiltedRelease()=>Run(Action.TiltedRelease,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyReverseOpen()=>Run(Action.ReverseOpen,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyRollOpen()=>Run(Action.RollOpen,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7SafetyBottleReturn()=>Run(Action.BottleReturn,"V7Safety");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7PalmLift()=>Run(Action.Lift,"V7Palm");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8TipLift()=>Run(Action.Lift,"P8Tip");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8TipRotate()=>Run(Action.Rotate,"P8Tip");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8TipReverseOpen()=>Run(Action.ReverseOpen,"P8Tip");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8TipTiltedRelease()=>Run(Action.TiltedRelease,"P8Tip");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8TipBottleReturn()=>Run(Action.BottleReturn,"P8Tip");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8EdgeLift()=>Run(Action.Lift,"P8Edge");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8EdgeRotate()=>Run(Action.Rotate,"P8Edge");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8EdgeReverseOpen()=>Run(Action.ReverseOpen,"P8Edge");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8EdgeTiltedRelease()=>Run(Action.TiltedRelease,"P8Edge");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8EdgeBottleReturn()=>Run(Action.BottleReturn,"P8Edge");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8RollRollOpen()=>Run(Action.RollOpen,"P8Roll");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8RollReverseOpen()=>Run(Action.ReverseOpen,"P8Roll");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8RollTiltedRelease()=>Run(Action.TiltedRelease,"P8Roll");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8RollTableRelease()=>Run(Action.TableRelease,"P8Roll");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8RollRotate()=>Run(Action.Rotate,"P8Roll");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8RollLift()=>Run(Action.Lift,"P8Roll");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8RollBottleReturn()=>Run(Action.BottleReturn,"P8Roll");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadRotate()=>Run(Action.Rotate,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadLift()=>Run(Action.Lift,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadTranslate()=>Run(Action.Translate,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadBottleReturn()=>Run(Action.BottleReturn,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadSwitchFinger()=>Run(Action.SwitchFinger,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadBand50()=>Run(Action.Band50,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadSpike()=>Run(Action.Spike,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadSustained()=>Run(Action.Sustained,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadImpact()=>Run(Action.Impact,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadLittle()=>Run(Action.Little,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadThumb()=>Run(Action.Thumb,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadWrist()=>Run(Action.Wrist,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadWhole()=>Run(Action.Whole,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadFocus()=>Run(Action.Focus,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadRollOpen()=>Run(Action.RollOpen,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadReverseOpen()=>Run(Action.ReverseOpen,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadTiltedRelease()=>Run(Action.TiltedRelease,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadStationary()=>Run(Action.Stationary,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadImmediateLift()=>Run(Action.ImmediateLift,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadTableRelease()=>Run(Action.TableRelease,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator PreloadSlowTranslate()=>Run(Action.SlowTranslate,"Preload");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnRotate()=>Run(Action.Rotate,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnLift()=>Run(Action.Lift,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnTranslate()=>Run(Action.Translate,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnBottleReturn()=>Run(Action.BottleReturn,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnSwitchFinger()=>Run(Action.SwitchFinger,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnBand50()=>Run(Action.Band50,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnSpike()=>Run(Action.Spike,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnSustained()=>Run(Action.Sustained,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnImpact()=>Run(Action.Impact,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnLittle()=>Run(Action.Little,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnThumb()=>Run(Action.Thumb,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnWrist()=>Run(Action.Wrist,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnWhole()=>Run(Action.Whole,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnFocus()=>Run(Action.Focus,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnRollOpen()=>Run(Action.RollOpen,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnReverseOpen()=>Run(Action.ReverseOpen,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnTiltedRelease()=>Run(Action.TiltedRelease,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnStationary()=>Run(Action.Stationary,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnImmediateLift()=>Run(Action.ImmediateLift,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnTableRelease()=>Run(Action.TableRelease,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator TurnSlowTranslate()=>Run(Action.SlowTranslate,"Turn");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8PulseRollOpen()=>Run(Action.RollOpen,"P8Pulse");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8PulseReverseOpen()=>Run(Action.ReverseOpen,"P8Pulse");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8PulseTiltedRelease()=>Run(Action.TiltedRelease,"P8Pulse");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8PulseTableRelease()=>Run(Action.TableRelease,"P8Pulse");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8PulseRotate()=>Run(Action.Rotate,"P8Pulse");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8PulseLift()=>Run(Action.Lift,"P8Pulse");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator P8PulseBottleReturn()=>Run(Action.BottleReturn,"P8Pulse");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7PalmRotate()=>Run(Action.Rotate,"V7Palm");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7PalmReverseOpen()=>Run(Action.ReverseOpen,"V7Palm");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7PalmTiltedRelease()=>Run(Action.TiltedRelease,"V7Palm");
        [UnityTest,Explicit("Guarded vessel practice"),Timeout(900000)] public IEnumerator V7PalmBottleReturn()=>Run(Action.BottleReturn,"V7Palm");
        [UnityTest,Explicit("Original vs cleared free joint retirement"),Timeout(900000)] public IEnumerator RetireLift()=>Run(Action.Lift,"Retire");
        [UnityTest,Explicit("Original vs cleared free joint retirement"),Timeout(900000)] public IEnumerator RetireTableRelease()=>Run(Action.TableRelease,"Retire");
        [UnityTest,Explicit("Original vs cleared free joint retirement"),Timeout(900000)] public IEnumerator RetireRollOpen()=>Run(Action.RollOpen,"Retire");
        [UnityTest,Explicit("Original vs cleared free joint retirement"),Timeout(900000)] public IEnumerator RetireReverseOpen()=>Run(Action.ReverseOpen,"Retire");
        [UnityTest,Explicit("Original vs cleared free joint retirement"),Timeout(900000)] public IEnumerator RetireRotate()=>Run(Action.Rotate,"Retire");
        [UnityTest,Explicit("Original vs cleared free joint retirement"),Timeout(900000)] public IEnumerator RetireTiltedRelease()=>Run(Action.TiltedRelease,"Retire");
        [UnityTest,Explicit("Original vs cleared free joint retirement"),Timeout(900000)] public IEnumerator RetireBottleReturn()=>Run(Action.BottleReturn,"Retire");
        [UnityTest,Explicit("Two unmodified displays, same inputs and phase"),Timeout(900000)]
        public IEnumerator RepeatOriginalPalm()=>Run(Action.ReverseOpen,"SamePalm");

        [UnityTest,Explicit("Metacarpal display envelope"),Timeout(900000)] public IEnumerator Palm51Lift()=>Run(Action.Lift,"Palm51");
        [UnityTest,Explicit("Metacarpal display envelope"),Timeout(900000)] public IEnumerator Palm51Rotate()=>Run(Action.Rotate,"Palm51");
        [UnityTest,Explicit("Metacarpal display envelope"),Timeout(900000)] public IEnumerator Palm51ReverseOpen()=>Run(Action.ReverseOpen,"Palm51");
        [UnityTest,Explicit("Metacarpal display envelope"),Timeout(900000)] public IEnumerator Palm51TiltedRelease()=>Run(Action.TiltedRelease,"Palm51");
        [UnityTest,Explicit("Vessel web diagnostic"),Timeout(900000)] public IEnumerator PalmLift()=>Run(Action.Lift,"Palm");
        [UnityTest,Explicit("Vessel web diagnostic"),Timeout(900000)] public IEnumerator PalmRotate()=>Run(Action.Rotate,"Palm");
        [UnityTest,Explicit("Vessel web diagnostic"),Timeout(900000)] public IEnumerator PalmReverseOpen()=>Run(Action.ReverseOpen,"Palm");
        [UnityTest,Explicit("Vessel web diagnostic"),Timeout(900000)] public IEnumerator PalmTiltedRelease()=>Run(Action.TiltedRelease,"Palm");
        [UnityTest,Explicit("Vessel display and contact geometry"),Timeout(900000)] public IEnumerator SkinLift()=>Run(Action.Lift,"Skin");
        [UnityTest,Explicit("Vessel display and contact geometry"),Timeout(900000)] public IEnumerator SkinRotate()=>Run(Action.Rotate,"Skin");
        [UnityTest,Explicit("Vessel display and contact geometry"),Timeout(900000)] public IEnumerator SkinReverseOpen()=>Run(Action.ReverseOpen,"Skin");
        [UnityTest,Explicit("Vessel display and contact geometry"),Timeout(900000)] public IEnumerator SkinTiltedRelease()=>Run(Action.TiltedRelease,"Skin");

        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveStepTranslate()=>Run(Action.Translate,"Step");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveStepSlowTranslate()=>Run(Action.SlowTranslate,"Step");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveStepRotate()=>Run(Action.Rotate,"Step");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveSmoothTranslate()=>Run(Action.Translate,"Smooth");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveSmoothSlowTranslate()=>Run(Action.SlowTranslate,"Smooth");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveSmoothRotate()=>Run(Action.Rotate,"Smooth");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveSyncTranslate()=>Run(Action.Translate,"Sync");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveSyncSlowTranslate()=>Run(Action.SlowTranslate,"Sync");
        [UnityTest,Explicit("Matched physics study"),Timeout(900000)] public IEnumerator DriveSyncRotate()=>Run(Action.Rotate,"Sync");

        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Base12RollOpen()=>Run(Action.RollOpen,"Base12");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Base12ReverseOpen()=>Run(Action.ReverseOpen,"Base12");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Base12TiltedRelease()=>Run(Action.TiltedRelease,"Base12");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Base16RollOpen()=>Run(Action.RollOpen,"Base16");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Base16ReverseOpen()=>Run(Action.ReverseOpen,"Base16");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Base16TiltedRelease()=>Run(Action.TiltedRelease,"Base16");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Velocity12RollOpen()=>Run(Action.RollOpen,"Velocity12");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Velocity12ReverseOpen()=>Run(Action.ReverseOpen,"Velocity12");
        [UnityTest,Explicit("Free landing comparison"),Timeout(900000)] public IEnumerator Velocity12TiltedRelease()=>Run(Action.TiltedRelease,"Velocity12");
        [UnityTest,Explicit("Cup base manifold comparison"),Timeout(900000)] public IEnumerator Sector4RollOpen()=>Run(Action.RollOpen,"Sector4");
        [UnityTest,Explicit("Cup base manifold comparison"),Timeout(900000)] public IEnumerator Sector4ReverseOpen()=>Run(Action.ReverseOpen,"Sector4");
        [UnityTest,Explicit("Cup base manifold comparison"),Timeout(900000)] public IEnumerator Sector4TiltedRelease()=>Run(Action.TiltedRelease,"Sector4");
        [UnityTest,Explicit("Cup base manifold comparison"),Timeout(900000)] public IEnumerator Sector2RollOpen()=>Run(Action.RollOpen,"Sector2");
        [UnityTest,Explicit("Cup base manifold comparison"),Timeout(900000)] public IEnumerator Sector2ReverseOpen()=>Run(Action.ReverseOpen,"Sector2");
        [UnityTest,Explicit("Cup base manifold comparison"),Timeout(900000)] public IEnumerator Sector2TiltedRelease()=>Run(Action.TiltedRelease,"Sector2");
        [UnityTest,Explicit("Phase matched vessel practice"),Timeout(900000)] public IEnumerator PhaseForward()=>Run(Action.RollOpen,"Cadence");
        [UnityTest,Explicit("Phase matched vessel practice"),Timeout(900000)] public IEnumerator PhaseReverse()=>Run(Action.ReverseOpen,"Cadence");
        [UnityTest,Explicit("Phase matched vessel practice"),Timeout(900000)] public IEnumerator PhaseTilt()=>Run(Action.TiltedRelease,"Cadence");
        [UnityTest,Explicit("Phase matched vessel practice"),Timeout(900000)] public IEnumerator PhaseTurn()=>Run(Action.Rotate,"Cadence");
        [UnityTest,Timeout(900000)] public IEnumerator MotionForwardOpening()=>Run(Action.RollOpen);
        [UnityTest,Timeout(900000)] public IEnumerator MotionReverseOpening()=>Run(Action.ReverseOpen);
        [UnityTest,Timeout(900000)] public IEnumerator MotionBothReturn()=>Run(Action.BottleReturn);
        [UnityTest,Explicit("Editor stiffness comparison"),Timeout(900000)] public IEnumerator ProbeSpring()=>Run(Action.Lift,"Spring");
        [UnityTest,Explicit("Existing cylinder stiffness on both vessels"),Timeout(900000)] public IEnumerator ProbeCylinder()=>Run(Action.BottleReturn,"Cylinder");
        [UnityTest,Explicit("Editor timestep during forward release"),Timeout(900000)] public IEnumerator ProbeLandingPositive()=>Run(Action.RollOpen,"Clock");
        [UnityTest,Explicit("Editor timestep during reverse release"),Timeout(900000)] public IEnumerator ProbeLandingNegative()=>Run(Action.ReverseOpen,"Clock");
        [UnityTest,Explicit("Editor timestep during tilted release"),Timeout(900000)] public IEnumerator ProbeLandingTilt()=>Run(Action.TiltedRelease,"Clock");
        [UnityTest,Explicit("Editor timestep comparison"),Timeout(900000)] public IEnumerator ProbeClock()=>Run(Action.Rotate,"Clock");
        [UnityTest,Explicit("Fixture calibration, includes intentional no-acquisition samples"),Timeout(900000)] public IEnumerator CalibrateGripPositions()=>Run(Action.Calibration);
        [UnityTest,Timeout(900000)] public IEnumerator CheckBothAndOneSpike()=>Run(Action.Spike);
        [UnityTest,Timeout(900000)] public IEnumerator CheckSustainedSpike()=>Run(Action.Sustained);
        [UnityTest,Timeout(900000)] public IEnumerator CheckCupLift()=>Run(Action.Lift);
        [UnityTest,Timeout(900000)] public IEnumerator CheckImmediateLift()=>Run(Action.ImmediateLift);
        [UnityTest,Timeout(900000)] public IEnumerator CheckStaticTenSeconds()=>Run(Action.Stationary);
        [UnityTest,Timeout(900000)] public IEnumerator CheckTranslation()=>Run(Action.Translate);
        [UnityTest,Timeout(900000)] public IEnumerator CheckSlowTranslation()=>Run(Action.SlowTranslate);
        [UnityTest,Timeout(900000)] public IEnumerator CheckWristRotation()=>Run(Action.Rotate);
        [UnityTest,Timeout(900000)] public IEnumerator CheckRelease()=>Run(Action.Release);
        [UnityTest,Timeout(900000)] public IEnumerator CheckTableRelease()=>Run(Action.TableRelease);
        [UnityTest,Explicit("Identical weak support challenge with no recovery window")] public IEnumerator BandControl()=>Run(Action.Band0);
        [UnityTest,Explicit("41.67 ms weak support exceeds 30 ms")] public IEnumerator BandShort()=>Run(Action.Band30);
        [UnityTest,Timeout(900000)] public IEnumerator BandMedium()=>Run(Action.Band50);
        [UnityTest,Timeout(900000)] public IEnumerator BandLong()=>Run(Action.Band65);
        [UnityTest,Explicit("Geometry observation only")] public IEnumerator MeasureBand()=>Run(Action.BandProbe);
        [UnityTest,Timeout(900000)] public IEnumerator TiltedVesselRelease()=>Run(Action.TiltedRelease);
        [UnityTest,Timeout(900000)] public IEnumerator PracticeOpposedFinger()=>Run(Action.SwitchFinger);
        [UnityTest,Timeout(900000)] public IEnumerator LossLittleTip()=>Run(Action.Little);
        [UnityTest,Timeout(900000)] public IEnumerator LossThumbTip()=>Run(Action.Thumb);
        [UnityTest,Timeout(900000)] public IEnumerator LossWrist()=>Run(Action.Wrist);
        [UnityTest,Timeout(900000)] public IEnumerator LossWholeHand()=>Run(Action.Whole);
        [UnityTest,Timeout(900000)] public IEnumerator LossSessionFocus()=>Run(Action.Focus);
        [UnityTest,Timeout(900000)] public IEnumerator LossModerateImpact()=>Run(Action.ModerateImpact);
        [UnityTest,Timeout(900000)] public IEnumerator LossPhysicsImpact()=>Run(Action.Impact);
    }
}
#endif
