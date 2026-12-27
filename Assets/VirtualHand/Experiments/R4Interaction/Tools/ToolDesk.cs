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
        readonly JawControl jawControl=new JawControl();
        float gap;
        int lastLeft,lastRight,tracked;
        HandleGrip lastGrip;
        bool lifted;
        string lastReason;
        Vector3 relative,locked;
        Pair pair;
        SlipTrend trend;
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
            radius=PlateGeometry.Inner;
            goal=front+new Vector3(-.158f,0,.225f);
            var plate=new GameObject("装盘区").transform;
            plate.SetParent(root.transform,false);
            plate.position=goal;
            Color porcelain=new Color(.75f,.85f,.92f);
            var support=DeskProp.Part(plate,PrimitiveType.Cylinder,new Vector3(.15f,.005f,.15f),
                Vector3.up*.0025f,porcelain);
            baseY=front.y+.005f;
            for(int k=0;k<32;k++)
                DeskProp.Part(plate,PrimitiveType.Cube,new Vector3(.0145f,Rim,PlateGeometry.Wall),
                    Quaternion.Euler(0,k*11.25f,0)*new Vector3(0,Rim*.5f,radius+PlateGeometry.Wall*.5f),porcelain,k*11.25f);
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
            jawControl.Reset(); pair=new Pair{Gap=gap}; toolFresh=lifted=false;
            lastReason=null;
            trend=default;
            clamp.Reset();
        }

        void ToolEvent(string name,int id,string reason,bool valid=true,int side=0)
        {
            trace.ToolEvent(step,name,side==0?toolSide:side,id,toolId,valid,pair,clamped,reason);
        }
        partial void ToolStep()
        {
            if(!handle) return;
            toolSide=handle.Hand;
            int trackingSide=toolSide!=0 ? toolSide : lastGrip.Side;
            toolFresh=handle.Fresh && (trackingSide==0 || freshStep[trackingSide-1]==step);
            bool opening=toolSide!=0 && !host.contactDriver.ManualIntent[toolSide-1];
            bool authorized=clamp.ObserveInput(jawControl,step,handle.Grip,toolFresh,opening);
            if(handle.Grip.Valid && !opening && !authorized) toolFresh=false;
            // The callback runs before this tick's PhysX integration. Only consume
            // the most recently completed collision batch, once.
            bool hasBatch=jaws.TryTake(out leftTip,out rightTip);
            DeskProp target=null;
            pair=new Pair{
                HasTipBatch=hasBatch,
                Left=leftTip.Id,Right=rightTip.Id,LeftDot=leftTip.Dot,RightDot=rightTip.Dot,
                Distance=Vector3.Dot(rightTip.World-leftTip.World,handle.transform.forward),
                Gap=gap,Penetration=Mathf.Max(leftTip.Depth,rightTip.Depth),
                Grip=handle.Grip,Fresh=toolFresh,
                Pinching=jawControl.Pinching,HandleOpening=opening,Broken=clamped!=0 && !tether};
            foreach(var prop in props)
            {
                if(!prop.Spec.ToolTarget) continue;
                clamp.ObserveReservation(ref pair,prop.Spec.Id,prop.Bound);
                if(prop.Spec.Id==pair.Left) target=prop;
            }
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
            }
            if(pair.Left!=lastLeft || pair.Right!=lastRight)
            {
                ToolEvent("tip_contact",pair.Left==pair.Right?Mathf.Max(0,pair.Left):0,"change",pair.Left>=0 && pair.Right>=0);
                lastLeft=pair.Left; lastRight=pair.Right;
            }
            bool wasHeld=clamped!=0;
            clamp.Tick(pair,tool);
            if(clamp.AwaitingOpen) jawControl.Cancel();
            if(clamped!=0 && clamp.Target==0)
            {
                int old=clamped;
                Detach();
                bool opened=clamp.Released==old;
                ToolEvent(opened?"unclamp":"lost",old,clamp.Reason,opened,priorGrip.Side);
            }
            if(clamp.Target!=0 && clamped==0)
            {
                Attach(target,(leftTip.World+rightTip.World)*.5f);
                clamped=clamp.Target;
                locked=relative;
                lifted=false;
                ToolEvent("clamp",clamped,"opposed");
            }
            if(trend.Observe(step,Time.fixedDeltaTime,clamped,pair.Grip,wasHeld?pair.Slip:0))
                ToolEvent("slip_warning",clamped,"rising_slip");
            if(clamped!=0 && !lifted && target.Profile.colliders[0].bounds.min.y>front.y+Rim)
            {
                lifted=true;
                ToolEvent("tool_lift",clamped,"above_rim");
            }
            if(lastReason!=clamp.Reason)
            {
                if(clamp.Reason=="open" && handle.Hand!=0) ToolEvent("tool_open",0,"slider");
                else if(pair.Pinching && clamped==0 && clamp.Reason!="dwell")
                    ToolEvent("rejected",0,clamp.Reason,false);
                lastReason=clamp.Reason;
            }
            gap=tool.Travel(gap,jawControl.Drive,Time.fixedDeltaTime);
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
            jawControl.Reset();
            clamp.Reset();
            jaws.Clear();
            if(trace!=null) ToolEvent("reset",0,"reset");
            handle=null; jaws=null;
        }

        string TipText(int id) => !pair.HasTipBatch?"—":id<0?"冲突":id==0?"未匹配":$"#{id}";

        partial void ToolPanel()
        {
            if(!handle) return;
            int side=hand+1;
            string holder=toolSide==1?"左手":toolSide==2?"右手":"未持柄";
            Caption($"夹口 {gap*1000:F1} mm   ·   模拟捏合   ·   {holder}");
            bool enabled=jawControl.CanEdit(side) && host.contactDriver.ManualIntent[hand];
            if(!enabled) jawControl.EndGesture();
            var evt=Event.current;
            if(evt.type==EventType.MouseDown && evt.button==0 && enabled) jawControl.BeginGesture(side);
            GUI.enabled=enabled;
            float next=GUILayout.HorizontalSlider(jawControl.Demand,0,1);
            if(next!=jawControl.Demand) jawControl.TrySet(side,next);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("松夹留柄")) jawControl.TrySet(side,0);
            if(GUILayout.Button("合夹")) jawControl.TrySet(side,1);
            GUILayout.EndHorizontal();
            if(evt.rawType==EventType.MouseUp || evt.rawType==EventType.Ignore) jawControl.EndGesture();
            GUI.enabled=true;
            if(enabled)
                GUILayout.Label(jawControl.Pinching?$"合夹中  ·  拖至 {JawControl.ReleaseAt*100:F0}% 或更低松夹":
                    $"拖过 {JawControl.CloseAbove*100:F0}% 合夹");
            else
                GUILayout.Label(toolSide==0?"握住夹柄后可操作夹口":
                    side!=toolSide?$"切回{holder}操作夹口":"等待持柄稳定");
            GUILayout.Label($"夹头 A  {TipText(pair.Left)}      夹头 B  {TipText(pair.Right)}");
            string target=clamped>0?$"#{clamped}":"无";
            GUILayout.Label($"夹持  {target}    {Describe(clamp.Reason)}");
            if(trend.Warning) GUILayout.Label($"滑移预警  ·  当前偏移 {pair.Slip*1000:F2} mm");
            var center=handle.transform.TransformPoint(-tool.Reach,tool.OffsetY,0);
            foreach(var p in props)
                if(p.Spec.ToolTarget)
                    GUILayout.Label($"#{p.Spec.Id} 至夹心偏移 mm  "+((p.Body.position-center)*1000).ToString("F1"));
            foreach(var p in props)
                if(p.Spec.Id==clamped || p.State.AwaitingRest)
                {
                    string phase=p.Route.CanSettle?"等待盘内放稳":p.Route.Eligible?"已越沿，可松夹":
                        p.Route.OutsideStep.HasValue?"保持高度，移入盘内":"移到盘外，底面抬过盘沿";
                    GUILayout.Label($"#{p.Spec.Id}  ·  {phase}");
                }
            GUILayout.Label("盘心 − 夹心 mm   "+((goal-center)*1000).ToString("F1"));
        }
    }
}
