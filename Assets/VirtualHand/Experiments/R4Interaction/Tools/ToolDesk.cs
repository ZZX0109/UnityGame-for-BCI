using UnityEngine;

namespace Neuralife.R4Interaction
{
    public sealed partial class InteractionLab
    {
        readonly Clamp clamp=new Clamp();
        DeskProp handle;
        JawContacts jaws;
        ToolSpec tool;
        ConfigurableJoint tether;
        float gap,demand;
        int lastLeft,lastRight,tracked;
        HandleGrip lastGrip;
        bool lifted;
        string lastReason;
        Vector3 relative,locked;
        Pair pair;
        JawContacts.Patch leftTip,rightTip;

        partial void Configure()
        {
            layouts=new[]{"双杯","6 件","12 件","餐夹","镊子"};
        }
        partial void BuildTools()
        {
            bool fineTool=layout==4;
            tool=new ToolSpec(fineTool);
            toolId=fineTool?302:301;
            radius=.071f;
            goal=front+new Vector3(-.158f,0,.225f);
            var plate=new GameObject("装盘区").transform;
            plate.SetParent(root.transform,false);
            plate.position=goal;
            Color porcelain=new Color(.75f,.85f,.92f);
            var support=DeskProp.Part(plate,PrimitiveType.Cylinder,new Vector3(.15f,.005f,.15f),
                Vector3.up*.0025f,porcelain);
            baseY=front.y+.005f;
            for(int k=0;k<32;k++)
                DeskProp.Part(plate,PrimitiveType.Cube,new Vector3(.0145f,Rim,.004f),
                    Quaternion.Euler(0,k*11.25f,0)*new Vector3(0,Rim*.5f,.073f),porcelain,k*11.25f);
            handle=DeskProp.Make(new Item(toolId,Form.Handle,.150f,.125f),root.transform,front,host.DeskTable);
            jaws=handle.gameObject.AddComponent<JawContacts>();
            jaws.Build(tool);
            handle.Profile.colliders=handle.GetComponentsInChildren<Collider>();
            props.Add(handle);
            var random=new System.Random(seed);
            for(int i=0;i<2;i++)
                props.Add(DeskProp.Make(new Item(310+i,fineTool?Form.Eraser:Form.Fruit,
                    -.028f+i*.071f,.241f+random.Next(-4,5)*.001f,fineTool),root.transform,front,support));
            gap=tool.Max;
            lastLeft=lastRight=tracked=0;
            lastGrip=default;
            demand=0; pair=new Pair{Gap=gap}; toolFresh=lifted=false;
            lastReason=null;
            clamp.Reset();
        }

        string Details(string reason)
        {
            return Trace.Fields("left_tip",pair.Left,"right_tip",pair.Right,"gap_mm",pair.Gap*1000,
                "handle_owner",handle.Hand,"clamp_owner",clamped,"reason",reason,
                "slip_m",pair.Left>0 && pair.Left==pair.Right?(float?)pair.Slip:null);
        }
        void ToolEvent(string name,int id,string reason,bool valid=true,int side=0)
        {
            trace.Event(step,"T",name,side==0?toolSide:side,id,toolId,valid,Details(reason));
        }
        partial void ToolStep()
        {
            if(!handle) return;
            if(handle.Hand!=0) toolSide=handle.Hand;
            toolFresh=handle.Fresh && toolSide!=0 && freshStep[toolSide-1]==step;
            // The callback runs before this tick's PhysX integration. Only consume
            // the most recently completed collision batch, once.
            leftTip=jaws.Current?jaws.Tips[0]:default;
            rightTip=jaws.Current?jaws.Tips[1]:default;
            jaws.Clear();
            DeskProp target=null;
            if(leftTip.Id>0)
                foreach(var prop in props)
                    if(prop.Spec.Id==leftTip.Id) { target=prop; break; }
            pair=new Pair{
                Left=leftTip.Id,Right=rightTip.Id,LeftDot=leftTip.Dot,RightDot=rightTip.Dot,
                Distance=Vector3.Dot(rightTip.World-leftTip.World,handle.transform.forward),
                Gap=gap,Penetration=Mathf.Max(leftTip.Depth,rightTip.Depth),
                Grip=handle.Grip,Fresh=toolFresh,Reserved=target && target.Bound,
                Pinching=demand>.96f,Broken=clamped!=0 && !tether};
            if(target)
            {
                var local=handle.transform.InverseTransformPoint(target.Body.position);
                pair.Slip=clamped!=0?Vector3.Distance(locked,local):
                    tracked==leftTip.Id?Vector3.Distance(relative,local):0;
                relative=local;
            }
            tracked=leftTip.Id;
            var priorGrip=lastGrip;
            if(!lastGrip.Matches(pair.Grip))
            {
                if(lastGrip.Valid) ToolEvent("tool_release",0,"release",true,lastGrip.Side);
                if(pair.Grip.Valid) ToolEvent("tool_grab",0,"grip");
                lastGrip=pair.Grip;
                demand=0;
                pair.Pinching=false;
            }
            if(pair.Left!=lastLeft || pair.Right!=lastRight)
            {
                ToolEvent("tip_contact",pair.Left==pair.Right?Mathf.Max(0,pair.Left):0,"change",pair.Left>=0 && pair.Right>=0);
                lastLeft=pair.Left; lastRight=pair.Right;
            }
            clamp.Tick(pair,tool);
            if(clamped!=0 && clamp.Target==0)
            {
                int old=clamped;
                Detach();
                bool opened=clamp.Released==old;
                ToolEvent(opened?"unclamp":"lost",old,clamp.Reason,opened,priorGrip.Side);
                if(!opened) demand=0;
            }
            if(clamp.Target!=0 && clamped==0)
            {
                Attach(target,(leftTip.World+rightTip.World)*.5f);
                clamped=clamp.Target;
                locked=relative;
                lifted=false;
                ToolEvent("clamp",clamped,"opposed");
            }
            if(clamped!=0 && !lifted && target.Profile.colliders[0].bounds.min.y>front.y+Rim)
            {
                lifted=true;
                ToolEvent("tool_lift",clamped,"above_rim");
            }
            if(!toolFresh || handle.Hand==0) demand=0;
            if(lastReason!=clamp.Reason)
            {
                if(clamp.Reason=="open" && handle.Hand!=0) ToolEvent("tool_open",0,"slider");
                else if(pair.Pinching && clamped==0 && clamp.Reason!="dwell")
                    ToolEvent("rejected",0,clamp.Reason,false);
                lastReason=clamp.Reason;
            }
            gap=tool.Travel(gap,demand,Time.fixedDeltaTime);
            jaws.SetGap(gap);
        }

        void Attach(DeskProp target,Vector3 midpoint)
        {
            tether=handle.gameObject.AddComponent<ConfigurableJoint>();
            tether.autoConfigureConnectedAnchor=false;
            tether.connectedBody=target.Body;
            tether.anchor=handle.transform.InverseTransformPoint(midpoint);
            tether.connectedAnchor=target.transform.InverseTransformPoint(midpoint);
            tether.enableCollision=true;
            var drive=new JointDrive{positionSpring=1800,positionDamper=9,maximumForce=1.6f};
            tether.xDrive=tether.yDrive=tether.zDrive=drive;
            tether.breakForce=2.5f;
            tether.breakTorque=.08f;
        }
        void Detach()
        {
            clamped=0;
            if(!tether) return;
            tether.xDrive=tether.yDrive=tether.zDrive=default;
            tether.connectedBody=null;
            Destroy(tether);
            tether=null;
        }
        partial void StopTools()
        {
            if(!handle) return;
            Detach();
            demand=0;
            clamp.Reset();
            jaws.Clear();
            if(trace!=null) ToolEvent("reset",0,"reset");
            handle=null; jaws=null;
        }

        partial void ToolPanel()
        {
            if(!handle) return;
            Caption($"夹口 {gap*1000:F1} mm   ·   模拟捏合");
            GUI.enabled=handle.Hand!=0 && toolFresh;
            demand=GUILayout.HorizontalSlider(demand,0,1);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("松夹留柄")) demand=0;
            if(GUILayout.Button("合夹")) demand=1;
            GUILayout.EndHorizontal();
            GUI.enabled=true;
            GUILayout.Label($"夹头 {pair.Left} / {pair.Right}   夹持 {clamped}   {clamp.Reason}");
            var center=handle.transform.TransformPoint(-tool.Reach,tool.OffsetY,0);
            foreach(var p in props)
                if(p.Spec.ToolTarget)
                    GUILayout.Label($"#{p.Spec.Id} 至夹心偏移 mm  "+((p.Body.position-center)*1000).ToString("F1"));
            GUILayout.Label("盘心 − 夹心 mm   "+((goal-center)*1000).ToString("F1"));
        }
    }
}
