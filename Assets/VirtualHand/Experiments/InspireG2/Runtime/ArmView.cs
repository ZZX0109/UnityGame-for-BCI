using UnityEngine;
using static Neuralife.G2.FK;

namespace Neuralife.G2
{
    public sealed partial class BenchView
    {
        Transform robot,plate,aimFrame,landmark,hit;
        readonly Transform[] links=new Transform[7],axes=new Transform[7],proxies=new Transform[7];
        DexArm visual;
        public bool meshes,showAxes,showProxies;
        public int cameraMode;

        void BuildArm()
        {
            visual=new DexArm();
            robot=Node(block.parent,"Tienkung DEX");
            var silver=Paint(new Color(.65f,.76f,.82f));
            var navy=Paint(new Color(.16f,.26f,.38f));
            var guide=Paint(new Color(.04f,.88f,.77f,.32f));
            var copper=Paint(new Color(1,.52f,.13f));
            using var reader=OpenGeometry("ArmGeometry",29664188,"52EDF57273779AAF87500CE4AD2D8D2D115E70F5827BC7E155CF090887057F5B");
            meshes=reader!=null;
            if(meshes)BuildStand(navy);
            for(int i=0;i<links.Length;i++)
            {
                var link=links[i]=Node(robot,visual.model.joints[i].link);
                if(meshes)
                {
                    link.gameObject.AddComponent<MeshFilter>().sharedMesh=Read(reader);
                    link.gameObject.AddComponent<MeshRenderer>().sharedMaterial=i%2==0?silver:navy;
                }
                axes[i]=Shape(PrimitiveType.Cylinder,robot,copper,1);
                proxies[i]=Shape(PrimitiveType.Capsule,robot,guide,1);
            }
            Debug.Log("[G2] DEX arm mesh="+meshes+" hand mesh="+detailed);
            plate=Shape(PrimitiveType.Cube,robot,Paint(new Color(.93f,.2f,.08f,.7f)),1);
            plate.localPosition=World(ArmClearance.Plate);
            plate.localScale=2*new Vector3(ArmClearance.Half.y,ArmClearance.Half.z,ArmClearance.Half.x);
            hit=Shape(PrimitiveType.Sphere,robot,copper,.023f);
            aimFrame=Node(robot,"Desired TCP");
            var colours=new[]{Color.red,Color.green,Color.cyan};
            for(int i=0;i<3;i++)
            {
                var rod=Shape(PrimitiveType.Cylinder,aimFrame,Paint(colours[i]),1);
                var axis=World(i==0?Vector3.right:i==1?Vector3.up:Vector3.forward);
                rod.localRotation=Quaternion.FromToRotation(Vector3.up,axis);
                rod.localPosition=axis*.018f;rod.localScale=new Vector3(.002f,.018f,.002f);
            }
            landmark=Shape(PrimitiveType.Cylinder,robot,guide,1);
        }
        void BuildStand(Material navy)
        {
            // Neutral fixture indicates the fixed waist frame. It has no drive.
            var shoulder=visual.root.position+ArmModel.Vec(visual.model.joints[0].p);
            var anchor=Shape(PrimitiveType.Cube,robot,navy,1);
            anchor.name="Fixed shoulder stand (illustration)";
            anchor.localPosition=World(new Vector3(shoulder.x,shoulder.y+.081f,shoulder.z*.5f));
            anchor.localScale=new Vector3(.055f,shoulder.z,.062f);
            var bridge=Shape(PrimitiveType.Cylinder,robot,navy,1);
            bridge.localPosition=World(shoulder+Vector3.up*.044f);
            bridge.localRotation=Quaternion.FromToRotation(Vector3.up,Vector3.right);
            bridge.localScale=new Vector3(.067f,.044f,.067f);
            var foot=Shape(PrimitiveType.Cube,robot,navy,1);
            foot.localPosition=World(new Vector3(shoulder.x,shoulder.y+.081f,0));
            foot.localScale=new Vector3(.122f,.017f,.145f);
        }
        public void DisplayStudio(float[] q,Setup s,ArmState state)
        {
            fk.Set(q);
            DrawArm(s,state,true);
            var palm=s.arm?visual.palm:new Pose(Vector3.zero,Quaternion.identity);
            foreach(var g in new[]{block,foam,probe,table,shadow,landing})g.gameObject.SetActive(false);
            foreach(var g in dots)g.gameObject.SetActive(false);
            for(int i=0;i<32;i++)
            {
                goal[i].gameObject.SetActive(false);
                actual[i].SetLocalPositionAndRotation(World(palm.position+palm.rotation*fk.p[i]),World(palm.rotation*fk.r[i]));
            }
        }
        void DrawArm(Setup s,SolidFrame f,bool overlay)
        {
            DrawArm(s,f?.arm,overlay);
            if(!s.arm||f?.arm==null)return;
            var centre=AdaptiveGrip.Center(s);
            var focus=cameraMode==0?new Vector3(-.24f,.018f,.236f):
                cameraMode==1?Vector3.Lerp(f.wrist,f.wrist+f.wristQ*centre,.48f):f.wrist+f.wristQ*centre;
            stageFocus=World(focus)-Focus;
        }
        void DrawArm(Setup s,ArmState state,bool overlay)
        {
            if(!s.arm||state==null){if(robot)robot.gameObject.SetActive(false);return;}
            if(!robot)BuildArm();
            robot.gameObject.SetActive(true);
            visual.FK(state.actual);
            for(int i=0;i<7;i++)
            {
                var p=visual.links[i].position;
                links[i].SetLocalPositionAndRotation(World(p),World(visual.links[i].rotation));
                var delta=World(ArmClearance.End(visual,i)-p);
                axes[i].gameObject.SetActive(showAxes);
                axes[i].SetLocalPositionAndRotation(World(p),Quaternion.FromToRotation(Vector3.up,World(visual.axes[i])));
                axes[i].localScale=new Vector3(.0035f,.071f,.0035f);
                proxies[i].gameObject.SetActive(showProxies);
                proxies[i].SetLocalPositionAndRotation(World(p)+delta*.5f,Quaternion.FromToRotation(Vector3.up,delta));
                float d=2*ArmClearance.Radius[i];
                proxies[i].localScale=new Vector3(d,(delta.magnitude+d)*.5f,d);
            }
            plate.gameObject.SetActive(s.armPlate);
            hit.gameObject.SetActive(state.distance<=0);hit.localPosition=World(state.closest);
            var centre=AdaptiveGrip.Center(s);
            aimFrame.gameObject.SetActive(overlay);
            aimFrame.SetLocalPositionAndRotation(World(state.goal+state.rotation*centre),World(state.rotation));
            var target=AdaptiveGrip.Position(s)+new Vector3(.036f,.089f,0);
            landmark.localPosition=World(new Vector3(target.x,target.y,.0008f));
            landmark.localScale=new Vector3(.058f,.0004f,.058f);
        }
    }
}
