using System;
using System.Collections.Generic;

namespace GooseCove.Workshop
{
    // Deterministic pad trajectories. Used by the local demonstration and the offline tests.
    public sealed class WorkshopDemo
    {
        public readonly List<WorkshopFrame> Frames = new List<WorkshopFrame>();
        readonly Pads[] hands = new Pads[2];
        readonly Bench task;
        int receiver = -1;
        readonly bool alternate;
        readonly ToolSetup setup;

        public WorkshopDemo(Bench task, bool alternate)
        {
            this.task = task;
            this.alternate = alternate;
            setup = ToolSetup.Preset(task,alternate);
        }

        public static Pads Pinch(Point center, float radius, bool open=false, float angle=0)
        {
            Point span = Point.Right*(radius + .008f + (open ? .009f : 0));
            return new Pads { valid=true, thumb=center-span,index=center+span,
                thumbRadius=.008f, indexRadius=.008f, degrees=angle };
        }

        public void Set(int hand, Pads value)
        {
            // The receiver approaches along a different axis, avoiding two
            // virtual hands occupying exactly the same contact points.
            if (hand == receiver && value.valid)
            {
                Point center = value.Center;
                Point axis = Point.Front * (value.Spread*.5f);
                value.thumb = center-axis;
                value.index = center+axis;
            }
            hands[hand]=value;
        }
        public void Sample(int count=1)
        {
            for (int i=0;i<count;i++)
                Frames.Add(new WorkshopFrame { task=task, alternate=alternate, setup=setup, source="synthetic",
                    generation=1, step=Frames.Count+1, time=(Frames.Count+1)*.02, left=hands[0], right=hands[1] });
        }

        public void Grasp(int hand, Point p, float radius)
        {
            Set(hand,default);
            Sample();
            Set(hand,Pinch(p,radius,true));
            Sample();
            Set(hand,Pinch(p,radius));
            Sample(2);
        }

        public void Move(int hand, Point p, float radius, bool open=false, float angle=0)
        {
            Set(hand,Pinch(p,radius,open,angle));
            Sample();
        }

        public void Slide(int hand, Point a, Point b, float r)
        {
            int n = Math.Max(1,(int)Math.Ceiling((a-b).Length/.015f));
            for (int i=1;i<=n;i++) Move(hand,a+(b-a)*(i/(float)n),r);
        }

        public static List<WorkshopFrame> Build(Bench task, bool alternate, bool swap=false)
        {
            var d=new WorkshopDemo(task,alternate);
            var scene = new WorkshopCore();
            scene.Reset(task,alternate);
            Part handle = scene.Parts[WorkshopCore.Handle], anchor=scene.Parts[WorkshopCore.Base];
            Point start=handle.Center;
            float radius=handle.Radius;
            int hand=swap ? 0 : 1;
            var s=d.setup;
            if (task==Bench.Free)
            {
                Part p=scene.Parts[0];
                Point at=p.Center;
                var index=Pinch(at-Point.Right*(2*p.Radius+.019f),p.Radius);
                d.Set(hand,index);
                d.Sample();
                index.thumb.x+=.004f; index.index.x+=.004f;
                d.Set(hand,index);
                d.Sample();
                at+=Point.Right*.004f;
                d.Grasp(hand,at,p.Radius);
                Point end=at+new Point(.04f,.07f,0);
                d.Slide(hand,at,end,p.Radius);
                d.receiver=1-hand;
                d.Grasp(1-hand,end,p.Radius);
                d.Move(hand,end,p.Radius,true);
                d.Set(hand,default);
                d.Slide(1-hand,end,end-Point.Up*.07f,p.Radius);
                d.Move(1-hand,end-Point.Up*.07f,p.Radius,true);
            }
            else if (task==Bench.Press)
            {
                var pad=Pinch(start+Point.Up*(radius+.011f),radius);
                pad.index.x=start.x;
                pad.thumb.x=start.x+.1f;
                d.Set(hand,pad);
                d.Sample();
                pad.index.y-=.006f;
                d.Set(hand,pad);
                d.Sample();
            }
            else
            {
                if (anchor.Visible) d.Grasp(1-hand,anchor.Center,anchor.Radius);
                d.Grasp(hand,start,radius);
                if (task==Bench.Door)
                {
                    for (int i=1;i<=16;i++)
                    {
                        float a=(s.start+(s.travel-s.start)*i/16)*(float)Math.PI/180;
                        d.Move(hand,handle.Rest+new Point(((float)Math.Cos(a)-1)*.10f,0,-.10f*(float)Math.Sin(a)),radius);
                    }
                }
                else if (task==Bench.Lid || task==Bench.Dial)
                {
                    for (int i=1;i<=6;i++) d.Move(hand,start,radius,false,(s.travel-s.start)*i/6);
                    if (task==Bench.Lid)
                        for (int i=1;i<=3;i++) d.Move(hand,start+Point.Up*(.01f*i),radius,false,s.travel);
                }
                else
                {
                    Point end=start+s.Axis*(s.travel-s.start);
                    d.Slide(hand,start,end,radius);
                    d.Move(hand,end,radius,true);
                    if (task==Bench.Sort)
                    {
                        for (int i=0;i<3;i++)
                        {
                            int id=alternate ? 2-i : i;
                            hand=1-hand;
                            Part part=scene.Parts[id];
                            Point from=part.Center-Point.Front*s.travel, to=scene.Pockets[id]+Point.Up*part.Radius;
                            var lift=Point.Up*.04f;
                            d.Grasp(hand,from,part.Radius);
                            d.Slide(hand,from,from+lift,part.Radius);
                            d.Slide(hand,from+lift,to+lift,part.Radius);
                            d.Slide(hand,to+lift,to,part.Radius);
                            d.Move(hand,to,part.Radius,true);
                        }
                        d.Grasp(hand,end,radius);
                        d.Slide(hand,end,start,radius);
                    }
                }
            }
            return d.Frames;
        }
    }
}
