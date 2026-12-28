using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public sealed partial class FunctionalAssessment
    {
        Vector3 deskFront;
        int Sign=>hand==0?1:-1;
        static readonly Color Teal=new Color(.05f,.77f,.69f);
        static readonly Color Amber=new Color(.99f,.63f,.18f);
        const float Zone=.058f;
        void BuildTransport(BilateralTaskSuite factory)
        {
            if(Trial.Task==FunctionTask.Blocks)
            {
                for(int i=0;i<6;i++)
                {
                    var point=deskFront+new Vector3(-Sign*(.093f+.086f*(i%3)),.018f,.145f+.14f*(i/3));
                    props.Add(factory.MakeProp("方块 "+(i+1),PrimitiveType.Cube,Vector3.one*.036f,point,Amber));
                }
                var wall=GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name="隔板";
                wall.transform.position=deskFront+new Vector3(0,AssessmentTrial.DividerM/2,.21f);
                wall.transform.localScale=new Vector3(.008f,AssessmentTrial.DividerM,.4f);
                wall.GetComponent<Collider>().contactOffset=.0005f;
                decorations.Add(wall);
                Paint(wall,Color.white);
                Goal=deskFront+new Vector3(Sign*.15f,.0008f,.21f);
                Outline(.144f,.19f);
                return;
            }
            var diameter=AssessmentTrial.DiameterMm(slot)*.001f;
            var start=deskFront+new Vector3(-Sign*.14f,.05f,.24f);
            var cylinder=factory.MakeProp("圆柱",PrimitiveType.Cylinder,new Vector3(diameter,.05f,diameter),start,Amber);
            // Keep the existing physical cup response across all three diameters.
            props.Add(cylinder);
            PlaceGoal();
        }
        void PlaceGoal()
        {
            Goal=deskFront+new Vector3(-Sign*.043f,.0008f,.102f);
            Outline(Zone,Zone);
        }
        static void Paint(GameObject obj,Color color)
        {
            var block=new MaterialPropertyBlock();
            block.SetColor("_Color",color);
            obj.GetComponent<Renderer>().SetPropertyBlock(block);
        }
        void Outline(float x,float z)
        {
            var obj=new GameObject("放置区");
            decorations.Add(obj);
            var line=obj.AddComponent<LineRenderer>();
            line.sharedMaterial=props[0].Root.GetComponentInChildren<MeshRenderer>().sharedMaterial;
            line.loop=true; line.positionCount=4;line.widthMultiplier=.005f;
            line.SetPositions(new[]{Goal+new Vector3(-x,0,-z),Goal+new Vector3(-x,0,z),
                Goal+new Vector3(x,0,z),Goal+new Vector3(x,0,-z)});
            Paint(obj,Teal);
        }
        int Owner(int id)
        {
            if(lab.TryGetManualGraspFeedback(id,out var f)&&f.Owner.HasValue) return (int)f.Owner.Value;
            return -1;
        }
        float cylinderGap,cylinderTilt;
        bool cylinderOwned;
        // Signed clearance of the actual lower rim. Collider.bounds is a world
        // AABB and can overestimate the vertical extent of a tilted cylinder.
        public static float RimClearance(float centerY,float radius,float height,float upY)
        {
            return Neuralife.VirtualHand.UpperLimb.BilateralUpperLimbController.RimClearance(centerY,radius,height,upY);
        }
        void ReadTransport(double now)
        {
            int bindings=0;
            foreach(var p in props) if(Owner(p.Id)>=0) bindings++;
            var intent=lab.contactDriver.ManualIntent;
            Trial.CloseInput(now,intent[hand],bindings>0);
            bool box=Trial.Task==FunctionTask.Blocks;
            foreach(var p in props)
            {
                if(Trial.Done) break;
                int owner=Owner(p.Id);
                if(bindings>1&&owner>=0){Trial.Reject(now,"MultiGrip",p.Id);continue;}
                if(!lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)hand,p.Id,out var c))
                {Trial.Tick(now,false);return;}
                Bounds bounds=p.Collider.bounds;
                foreach(var part in p.Profile.colliders) bounds.Encapsulate(part.bounds);
                Vector3 delta=p.Position-p.Initial;
                Vector3 offset=p.Position-Goal;
                Vector3 rel=p.Position-deskFront;
                float x=Sign*rel.x;
                bool corridor=rel.z-bounds.extents.z>=.01f && rel.z+bounds.extents.z<=.41f;
                bool over=box ? x-bounds.extents.x>=.006f&&x+bounds.extents.x<=.294f&&corridor :
                    Mathf.Abs(offset.x)+bounds.extents.x<=Zone && Mathf.Abs(offset.z)+bounds.extents.z<=Zone;
                const float quietSpeed = .035f;
                bool moving = owner<0 && over && !(box
                    ? ManualGraspFeedback.WithinPlacementSpeed(bounds,p.Body.worldCenterOfMass,
                        p.Body.velocity,p.Body.angularVelocity,quietSpeed*quietSpeed)
                    : ManualGraspFeedback.WithinCylinderSpeed(p.Body.GetPointVelocity(p.Position),
                        p.Body.angularVelocity,p.Root.transform.up,p.Size.x*.5f,p.Size.y*.5f,quietSpeed));
                var s=new TransferObservation{
                    surfaceMoving=moving,
                    id=p.Id,owner=owner,mask=c.SupportMask&31,commanded=intent[hand],
                    aligned=box||p==props[0],contact=c.SupportMask!=0&&string.IsNullOrEmpty(c.RejectionReason),
                    fromSource=box?x+bounds.extents.x<-.004f:delta.magnitude<.038f,
                    bottom=bounds.min.y-deskFront.y,displacement=new Vector2(delta.x,delta.z).magnitude,
                    nearEdge=x-bounds.extents.x,farEdge=x+bounds.extents.x,
                    speed=p.Body.velocity.magnitude,tilt=Vector3.Angle(p.Root.transform.up,Vector3.up),
                    inCorridor=corridor,overGoal=over};
                if(Trial.Task==FunctionTask.Cylinder){
                    s.skinGapM=c.MinimumSkinDistanceM;
                    cylinderOwned=owner==hand;
                    cylinderTilt=s.tilt;
                    cylinderGap=RimClearance(p.Position.y-deskFront.y,p.Size.x*.5f,p.Size.y,p.Root.transform.up.y);
                }
                Trial.Transfer(now,s);
            }
        }
    }
}
