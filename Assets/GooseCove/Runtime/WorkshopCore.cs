using System;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;

namespace GooseCove.Workshop
{
    [Serializable]
    public struct Pads
    {
        public bool valid;
        public Point thumb, index;
        public float thumbRadius, indexRadius, degrees;
        public Point Center => (thumb + index) * .5f;
        public float Spread => (thumb-index).Length;
        public bool Usable => valid && thumb.Valid && index.Valid && Math.Abs(degrees) <= 360 &&
            thumbRadius >= .002f && thumbRadius <= .03f && indexRadius >= .002f && indexRadius <= .03f;
    }

    [Serializable]
    public sealed class WorkshopFrame
    {
        public string schema = "free-hand/1", source;
        public Bench task;
        public bool alternate;
        public int generation, step;
        public double time;
        public Pads left, right;
        public ToolSetup setup;
        public bool interrupted;
        public string actions;
        public int operatorHand, baseHand;
        public float value, relativeDegrees, axialM, lateralM;
    }

    public enum Solid { Ball, Box, Cylinder }

    public sealed class Part
    {
        public Solid Shape;
        public Point Center, Rest;
        public float Radius;
        public bool Visible, Lifted;
        public int Owner = -1;

        public float Gap(Point p, float pad, out Point normal)
        {
            Point v = p - Center;
            if (Shape == Solid.Ball)
            {
                normal = v.Unit;
                return v.Length - Radius - pad;
            }
            float vertical = Math.Abs(v.y) - Radius;
            float horizontal;
            Point outward;
            if (Shape == Solid.Cylinder)
            {
                horizontal = v.Planar.Length - Radius;
                outward = v.Planar.Unit;
            }
            else
            {
                float x = Math.Abs(v.x) - Radius, z = Math.Abs(v.z) - Radius;
                var excess = new Point(Math.Max(0,x) * Math.Sign(v.x), 0, Math.Max(0,z) * Math.Sign(v.z));
                horizontal = excess.Length + Math.Min(0, Math.Max(x,z));
                outward = excess.Length > 0 ? excess.Unit :
                    x > z ? Point.Right * Math.Sign(v.x) : Point.Front * Math.Sign(v.z);
            }
            var up = Point.Up * Math.Sign(v.y);
            var edge = outward * Math.Max(0,horizontal) + up * Math.Max(0,vertical);
            normal = edge.Length > 0 ? edge.Unit : horizontal > vertical ? outward : up;
            return edge.Length + Math.Min(0,Math.Max(horizontal,vertical)) - pad;
        }
    }

    // The real project contact state machine and handover coordinator run in both
    // the Unity scene and offline replay. No ownership is granted by UI events.
    public sealed class WorkshopCore
    {
        public const int Handle = 3, Base = 4;
        public readonly Part[] Parts = { new Part(), new Part(), new Part(), new Part(), new Part() };
        public readonly Point[] Pockets = { new Point(-.16f,0,-.11f), new Point(0,0,-.11f), new Point(.16f,0,-.11f) };
        public ToolMotion Tool { get; private set; }
        public DrawerOrder Order { get; private set; }
        public Bench Task => Tool.Task;
        public int Generation { get; private set; }
        public int Step { get; private set; }
        public int Handovers { get; private set; }
        public int Grabs { get; private set; }
        public int Places { get; private set; }
        public int Pushes { get; private set; }
        public bool Alternate { get; private set; }
        public event Action<string,int,int> Changed;
        FingerContactStateMachine contacts;
        BimanualGraspCoordinator coordinator;
        readonly Pads[] last = new Pads[2], hands = new Pads[2];
        readonly int[] previous = new int[5], selected = new int[2];
        readonly int[] pending = {-1,-1};
        readonly float[] initialSpan = new float[5];
        readonly Point[] deltas = new Point[2];
        readonly bool[] opening = new bool[2];
        double previousTime = -1;
        float fall;
        bool requireRelease;

        public void Reset(Bench task, bool alternate, ToolSetup settings = null)
        {
            if ((uint)task > (uint)Bench.Sort) throw new ArgumentOutOfRangeException(nameof(task));
            Tool = new ToolMotion(task, settings ?? ToolSetup.Preset(task,alternate));
            Alternate = alternate;
            Generation++;
            Order = new DrawerOrder();
            Step = Handovers = Grabs = Places = Pushes = 0;
            previousTime = -1;
            for (int i=0; i<3; i++)
            {
                int pos = alternate ? 2-i : i;
                float r = i == 0 ? .025f : .023f;
                Point home = new Point((pos-1)*.135f,r,task == Bench.Sort ? .13f : (pos == 1 ? .04f : 0));
                Parts[i] = new Part { Shape = (Solid)i, Center = home, Rest = home, Radius = r,
                    Visible = task == Bench.Free };
            }
            var handle = new Point(task == Bench.Lid || task == Bench.Peg ? .060f : 0,
                task == Bench.Sort ? .047f : .115f, task == Bench.Sort ? .055f : .02f);
            Parts[Handle] = new Part { Center=handle, Rest=handle, Shape=Solid.Ball,
                Radius=Tool.Setup.radius, Visible=task != Bench.Free };
            var anchor = new Point(-.095f,.095f,.02f);
            Parts[Base] = new Part { Center=anchor, Rest=anchor, Shape=Solid.Cylinder, Radius=.025f,
                Visible=task == Bench.Lid || task == Bench.Peg };
            PositionHandle();
            Unbind();
            Emit("reset",-1,-1);
        }

        void Emit(string outcome, int id, int hand)
        {
            if (outcome != null) Changed?.Invoke(outcome,id,hand);
        }

        void Unbind()
        {
            contacts = new FingerContactStateMachine(.0008f,.0025f,2,1);
            coordinator = new BimanualGraspCoordinator();
            pending[0] = pending[1] = -1;
            Array.Clear(last,0,2);
            requireRelease = false;
            foreach (var part in Parts)
            {
                if (part.Owner >= 0 && Task == Bench.Sort) part.Center = part.Rest;
                part.Owner = -1;
                part.Lifted = false;
            }
            Order.Interrupt();
            Tool.Release();
            PositionHandle();
        }

        public void Interrupt()
        {
            Unbind();
            previousTime = -1;
            Emit("interrupted",-1,-1);
        }

        public bool Observe(int generation, int step, double time, Pads left, Pads right)
        {
            if (generation != Generation || step <= Step) return false;
            if (!(time >= 0 && time < double.MaxValue) ||
                (previousTime >= 0 && (time <= previousTime || time-previousTime >= .045 || step != Step+1)))
            {
                Step = step;
                Interrupt();
                return false;
            }
            fall = previousTime < 0 ? 0 : (float)(time-previousTime) * .5f;
            Step = step;
            previousTime = time;
            hands[0]=left; hands[1]=right;
            for (int i=0;i<Parts.Length;i++) previous[i] = Parts[i].Owner;
            for (int h=0;h<2;h++) Input(h,time);
            // The receiver must already have been pending in an earlier frame.
            // Otherwise L-up followed by R-down could silently mint a new grab
            // while the reverse event order looks like a completed handover.
            for (int h=0;h<2;h++)
            {
                int id=selected[h];
                if (id >= 0 && previous[id] == 1-h && selected[1-h] != id && pending[h] != id)
                    contacts.CancelHand((FingerContactHand)h,time);
            }
            var transitions = coordinator.ConsumeAuthorizedFrame(contacts.DrainEvents());
            foreach (var e in transitions)
            {
                int id = e.ObjectId-1;
                if (e.Type == GraspTransitionType.HandoverPending)
                {
                    pending[(int)e.ReceiverHand.Value]=id;
                    Emit("receiver_ready",id,(int)e.ReceiverHand.Value);
                }
                if (e.Type == GraspTransitionType.HandoverAborted)
                {
                    pending[0]=pending[1]=-1;
                    Emit("receiver_unstable",id,(int)e.OwnerHand);
                }
                if (e.Type == GraspTransitionType.HandoverCompleted)
                {
                    Handovers++;
                    pending[0]=pending[1]=-1;
                    Emit("handover",id,(int)e.OwnerHand);
                }
            }
            for (int i=0;i<Parts.Length;i++)
                Parts[i].Owner = coordinator.TryGetOwner(i+1, out var hand) ? (int)hand : -1;
            for (int i=0;i<Parts.Length;i++) Move(i);
            if (Task != Bench.Free) Operate();
            if (Order.Complete && Parts[Handle].Owner >= 0)
            {
                coordinator.ResetHand((FingerContactHand)Parts[Handle].Owner);
                Parts[Handle].Owner = -1;
            }
            for (int h=0;h<2;h++)
            {
                if (Task == Bench.Free && selected[h] < 0) Push(h);
                last[h] = hands[h];
            }
            return true;
        }

        bool Available(int i) => !Order.Complete && Parts[i].Visible && !(Task == Bench.Sort && i < Handle && Order.Placed(i));

        void Input(int h, double time)
        {
            var hand = hands[h];
            int owned = Array.IndexOf(previous,h);
            deltas[h] = hand.Usable && last[h].Usable ? hand.Center-last[h].Center : default;
            opening[h] = false;
            selected[h] = -1;
            if (!hand.Usable || deltas[h].Length > .04f)
            {
                contacts.CancelHand((FingerContactHand)h,time);
                hands[h] = default;
                return;
            }
            float best = float.PositiveInfinity;
            if (Task != Bench.Press)
            for (int i=0;i<Parts.Length;i++)
            {
                if (!Available(i) || (owned >= 0 && owned != i)) continue;
                var part = Parts[i];
                // Translate the established contact frame before evaluating support.
                // An unowned object must be acquired at its actual position.
                Point offset = owned == i ? deltas[h] : default;
                float a=part.Gap(hand.thumb-offset,hand.thumbRadius,out Point na);
                float b=part.Gap(hand.index-offset,hand.indexRadius,out Point nb);
                if (owned==i && hand.Spread > initialSpan[i] + .008f && a>0 && b>0)
                    opening[h]=true;
                float limit = owned == i || pending[h] == i ? .0025f : .0008f;
                if (a < -.004f || b < -.004f || a >= limit || b >= limit || na.Dot(nb) > -.4f) continue;
                float cost = Math.Abs(a)+Math.Abs(b);
                if (cost < best) { selected[h] = i; best = cost; }
            }
            if (selected[h] < 0 && owned >= 0 && !opening[h])
            {
                contacts.CancelHand((FingerContactHand)h,time);
                return;
            }
            for (int j=0;j<2;j++)
            {
                int id = selected[h];
                float gap = .01f;
                Point normal = default;
                var point = j == 0 ? hand.thumb : hand.index;
                if (id >= 0)
                    gap = Parts[id].Gap(point-(owned==id ? deltas[h] : default),
                        j == 0 ? hand.thumbRadius : hand.indexRadius,out normal);
                contacts.Step(new FingerContactSample { Valid=true, Time=time, Hand=(FingerContactHand)h,
                    Finger=(FingerContactFinger)j, ObjectId=(id >= 0 ? id : owned)+1, SignedDistance=gap,
                    Point=new UnityEngine.Vector3(point.x,point.y,point.z),
                    Normal=new UnityEngine.Vector3(normal.x,normal.y,normal.z),
                    TruthSource=FingerContactTruthSource.InferredContact });
            }
        }

        void PositionHandle()
        {
            Part handle = Parts[Handle];
            var axis = Tool.Setup.Axis;
            if (Task == Bench.Door)
            {
                Point arm = Tool.Setup.axis == ToolAxis.X ? Point.Front : Point.Right;
                float angle = Tool.Value*(float)Math.PI/180;
                handle.Center = handle.Rest + arm*(.10f*((float)Math.Cos(angle)-1)) +
                    axis.Cross(arm)*(.10f*(float)Math.Sin(angle));
            }
            else if (Task == Bench.Lid) handle.Center = handle.Rest + axis * Tool.AxialM;
            else if (Task != Bench.Dial) handle.Center = handle.Rest + axis*Tool.Value;
            if (Task == Bench.Sort)
            for (int i=0;i<Handle;i++)
            {
                Part p = Parts[i];
                p.Visible = Order.Open;
                if (p.Owner < 0 && !Order.Placed(i)) p.Center = p.Rest = new Point(p.Rest.x,p.Rest.y,.13f-Tool.Value);
            }
        }

        static float Turn(float a, float b)
        {
            float delta = b-a;
            return delta > 180 ? delta-360 : delta < -180 ? delta+360 : delta;
        }

        void Operate()
        {
            Part handle = Parts[Handle];
            int h = handle.Owner, other = Parts[Base].Owner;
            if (Task == Bench.Press)
            {
                for (int k=0;k<2;k++)
                {
                    if (!hands[k].Usable || !last[k].Usable) continue;
                    var pad = hands[k];
                    float gap = handle.Gap(pad.index,pad.indexRadius,out Point normal);
                    if (gap < -.012f || gap > .001f || normal.Dot(Tool.Setup.Axis) > -.7f ||
                        handle.Gap(pad.thumb,pad.thumbRadius,out _) <= .0025f) continue;
                    Emit(Tool.Step(pad.index-last[k].index,0,true,false,false), Handle,k);
                    PositionHandle();
                    break;
                }
                return;
            }
            if (h < 0)
            {
                Tool.Release();
                requireRelease = false;
                PositionHandle();
                return;
            }
            if (previous[Handle] != h || requireRelease) return;
            if (Task == Bench.Sort && Order.Open && !Order.CanClose)
            {
                if (deltas[h].Dot(Tool.Setup.Axis) < 0) Emit("missing_items",Handle,h);
                return;
            }
            bool anchored = other == 1-h && previous[Base] == other;
            Point delta = deltas[h];
            float angle = Turn(last[h].degrees,hands[h].degrees);
            if (Task == Bench.Door)
            {
                var axis = Tool.Setup.Axis;
                Point pivot = handle.Rest - (Tool.Setup.axis == ToolAxis.X ? Point.Front : Point.Right)*.1f;
                Point from = handle.Center-pivot;
                Point to = from+delta;
                angle = Tool.Setup.direction * 180f/(float)Math.PI *
                    (float)Math.Atan2(axis.Dot(from.Cross(to)), from.Dot(to));
            }
            if (anchored)
            {
                angle -= Turn(last[other].degrees,hands[other].degrees);
                delta -= deltas[other];
            }
            string result = Tool.Step(delta, angle, false, true, anchored, Task == Bench.Sort && Order.Open);
            if (result=="off_axis" || result=="jump" || result=="lift_locked" || result=="peg_angle")
                requireRelease = true;
            if (Task == Bench.Sort && (result=="target" || result=="closed"))
                result = Order.Rail(result=="closed");
            PositionHandle();
            Emit(result,Handle,h);
        }

        void Move(int i)
        {
            Part p = Parts[i];
            int h = p.Owner, old = previous[i];
            if (h != old && h >= 0)
            {
                if (old < 0) p.Lifted = false;
                initialSpan[i]=hands[h].Spread;
                if (old<0) { Grabs++; Emit("grab",i,h); }
            }
            if (old >= 0 && h < 0)
            {
                bool opened = opening[old];
                if (selected[1-old]==i) Emit("owner_released_early",i,old);
                Emit(!hands[old].Usable ? "tracking_lost" : opened ? "opened" : "support_lost",i,old);
                if (Task == Bench.Sort && i<Handle)
                {
                    int pocket = Pocket(p);
                    if (pocket >= 0 && (p.Center+deltas[old]-Pockets[pocket]).Planar.Length > .043f) pocket = -1;
                    string reason = Order.Place(i, opened ? pocket : -1, p.Lifted, true);
                    if (reason=="put_back")
                    {
                        p.Center=Pockets[i] + Point.Up*p.Radius;
                        Places++;
                    }
                    else p.Center=p.Rest;
                    Emit(reason,i,old);
                }
                else if (opened && i<Handle) { Places++; Emit("put_down",i,old); }
                p.Lifted=false;
            }
            if (i>=Handle || !p.Visible || !Available(i)) return;
            if (h>=0 && h==old)
            {
                p.Center = Clamp(p.Center+deltas[h],p.Radius);
                if (!p.Lifted && p.Center.y >= p.Radius+.025f) { p.Lifted=true; Emit("lift",i,h); }
                if (Task == Bench.Sort) Emit(Order.Place(i,Pocket(p),p.Lifted,false),i,h);
            }
            if (h<0) p.Center=Clamp(p.Center-Point.Up*fall,p.Radius);
        }

        int Pocket(Part item)
        {
            if (item.Center.y > item.Radius+.055f) return -1;
            for (int i=0;i<3;i++) if ((item.Center-Pockets[i]).Planar.Length<=.043f) return i;
            return -1;
        }

        static Point Clamp(Point p,float r)
        {
            return new Point(Math.Max(-.32f+r,Math.Min(.32f-r,p.x)),Math.Max(r,Math.Min(.32f,p.y)),
                Math.Max(-.21f+r,Math.Min(.21f-r,p.z)));
        }

        void Push(int h)
        {
            Pads pad=hands[h];
            if (!pad.Usable || !last[h].Usable) return;
            for (int i=0;i<Handle;i++)
            {
                Part part=Parts[i];
                if (part.Owner>=0 || previous[i]>=0 || part.Center.y>part.Radius+.001f) continue;
                float gap=part.Gap(pad.index,pad.indexRadius,out Point normal);
                if (gap < -.012f || gap > .001f || part.Gap(pad.thumb,pad.thumbRadius,out _) <= .0025f) continue;
                float travel = -(pad.index-last[h].index).Planar.Dot(normal.Planar);
                if (travel<=0 || travel>.025f) continue;
                part.Center=Clamp(part.Center-normal.Planar*travel,part.Radius);
                Pushes++;
                Emit("push",i,h);
                break;
            }
        }
    }
}
