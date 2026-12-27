using System.Collections.Generic;
using UnityEngine;
using Proximity = Neuralife.VirtualHand.Experiments.ContactGrasp.ContactGraspLabDriver.ManualGraspProximity;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.R4Interaction
{
    public sealed class DeskProp : MonoBehaviour
    {
        public Item Spec;
        public PhysicalGraspBody Profile;
        public GraspGeometryTarget Geometry { get; private set; }
        public readonly Transfer State=new Transfer();
        public Collider Support;
        public bool OnBase, Bound, Fresh;
        public bool? LastBoxInside { get; internal set; }
        public HandleGrip Grip;
        public readonly PlateRoute Route=new PlateRoute();
        public int Hand;
        public float? Slip;
        public readonly Vector3?[] Previous={null,null};
        public Rigidbody Body => Profile.body;

        public float Bottom
        {
            get
            {
                float bottom=float.PositiveInfinity;
                foreach(var part in Profile.colliders) bottom=Mathf.Min(bottom,part.bounds.min.y);
                return bottom;
            }
        }
        public bool Still => Body.velocity.sqrMagnitude<.0004f && Body.angularVelocity.sqrMagnitude<.16f;
        public bool Supported(float bottom,float baseY) => OnBase && Mathf.Abs(bottom-baseY)<.002f &&
            (!Spec.Wrap || Vector3.Dot(transform.up,Vector3.up)>.96f);

        void BoxAxes(out Vector3 a,out Vector3 b,out Vector3 c)
        {
            // Use the solved Rigidbody rotation even with rendering interpolation.
            var rotation=Body.rotation;
            a=rotation*new Vector3(Spec.Width*.5f,0,0);
            b=rotation*new Vector3(0,Spec.Height*.5f,0);
            c=rotation*new Vector3(0,0,Spec.Depth*.5f);
        }

        public bool InsideDeskZone(Vector2 offset)
        {
            if(Spec.Shape!=Form.Block && Spec.Shape!=Form.Eraser)
                return offset.magnitude+Spec.Width*.5f<=DropZone.DesktopRadius;
            BoxAxes(out var a,out var b,out var c);
            return DropZone.ContainsBox(DropZone.DesktopRadius,offset.x,offset.y,a.x,a.z,b.x,b.z,c.x,c.z);
        }

        public PlateZone Footprint(Vector2 offset)
        {
            if(Spec.Shape==Form.Fruit) return PlateGeometry.Sphere(offset.x,offset.y,Spec.Width*.5f);
            if(Spec.Shape!=Form.Eraser) return PlateZone.Unknown;
            BoxAxes(out var a,out var b,out var c);
            return PlateGeometry.Box(offset.x,offset.y,a.x,a.z,b.x,b.z,c.x,c.z);
        }

        // ContactGrasp fills the same sample buffers for selection, scoring and
        // display. Never read the retained reference for a different physics step.
        readonly Proximity[] patches=new Proximity[2];
        readonly int[] patchStep=new int[2];
        internal void Remember(int hand,int tick,Proximity sample)
        {
            patches[hand]=sample;
            patchStep[hand]=tick;
        }
        internal bool TryPatch(int hand,int tick,out Proximity sample)
        {
            bool current=tick>0 && patchStep[hand]==tick;
            sample=current?patches[hand]:default;
            return current;
        }

        // A sleeping body does not receive Stay. Keep support until Exit, with a
        // separate height and velocity check at scoring time.
        void OnCollisionEnter(Collision other) => OnCollisionStay(other);
        void OnCollisionExit(Collision other) { if(other.collider==Support) OnBase=false; }
        void OnCollisionStay(Collision other)
        {
            if(other.collider!=Support) return;
            OnBase=false;
            for(int i=0;i<other.contactCount;i++)
                if(other.GetContact(i).normal.y>.65f) OnBase=true;
        }

        public static Collider Part(Transform root,PrimitiveType type,Vector3 size,Vector3 at,Color tint,float yaw=0)
        {
            var go=GameObject.CreatePrimitive(type);
            go.transform.SetParent(root,false);
            go.transform.localPosition=at;
            go.transform.localRotation=Quaternion.Euler(0,yaw,0);
            go.transform.localScale=type==PrimitiveType.Cylinder?Vector3.Scale(size,new Vector3(1,.5f,1)):size;
            var colors=new MaterialPropertyBlock();
            colors.SetColor("_Color",tint);
            colors.SetColor("_BaseColor",tint);
            go.GetComponent<Renderer>().SetPropertyBlock(colors);
            var c=go.GetComponent<Collider>();
            if(type==PrimitiveType.Cylinder)
            {
                DestroyImmediate(c);
                var disk=go.AddComponent<MeshCollider>();
                disk.sharedMesh=go.GetComponent<MeshFilter>().sharedMesh;
                disk.convex=true;
                c=disk;
            }
            c.contactOffset=.0005f;
            return c;
        }

        public static DeskProp Make(Item item,Transform parent,Vector3 front,Collider support)
        {
            var go=new GameObject(item.Name+" #"+item.Id);
            go.transform.SetParent(parent,false);
            var p=go.AddComponent<DeskProp>();
            p.Spec=item;
            p.Support=support;
            go.transform.position=front+new Vector3(item.X,item.Height*.5f+.0006f,item.Z);
            var target=p.Geometry=go.AddComponent<GraspGeometryTarget>();
            target.objectId=item.Id;
            target.targetId="nl-oth-"+item.Id;
            bool ball=item.Shape==Form.Fruit;
            target.shape=item.Wrap?GraspGeometryTarget.SurfaceShape.Cylinder:
                ball?GraspGeometryTarget.SurfaceShape.Sphere:GraspGeometryTarget.SurfaceShape.Box;
            target.boxSizeM=new Vector3(item.Width,item.Height,item.Depth);
            target.cylinderRadiusM=target.sphereRadiusM=item.Width*.5f;
            target.cylinderHeightM=item.Height;
            var parts=new List<Collider>();
            if(item.Wrap)
            {
                var glaze=new Color(.28f,.73f,.83f);
                target.wallM=.003f;
                parts.Add(Part(go.transform,PrimitiveType.Cylinder,new Vector3(.08f,.003f,.08f),
                    Vector3.down*((item.Height-.003f)*.5f),glaze));
                for(int i=0;i<24;i++)
                {
                    float yaw=i*15;
                    parts.Add(Part(go.transform,PrimitiveType.Cube,new Vector3(.01055f,item.Height-.003f,.003f),
                        Quaternion.Euler(0,yaw,0)*new Vector3(0,.0015f,.0385f),glaze,yaw));
                }
                foreach(float y in new[]{-.028f,.028f})
                    parts.Add(Part(go.transform,PrimitiveType.Cube,new Vector3(.028f,.007f,.009f),
                        new Vector3(.052f,y,0),glaze));
                parts.Add(Part(go.transform,PrimitiveType.Cube,new Vector3(.007f,.06f,.009f),
                    new Vector3(.065f,0,0),glaze));
            }
            else parts.Add(Part(go.transform,ball?PrimitiveType.Sphere:PrimitiveType.Cube,target.boxSizeM,
                Vector3.zero,ball?new Color(.63f,.85f,.19f):item.Shape==Form.Handle?
                    new Color(.15f,.41f,.49f):new Color(1,.61f,.28f)));
            target.sceneCollider=parts[0];
            var profile=p.Profile=go.AddComponent<PhysicalGraspBody>();
            profile.objectId=item.Id;
            profile.body=go.AddComponent<Rigidbody>();
            profile.massKg=profile.body.mass=item.Mass;
            profile.staticFriction=item.Friction;
            profile.dynamicFriction=item.Friction*.8f;
            profile.colliders=parts.ToArray();
            profile.linearSpring=10000;
            profile.linearDamper=2*Mathf.Sqrt(item.Mass*profile.linearSpring);
            profile.angularSpring=9; profile.angularDamper=.09f;
            profile.maxForceN=12; profile.maxTorqueNm=.35f; profile.maxSlipM=.012f;
            profile.body.angularDrag=ball?3f:.2f;
            return p;
        }
    }
}
