using System;
using System.Collections.Generic;
using GooseCove.Workshop;

// The linked project contact types only read vector fields and check finiteness.
// No kinematics, contact policy or grasp logic is replaced by this data carrier.
namespace UnityEngine
{
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float x,float y,float z) { this.x=x; this.y=y; this.z=z; }
    }
}

static class WorkshopChecks
{
    static void Check(bool ok,string reason) { if(!ok) throw new Exception(reason); }
    static void Exceptions()
    {
        foreach (int sender in new[]{0,1})
        foreach (bool unstable in new[]{true,false})
        {
            var c=new WorkshopCore();
            c.Reset(Bench.Free,false);
            var actions=new List<string>();
            c.Changed += (e,id,h)=>actions.Add(e);
            var p=c.Parts[0];
            var d=new WorkshopDemo(Bench.Free,false);
            d.Grasp(sender,p.Center,p.Radius);
            d.Set(1-sender,WorkshopDemo.Pinch(p.Center,p.Radius));
            d.Sample(unstable?2:1);
            if (unstable) d.Move(1-sender,p.Center,p.Radius,true);
            else d.Move(sender,p.Center,p.Radius,true);
            foreach (var f in d.Frames) c.Observe(1,f.step,f.time,f.left,f.right);
            Check(actions.Contains(unstable?"receiver_unstable":"owner_released_early"),"handover rejection "+unstable+" "+string.Join(",",actions));
            Check(c.Handovers==0,"no phantom handover");
            c.Reset(Bench.Free,true);
            Check(c.Parts[0].Owner==-1 && !c.Observe(1,1,.1,default,default),"stale generation");
        }
        for(int id=0;id<3;id++)
        {
            var c=new WorkshopCore();
            c.Reset(Bench.Free,false);
            var p=c.Parts[id];
            var contact=WorkshopDemo.Pinch(p.Center,p.Radius);
            var one=contact;
            one.thumb.x=one.index.x;
            c.Observe(1,1,.01,one,default);
            c.Observe(1,2,.02,one,default);
            Check(c.Grabs==0,"same side");
            c.Observe(1,3,.03,contact,default);
            Check(!c.Observe(1,3,.03,contact,default) && c.Grabs==0,"duplicate");
            c.Observe(1,4,.04,contact,default);
            Check(p.Owner==0,"shape contact");
            Check(!c.Observe(1,6,.10,contact,default) && p.Owner==-1 && c.Places==0,"interruption");
            c.Observe(1,7,.11,contact,default);
            c.Observe(1,8,.12,contact,default);
            c.Observe(1,9,.13,default,default);
            Check(c.Places==0 && p.Owner==-1 && c.Grabs==2,"loss");
        }
        {
            var c=new WorkshopCore();
            c.Reset(Bench.Peg,false);
            var p=c.Parts[WorkshopCore.Handle];
            var b=c.Parts[WorkshopCore.Base];
            var d=new WorkshopDemo(Bench.Peg,false);
            d.Grasp(0,b.Center,b.Radius);
            d.Grasp(1,p.Center,p.Radius);
            d.Move(1,p.Center,p.Radius,true);
            d.Move(0,b.Center,b.Radius,true);
            d.Grasp(1,b.Center,b.Radius);
            d.Grasp(0,p.Center,p.Radius);
            d.Slide(0,p.Center,p.Center-Point.Up*.036f,p.Radius);
            foreach (var f in d.Frames) c.Observe(1,f.step,f.time,f.left,f.right);
            Check(c.Tool.Done && p.Owner==0 && b.Owner==1 && c.Handovers==0,"exchange base role");
        }
        var lid=new ToolMotion(Bench.Lid,ToolSetup.Preset(Bench.Lid,false));
        Check(lid.Step(default,30,false,true,false)=="base_required","free lid");
        Check(lid.Step(Point.Up*.025f,0,false,true,true)=="lift_locked" && !lid.Done,"locked lid");
        foreach (bool alternate in new[]{false,true})
        {
            var c=new WorkshopCore();
            c.Reset(Bench.Lid,alternate);
            foreach (var f in WorkshopDemo.Build(Bench.Lid,alternate))
            {
                f.left.degrees=f.right.degrees;
                c.Observe(1,f.step,f.time,f.left,f.right);
            }
            Check(!c.Tool.Done && !c.Tool.Unlocked && c.Tool.RelativeDegrees==0,"whole bottle");
        }
        foreach (Bench task in new[]{Bench.Door,Bench.Dial,Bench.Drawer})
        {
            var t=new ToolMotion(task,ToolSetup.Preset(task,true));
            Check(t.Step(Point.Front*.002f,-1,false,true,false)=="reverse","reverse");
            float before=t.Value;
            Check(t.Step(default,0,true,false,false)=="grasp_required","button");
            Check(t.Value==before && !t.Done,"negative action");
        }
        var rail=new ToolMotion(Bench.Drawer,ToolSetup.Preset(Bench.Drawer,false));
        for(int i=0;i<2;i++) rail.Step(Point.Front*-.04f,0,false,true,false);
        Check(rail.Step(Point.Front*-.04f,0,false,true,false)=="over_limit" && !rail.Done,"limit");
        var peg=new ToolMotion(Bench.Peg,ToolSetup.Preset(Bench.Peg,true));
        Check(peg.Step(Point.Up*.01f,0,false,true,true)=="off_axis" && !peg.Done,"peg lateral");
        peg.Release();
        Check(peg.Step(default,12,false,true,true)=="peg_angle" && !peg.Done,"peg angle");
        // Held-out horizontal orientation and wider support.
        var unseen=new ToolMotion(Bench.Peg,new ToolSetup {axis=ToolAxis.X,direction=1,travel=.038f,radius=.031f});
        unseen.Step(Point.Right*.02f,0,false,true,true);
        Check(unseen.Step(Point.Right*.018f,0,false,true,true)=="target","unseen geometry");
        var order=new DrawerOrder();
        Check(order.Place(0,0,true,true)=="not_available" && order.Rail(false)=="drawer_open","open");
        Check(order.Rail(true)=="missing_items","incomplete");
        Check(order.Place(0,1,true,true)=="wrong_place","misplacement");
        order.Place(0,0,true,false);
        order.Interrupt();
        Check(order.Place(0,0,true,true)=="wrong_place","stale classification");
        foreach(int id in new[]{2,0,1})
        {
            Check(order.Place(id,id,true,false)=="classified","classify");
            Check(order.Place(id,id,true,true)=="put_back","placement");
            Check(order.Place(id,id,true,true)=="not_available","no duplicate");
            order.Interrupt();
        }
        Check(order.Rail(true)=="finished" && order.Rail(true)==null,"resume and close");
    }

    static void Interlocks()
    {
        foreach(ToolAxis axis in Enum.GetValues(typeof(ToolAxis)))
        foreach(bool swap in new[]{false,true})
        foreach(bool pair in new[]{false,true})
        {
            var study=new InterlockStudy(axis,swap,pair);
            var line=axis==ToolAxis.X ? Point.Right : axis==ToolAxis.Y ? Point.Up : Point.Front;
            int first=swap?1:0;
            if(pair) Check(study.Move(first,0,0,line*.03f)=="anchor","requires anchor");
            Check(study.Move(1-first,0,1,line*.03f)=="interlocked","blocked");
            Check(study.Move(first,1,0,line*-.03f)=="reverse","wrong direction");
            Check(study.Move(first,1,0,line*.03f)=="moved","step");
            Check(study.Move(1-first,0,1,line*.03f)=="apart","open");
            Check(study.Move(first,1,0,line*-.03f)=="interlocked","wrong order");
            study.Move(1-first,1,0,line*-.03f);
            Check(study.Move(first,0,1,line*-.03f)=="assembled" && study.Assembled,"closed");
        }
    }

    static void Main(string[] args)
    {
        foreach (Bench task in Enum.GetValues(typeof(Bench)))
        foreach (bool alternate in new[]{false,true})
        foreach (bool swap in new[]{false,true})
        {
            var scene = new WorkshopCore();
            scene.Reset(task,alternate);
            var events = new List<string>();
            scene.Changed += (e,id,h) => events.Add($"{scene.Step}/{h}/{id}/{e}");
            foreach (var f in WorkshopDemo.Build(task,alternate,swap))
                Check(scene.Observe(1,f.step,f.time,f.left,f.right),"frame");
            if (args.Length!=0) Console.WriteLine($"{task} {alternate} {swap}: {string.Join(" ",events)}");
            Check(task==Bench.Free ? scene.Handovers==1 && scene.Places==1 && scene.Pushes==1 && scene.Grabs==1 :
                task==Bench.Sort ? scene.Order.Complete && scene.Places==3 :
                scene.Tool.Done && (task!=Bench.Press || scene.Grabs==0), "failed "+task);
        }
        Exceptions();
        Console.WriteLine("32 scene traces and negative checks passed");
        Interlocks();
        Console.WriteLine("12 isolated puzzle variants passed");
    }
}
