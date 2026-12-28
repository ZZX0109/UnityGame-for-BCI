using System;
using System.Text;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.R6
{
    // Local physics scene, no changes to global stepping, gravity or collision layers.
    // Only the two guide-constrained finger bodies receive motor forces.
    public sealed class NativeTransfer : IDisposable
    {
        readonly Scene scene;
        readonly PhysicsScene world;
        readonly Rigidbody left,right,payload;
        readonly RailContacts contacts;
        readonly PhysicMaterial[] materials=new PhysicMaterial[3];
        readonly StringBuilder csv=new StringBuilder(65536);
        public readonly RailTrial Trial;
        public readonly string Id=Guid.NewGuid().ToString("N");
        public readonly float Width;
        public bool Disposed{get;private set;}
        public Vector3 Position=>payload.position;
        public Quaternion Rotation=>payload.rotation;
        public Vector3 Left=>left.position;
        public Vector3 Right=>right.position;
        public bool Isolated=>world.IsValid() && !world.Equals(Physics.defaultPhysicsScene);
        public double Thumb=>contacts.Thumb;
        public double Opposing=>contacts.Opposing;
        public double Support=>contacts.Support;
        public double PeakDepth{get;private set;}
        public int Calls{get;private set;}
        double pending;

        public NativeTransfer(float mass=.14f,float mu=.55f,float width=.054f,
            float dx=0,float dz=0,bool compensated=true,bool cylinder=false){
            if(!(mass>=.05f && mass<=.26f && mu>=.04f && mu<=.9f && width>=.039f &&
                width<=.078f && Mathf.Abs(dx)<=.004f && Mathf.Abs(dz)<=.004f))
                throw new ArgumentOutOfRangeException("box parameters");
            if(!Application.isPlaying || !StandardGravity())
                throw new InvalidOperationException("Play mode and gravity (0,-9.81,0) required");
            Width=width;
            Trial=new RailTrial(compensated);
            scene=SceneManager.CreateScene("R61-Rail-"+Id,new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            try{
                world=scene.GetPhysicsScene();
                if(!Isolated)throw new InvalidOperationException("local physics unavailable");
                materials[0]=Surface(.5f); materials[1]=Surface(mu); materials[2]=Surface(.8f);
                var table=Box("Table",new Vector3(0,-.01f,0),new Vector3(1,.02f,1),materials[0]);
                Collider block=cylinder?Cylinder(new Vector3(dx,.0402f,dz),width,materials[1]):Box("Payload",new Vector3(dx,.0402f,dz),new Vector3(width,.08f,.082f),materials[1]);
                payload=Dynamic(block,mass,false);
                left=Finger(-1);right=Finger(1);
                contacts=block.gameObject.AddComponent<RailContacts>();
                contacts.Left=left.GetComponent<BoxCollider>();
                contacts.Right=right.GetComponent<BoxCollider>();
                contacts.Table=table;
                csv.AppendLine("tick,time_s,mass_kg,mu,width_m,dx_m,dz_m,compensated,x,y,z,qx,qy,qz,qw,leftX,leftY,rightX,rightY,thumb_N,opposing_N,table_N,Lx_N,Ly_N,Rx_N,Ry_N,target_m,depth_m,slip_m,padSlip_m,release,abort,passed");
                prefix=string.Format(CultureInfo.InvariantCulture,"{0:R},{1:R},{2:R},{3:R},{4:R},{5}",mass,mu,width,dx,dz,compensated?1:0);
            }
            catch{Dispose();throw;}
        }
        readonly string prefix;
        static bool StandardGravity()=>(Physics.gravity-new Vector3(0,-9.81f,0)).sqrMagnitude<1e-8f;
        static PhysicMaterial Surface(float mu)=>new PhysicMaterial{
            staticFriction=mu,dynamicFriction=mu,frictionCombine=PhysicMaterialCombine.Multiply,bounciness=0
        };
        BoxCollider Box(string name,Vector3 at,Vector3 size,PhysicMaterial mat){
            var go=new GameObject(name);
            SceneManager.MoveGameObjectToScene(go,scene);
            go.transform.position=at; // initialization only, before creating the collider
            var box=go.AddComponent<BoxCollider>();
            box.size=size;box.contactOffset=.0002f;box.sharedMaterial=mat;
            return box;
        }
        Mesh hull;
        MeshCollider Cylinder(Vector3 at,float diameter,PhysicMaterial material){
            // A 32-gon convex cylinder, same table, mass, height and opposing pads.
            var go=new GameObject("Cylinder");
            SceneManager.MoveGameObjectToScene(go,scene);
            go.transform.position=at;
            var v=new Vector3[66];var faces=new int[32*12];
            for(int i=0;i<32;i++){
                float a=2*Mathf.PI*i/32;
                var radial=.5f*diameter*new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                v[i]=radial-.04f*Vector3.up;v[i+32]=radial+.04f*Vector3.up;
                int j=(i+1)%32;
                Array.Copy(new[]{i,i+32,j,j,i+32,j+32,64,i,j,65,j+32,i+32},0,faces,i*12,12);
            }
            v[64]=Vector3.down*.04f;v[65]=Vector3.up*.04f;
            hull=new Mesh{vertices=v,triangles=faces};
            hull.RecalculateBounds();
            var body=go.AddComponent<MeshCollider>();
            body.convex=true;body.sharedMesh=hull;body.contactOffset=.0002f;body.sharedMaterial=material;
            return body;
        }
        static Rigidbody Dynamic(Collider c,float mass,bool pad){
            var b=c.gameObject.AddComponent<Rigidbody>();
            b.mass=mass;b.sleepThreshold=0;b.drag=b.angularDrag=0;
            b.solverIterations=45;b.solverVelocityIterations=8;
            if(pad)b.constraints=RigidbodyConstraints.FreezeRotation|RigidbodyConstraints.FreezePositionZ;
            return b;
        }
        Rigidbody Finger(int sign){
            var pad=Box(sign<0?"Thumb":"Opposing",new Vector3(sign*.056f,.043f,0),
                new Vector3(.012f,.032f,.014f),materials[2]);
            return Dynamic(pad,(float)RailTrial.PadMass,true);
        }
        static RailTrial.Pad Read(Rigidbody b)=>new RailTrial.Pad{
            X=b.position.x,H=b.position.y,Vx=b.velocity.x,Vh=b.velocity.y
        };
        public bool Step(){
            if(Disposed||Trial.Done)return false;
            if(!Isolated||!StandardGravity()){Stop("physics_context");return false;}
            if(!Trial.Begin(out var f))return false;
            contacts.Clear();
            try{
                left.AddForce((float)f.Lx,(float)f.Lh,0,ForceMode.Force);
                right.AddForce((float)f.Rx,(float)f.Rh,0,ForceMode.Force);
                world.Simulate((float)RailTrial.Dt);Calls++;
                var p=Position;var q=Rotation;
                if(left.position.y<=.016f || right.position.y<=.016f){
                    Stop("pad_table");return false;
                }
                if(!Trial.End(new RailTrial.State{Left=Read(left),Right=Read(right),X=p.x,H=p.y,Y=p.z,
                    Thumb=Thumb,Opposing=Opposing,Support=Support}))return false;
                PeakDepth=Math.Max(PeakDepth,contacts.Depth);
                csv.AppendFormat(CultureInfo.InvariantCulture,
                    "{0},{1:R},{2},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9:R},{10:R},{11:R},{12:R},{13:R},{14:R},{15:R},{16:R},{17:R},{18:R},{19:R},{20:R},{21:R},{22:R},{23:R},{24:R},{25},{26},{27}\n",
                    Trial.Tick-1,Trial.Tick*RailTrial.Dt,prefix,p.x,p.y,p.z,q.x,q.y,q.z,q.w,Left.x,Left.y,Right.x,Right.y,
                    Thumb,Opposing,Support,f.Lx,f.Lh,f.Rx,f.Rh,Trial.TargetHeight,contacts.Depth,Trial.Slip,Trial.PadSlip,
                    Trial.Pilot.Release,Trial.Pilot.Reason,Trial.Passed?1:0);
                return true;
            }catch{Stop("simulate_error");throw;}
        }
        public void Pump(double elapsed){
            if(Trial.Done||Disposed)return;
            if(!(elapsed>=0 && pending+elapsed<=.25)){Stop("backlog");return;}
            pending+=elapsed;
            while(pending+1e-10>=RailTrial.Dt && !Trial.Done){
                pending-=RailTrial.Dt;
                if(!Step())break;
            }
        }
        public string Csv()=>csv.ToString();
        public void Stop(string reason="cancel"){
            if(!Trial.Done)Trial.Stop(reason);
            pending=0;
        }
        public void Dispose(){
            if(Disposed)return;
            Stop();Disposed=true;
            if(scene.IsValid() && scene.isLoaded)SceneManager.UnloadSceneAsync(scene);
            if(hull)UnityEngine.Object.Destroy(hull);
            foreach(var m in materials)if(m)UnityEngine.Object.Destroy(m);
        }
    }
}
