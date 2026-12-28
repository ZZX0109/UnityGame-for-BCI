using System;
using System.Linq;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
using UnityEngine;

namespace Neuralife.G2
{
    // A copy of the SAME 38 x 100 mm load per model, independently evolved.
    // Only the existing Transport can acquire, lift, slip or release a load.
    [Serializable]
    public sealed class LoadTrace
    {
        public float[] gap_mm;
        public float[] planned_mm,solved_mm,integrated_mm;
        public Vector3 wrist_m, object_m,velocity_mps,relative_velocity_mps;
        public int opposed_mask, support_frames, compression_mask;
        public bool side_wrap,thumb_end_contact;
        public string physical_state;
        [NonSerialized] public float? slip_mm;
        public float height_mm,min_proxy_gap_mm,integrated_palm_compression_mm;
        public bool palm_support,geometry_valid;
        public bool contact,grip,lifted,released,dropped;
        public static LoadTrace Read(MotionFrame m,float[] gaps,ContactSample[] patch,Setup s,ContactSample integratedPalm=null)
        {
            float min=patch.Min(c=>c.gap);
            var axis=ContactGeometry.Axis(s);
            var sample=new LoadTrace {
                velocity_mps=m.velocity, relative_velocity_mps=m.velocity-m.wristVelocity,
                planned_mm=patch.Select(c=>1000*c.candidateGap).ToArray(),
                solved_mm=patch.Select(c=>1000*c.gap).ToArray(),
                integrated_mm=patch.Select(c=>1000*ContactGeometry.Distance(c.center,s,ContactGeometry.Center(s)+m.Relative,c.radius,out _,out _)).ToArray(),
                wrist_m=m.hand,object_m=m.position,physical_state=m.state,support_frames=m.supportFrames,
                thumb_end_contact=patch.Any(c=>c.finger==0 && c.valid && c.touching && Mathf.Abs(Vector3.Dot(c.normal,axis))>=.2f),
                side_wrap=Bench.SideWrap(patch,axis),gap_mm=gaps,contact=patch.Any(c=>c.finger<5&&c.touching),
                palm_support=patch.Any(c=>c.part=="palm"&&c.touching),min_proxy_gap_mm=1000*min,
                geometry_valid=patch.All(c=>c.valid) && min>=-ContactGeometry.Touch,grip=m.grip,
                lifted=m.grip && m.position.z>.06f,height_mm=1000*m.position.z,
                released=m.released,dropped=m.dropped,
                slip_mm=m.grip||m.dropped||m.released?m.slip*1000:(float?)null };
            foreach(var p in patch) if(p.finger<5 && p.touching && p.valid && p.compression>.003f*s.baseline) sample.compression_mask|=1<<p.finger;
            foreach(var palm in patch.Where(c=>c.part=="palm"&&c.valid&&c.touching&&c.facing>.2f&&Mathf.Abs(Vector3.Dot(c.normal,axis))<.2f))
                foreach(var c in patch)
                    if(c.finger<5&&c.valid&&c.touching&&(c.part!="pad"||c.facing>.2f)&&Mathf.Abs(Vector3.Dot(c.normal,axis))<.2f&&Vector3.Dot(palm.normal,c.normal)<-.4f)
                        sample.opposed_mask|=1<<c.finger;
            if(integratedPalm!=null){
                sample.integrated_mm[patch.Length-1]=integratedPalm.gap*1000;
                sample.integrated_palm_compression_mm=integratedPalm.compression*1000;
            }
            sample.geometry_valid &= sample.integrated_mm.All(v=>float.IsFinite(v)&&v>=-ContactGeometry.Touch*1000);
            return sample;
        }
    }

    // Bone proxies and neutral palmar surface samples, not measured pressure. Coordinates are rigid and metric.
    internal sealed class SyncWearer
    {
        internal const float TissueTravelM=.006f;
        public readonly HandRigDriver driver;
        public readonly GloveVisualBinder garment;
        public readonly Transform root;
        readonly Transform[,] joints=new Transform[5,4];
        readonly Transform load;
        readonly Vector3 home;
        SurfaceCompliance body,cover;
        public void RestoreSurface(){body?.Restore();cover?.Restore();}
        public void ResolveSurface()
        {
            if(!surface.enabled)return;
            (body??=new SurfaceCompliance(GloveVisualBinder.Body(driver))).Resolve(load);
            if(garment)(cover??=new SurfaceCompliance(garment.GetComponent<SkinnedMeshRenderer>())).Resolve(load);
        }
        public void Dispose(){body?.Dispose();cover?.Dispose();UnityEngine.Object.Destroy(palmMesh);}
        Vector3 axisX,axisY,axisZ,origin;
        readonly float palmSign,padOffset;
        readonly float radius;
        readonly float[] applied=new float[20];
        readonly Transform wrist;
        readonly SkinnedMeshRenderer palmSkin;
        readonly Mesh palmMesh=new Mesh();
        readonly System.Collections.Generic.List<Vector3> vertices=new System.Collections.Generic.List<Vector3>();
        readonly System.Collections.Generic.List<int> metacarpals=new System.Collections.Generic.List<int>();
        bool transportStarted;
        Transport transport;
        readonly MeshRenderer surface;
        public readonly Vector3 focus,look;
        public SyncWearer(GameObject pair,Transform holder,bool worn,Material material)
        {
            root=holder;home=root.position;
            var right=pair.transform.Find("Right wrist").GetComponentInChildren<HandRigDriver>(true);
            driver=UnityEngine.Object.Instantiate(right,holder,false);
            driver.gameObject.SetActive(true);
            if(driver.IsMirrored || !driver.HasNativeProfileBindings)throw new InvalidOperationException("Expected Elena R");
            if(worn)
            {
                garment=GloveVisualBinder.Mount(driver,holder);
                if(!garment)throw new InvalidOperationException("Missing image-fit glove");
            }
            foreach(var renderer in holder.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                renderer.updateWhenOffscreen=true;
                renderer.forceMatrixRecalculationPerRender=true;
            }
            var nodes=driver.GetComponentsInChildren<Transform>(true);
            Transform Bone(string name)=>nodes.First(n=>n.name.StartsWith(name,StringComparison.Ordinal));
            wrist=Bone("hand.R_02");
            string[] digits={"thumb","index","middle","ring","pinky"};
            for(int d=0;d<5;d++)for(int j=0;j<4;j++)
                joints[d,j]=Bone(digits[d]+(j==3?"_03.R_end":"_0"+(j+1)+".R_"));
            driver.SetControls(PoseLibrary.OpenPose(driver));
            var basePoint=joints[2,0].position;
            axisZ=(basePoint-wrist.position).normalized;
            axisY=Vector3.ProjectOnPlane(joints[1,0].position-joints[4,0].position,axisZ).normalized;
            var x=Vector3.Cross(axisZ,axisY);
            Vector3 open=joints[2,3].position;
            driver.SetControls(PoseLibrary.FistPose(driver));
            palmSign=Vector3.Dot(joints[2,3].position-open,x)>0?1:-1;
            axisX=x*palmSign;
            radius=worn?.007f:.006f;
            Up=axisZ;
            focus=basePoint-root.position;
            look=(axisX*(worn?.8f:-.83f)-axisY*.66f+axisZ*.08f).normalized;
            var obj=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            obj.name="Independent simulated cylinder";
            obj.GetComponent<Collider>().enabled=false;
            surface=obj.GetComponent<MeshRenderer>();
            surface.sharedMaterial=material;
            load=obj.transform;
            load.SetParent(holder.parent,false);
            load.rotation=Quaternion.FromToRotation(Vector3.up,axisY);

            Reset();
            // Establish the pad centre from the open palm mesh once. No fitting
            // to the object position or to the outcome of a grasp.
            Vector3 reference=Register();
            var skin=palmSkin=GloveVisualBinder.Body(driver);
            var mesh=new Mesh();
            try
            {
                skin.BakeMesh(mesh,true);
                float best=float.PositiveInfinity;
                foreach(var local in mesh.vertices)
                {
                    Vector3 v=skin.transform.TransformPoint(local)-reference;
                    float xDist=Vector3.Dot(v,axisX);
                    float error=Vector3.ProjectOnPlane(v,axisX).sqrMagnitude;
                    if(xDist<=0 || error>=best)continue;
                    padOffset=xDist-FK.Radius;
                    best=error;
                }
                if(best>.0001f)throw new InvalidOperationException("Elena palm registration failed");
                // Select the palmar side of the metacarpal band in the
                // neutral pose. Neither the load nor its yaw enters this fit.
                mesh.GetVertices(vertices);
                float span=Vector3.Distance(joints[1,0].position,joints[4,0].position);
                for(int i=0;i<vertices.Count;i++)
                {
                    var v=skin.transform.TransformPoint(vertices[i])-reference;
                    float along=Vector3.Dot(v,axisZ);
                    if(Vector3.Dot(v,axisX)>0 && along>=-.022f && along<=.022f &&
                        Mathf.Abs(Local(v+reference).y)<=span*.5f)metacarpals.Add(i);
                }
                if(metacarpals.Count==0)throw new InvalidOperationException("No palmar skin samples");
            }
            finally{UnityEngine.Object.Destroy(mesh);}
        }

        public Vector3 Up {get;}
        // Elena cups the metacarpals as the fingers flex. Recompute the rigid
        // palm axes on every driver evaluation, including contact bisection.
        Vector3 Register()
        {
            var knuckle=joints[2,0].position;
            axisY=(joints[1,0].position-joints[4,0].position).normalized;
            axisZ=Vector3.ProjectOnPlane(knuckle-wrist.position,axisY).normalized;
            axisX=palmSign*Vector3.Cross(axisZ,axisY);
            var palm=knuckle-axisZ*.022f+axisX*padOffset;
            // Centre the fixture across the whole MCP span, keeping the
            // independently measured middle metacarpal as the palm probe.
            var spanCenter=(joints[1,0].position+joints[4,0].position)*.5f;
            origin=palm+Vector3.Project(spanCenter-knuckle,axisY)-axisZ*.111f-axisX*.026f-root.position;
            return palm;
        }
        public void Reset()
        {
            root.position=home;body?.Restore();cover?.Restore();
            transport=null;transportStarted=false;
            surface.enabled=false;
            Array.Copy(PoseLibrary.OpenPose(driver),applied,20);
            driver.SetControls(applied);
        }
        Vector3 Local(Vector3 world)
        {
            Vector3 q=world-root.position-origin;
            return new Vector3(Vector3.Dot(q,axisX),Vector3.Dot(q,axisY),Vector3.Dot(q,axisZ));
        }
        public Vector3 World(Vector3 p)=>axisX*p.x+axisY*p.y+axisZ*p.z;
        // Sample each fingertip and the three phalanx midpoints.
        float Sample(int d,Setup s,ContactSample[] samples=null,float[] planned=null)
        {
            float min=float.PositiveInfinity;
            for(int j=0;j<4;j++)
            {
                var p=Local(joints[d,j].position);
                if(j<3)p=(p+Local(joints[d,j+1].position))*.5f;
                float gap=ContactGeometry.Distance(p,s,transport.Center,radius,out _,out _);
                int i=d*4+j;
                if(samples!=null)samples[i]=ContactGeometry.Sample(p,Vector3.zero,d,"link",radius,s,transport.Center,planned[i],true);
                else if(planned!=null)planned[i]=gap;
                min=Mathf.Min(min,gap);
            }
            return min;
        }

        // Resolve the unilateral compression of the soft tissue beside
        // the central rigid pad. Only an actual intersecting surface can
        // yield. Never move the hand, close a gap or move a free cylinder.
        ContactSample SkinPatch(Setup s)
        {
            var matrix=palmSkin.transform.localToWorldMatrix;
            float depth=float.PositiveInfinity;
            Vector3 point=default,outward=default;
            var center=transport.Center;
            foreach(int i in metacarpals)
            {
                var p=Local(matrix.MultiplyPoint3x4(vertices[i]));
                float d=ContactGeometry.Distance(p,s,center,0,out _,out var n);
                if(d>=depth)continue;
                depth=d;
                point=p;
                outward=n;
            }
            float compression=Mathf.Clamp(-depth,0,TissueTravelM);
            var patch=ContactGeometry.Sample(point+outward*compression,Vector3.right,
                6,"palm",0,s,center,depth,float.IsFinite(depth));
            patch.remainingTravel=TissueTravelM-compression;
            return patch;
        }

        public LoadTrace Apply(float[] pose,Setup s,float[] request=null)
        {
            if(pose==null)return null;
            if(!s.wrap){driver.SetControls(pose);return null;}
            transport??=new Transport(s,Local(Register()));
            if(!transportStarted && s.handGoal!=Vector3.zero)
            {
                // A missed wrap leaves the hand at the approach pose.
                s=s.Copy();
                s.handGoal=Vector3.zero;
            }
            var planned=new float[20];
            var previous=(float[])applied.Clone();
            var goal=new float[20];
            for(int i=0;i<20;i++)goal[i]=Mathf.MoveTowards(applied[i],pose[i],.04f);
            Array.Copy(goal,applied,20);
            driver.SetControls(applied);Register();
            for(int d=0;d<5;d++)Sample(d,s,null,planned);
            // The native rig cups all metacarpals together. Project each blocked
            // digit, then recheck the whole patch in the updated palm frame.
            for(int pass=0;pass<6;pass++)
            {
                bool changed=false;
                for(int d=0;d<5;d++)
                {
                    float distance=Sample(d,s);
                    int first=4*d;
                    bool blocked=applied[first]!=goal[first]||applied[first+1]!=goal[first+1]||applied[first+2]!=goal[first+2];
                    if(distance>=-ContactGeometry.Touch && (!blocked || distance<=ContactGeometry.Touch))continue;
                    void Set(float v)
                    {
                        for(int k=4*d;k<4*d+3;k++)
                            applied[k]=v<0?previous[k]*(1+v):Mathf.Lerp(previous[k],goal[k],v);
                        driver.SetControls(applied);Register();
                    }
                    if(distance>=0){Set(1);if(Sample(d,s)>=0)continue;}
                    // The thumb can pass the end cap before touching the side.
                    // Bracket the local crossing instead of jumping to an earlier root.
                    float high=1,low=0;
                    Set(low);
                    while(low>-1 && Sample(d,s)<0)
                    {
                        high=low;
                        low=Mathf.Max(-1,low-.02f);
                        Set(low);
                    }
                    for(int n=0;n<15;n++)
                    {
                        float mid=(low+high)*.5f;
                        Set(mid);
                        if(Sample(d,s)<0)high=mid;else low=mid;
                    }
                    Set(low);
                    changed=true;
                }
                if(!changed)break;
            }
            var f=new Feedback{valid=true,contacts=new ContactSample[22]};
            for(int d=0;d<5;d++)Sample(d,s,f.contacts,planned);
            f.contacts[20]=ContactGeometry.Sample(Local(Register()),Vector3.right,5,"palm",FK.Radius,s,transport.Center,0,true);
            body?.Restore();
            palmSkin.BakeMesh(palmMesh,true);
            palmMesh.GetVertices(vertices);
            Vector3 before=transport.Center;
            f.contacts[21]=SkinPatch(s);
            f.wrapContact=Bench.SideWrap(f.contacts,ContactGeometry.Axis(s));
            var cmd=new float[13];var now=new float[13];
            for(int d=0;d<5;d++)
            {
                int j=d==0?11:Bench.Drives[d][0];
                // Only the release test needs the input before the pneumatic lag.
                cmd[j]=request!=null&&s.request=="Release"?request[d]:pose[4*d];
                now[j]=applied[4*d];
            }
            var m=transport.Advance(s,f,true,(float)HandSyncTrial.Dt,cmd,now);
            // During set-down, keep the commanded destination while the
            // fingers open. A new wrap still needs fresh stable support.
            transportStarted=m.grip || (transportStarted && s.request=="Release" && s.handGoal!=Vector3.zero);
            var gaps=new float[5];
            for(int d=0;d<5;d++)gaps[d]=1000*ContactGeometry.Distance(Local(joints[d,3].position),s,transport.Center,radius,out _,out _);
            surface.enabled=true;
            load.localScale=new Vector3(s.diameter,s.thickness*.5f,s.diameter);
            load.rotation=Quaternion.FromToRotation(Vector3.up,World(ContactGeometry.Axis(s)));
            // Re-evaluate the same undeformed skin at the integrated centre.
            // Preserve the raw depth and test residual overlap beyond travel.
            var palm=(transport.Center-before).sqrMagnitude>1e-16f?SkinPatch(s):f.contacts[21];
            root.position=home+World(m.hand);
            load.position=root.position+origin+World(transport.Center);
            return LoadTrace.Read(m,gaps,f.contacts,s,palm);
        }
    }
}
