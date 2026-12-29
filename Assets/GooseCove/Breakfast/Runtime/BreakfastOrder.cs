using System;

namespace GooseCove.Breakfast
{
    public enum Food { None, Cup = 601, Bread = 602, Box = 603, Jam = 604 }
    public enum Layout { Clear, Side, Blocked }
    public enum Step { Waiting, Holding, Settling, Complete, Aborted }
    public enum Source { Mouse, Synthetic, External }
    public enum Motion { Open, Push, Begin, Move, Release, Rest, Cancel }

    // Table axes in mm. Y is the lowest point, not a hand joint or the mesh centre.
    public readonly struct Point
    {
        public readonly int X, Y, Z;
        public Point(int x, int y, int z) { X = x; Y = y; Z = z; }
        public Point Up(int y) => new Point(X, y, Z);
        public Point Right(int dx) => new Point(X + dx, Y, Z);
        public bool InRange => X >= -485 && X <= 485 && Z >= -235 && Z <= 235 && Y >= 0 && Y <= 285;
        public bool Near(Point p, int r) => InRange && p.InRange &&
            (p.X-X)*(p.X-X) + (p.Z-Z)*(p.Z-Z) <= r*r;
    }

    public struct Sample
    {
        public long epoch, ticket, seq, at;
        public int hand; // 0 left, 1 right
        public Motion motion;
        public Food item;
        public Point pos;
        public bool tracked, supported, open, braced, contact;
    }

    // Pure tabletop rules. Mouse is a practice proxy, never accepted as a hand assessment.
    public sealed class BreakfastOrder
    {
        public const int Lift = 25, StableMs = 80, SettleMs = 240, RestSpeed = 24, RestTolerance = 3;
        public const int ContactAge = 45, CarryGap = 150, PushTravel = 178;
        public readonly int Level, Hand, Seed;
        public readonly long Epoch;
        public readonly Source Input;
        public readonly Layout Layout;
        public readonly BreakfastDock Dock;
        public readonly Point Cup, Bread, StartBox;
        public readonly Point Jam = new Point(-405,0,-85), Tray = new Point(244,0,-61);
        public Point Box { get; private set; }
        public int Count { get; private set; }
        public int Goal => Level == 3 ? 2 : 1;
        public int Attempts { get; private set; }
        public long Ticket { get; private set; }
        public Step State { get; private set; }
        public bool Busy => State == Step.Holding || State == Step.Settling;
        // A local timeout cancels scoring. Only the external owner can attest to an empty hand.
        public bool AwaitingClear { get; private set; }
        public bool Terminal => State == Step.Aborted || State == Step.Complete;
        public bool Blocked => Box.X - Cup.X < 145 && Layout == Layout.Blocked;
        public Food Target => Count >= 1 && Level == 3 ? Food.Bread : Food.Cup;
        public Point Home => Target == Food.Cup ? Cup : Bread;
        public Point Area(Food item) => Level == 0 ? Cup : Tray.Right(item == Food.Cup ? -78 : 78).Up(12);
        public Point Position { get; private set; }
        public bool Lifted { get; private set; }
        public bool Stable { get; private set; }
        public bool Inside { get; private set; }
        public bool Ready { get; private set; }
        public string Reason { get; private set; }
        public event Action<string, Food, long> Changed;
        long lastReceipt = -1, lastSeq, lastAt = -1, begun, lastObservation, restSince = -1;
        Point firstRest;
        bool slid, touchedBox;

        public BreakfastOrder(int level, int hand, int seed, Layout layout, long epoch,
            Source input, BreakfastDock dock = null)
        {
            if (level < 0 || level > 5 || hand < 0 || hand > 1 || seed <= 0 || epoch <= 0 ||
                layout < Layout.Clear || layout > Layout.Blocked || (level == 5 && dock == null) ||
                (dock != null && level != 5 && (dock.Simulated || (level != 2 && level != 3))) ||
                (level == 2 && layout != Layout.Blocked))
                throw new ArgumentException("Invalid breakfast configuration");
            Level = level; Hand = hand; Seed = seed; Layout = layout; Epoch = epoch;
            Input = input; Dock = dock;
            int offset = ((seed % 3) - 1) * 14;
            Cup = new Point(-242 + offset, 0, 78 - offset);
            Bread = new Point(-201 - offset, 0, -171);
            Box = StartBox = new Point(Cup.X + (layout == Layout.Blocked ? 0 :
                layout == Layout.Side ? 101 : PushTravel), 0, Cup.Z - 109);
            Position = Cup;
            Ready = Level != 0;
        }

        void Emit(string action, long now, Food item = Food.None) =>
            Changed?.Invoke(action, item == Food.None ? Target : item, now);

        public bool Cancel(string reason, long now)
        {
            if (Terminal) return false;
            Reason = reason;
            bool recover = Busy;
            State = Step.Waiting;
            Stable = Lifted = Inside = slid = false;
            Ready = Level != 0;
            restSince = -1;
            Emit("cancel", now);
            Position = Home;
            if (recover) Emit(Input == Source.External ? "view_reset" : "recover", now);
            return false;
        }

        public void Abort(string reason, long now)
        {
            if (Terminal) return;
            bool pending = AwaitingClear || Busy && Input == Source.External;
            if (Busy) Cancel(reason, now);
            Reason = reason;
            State = Step.Aborted;
            Dock?.Finish(now * .001, !pending, pending, Layout.ToString(), Seed, Attempts,
                (int)Target, Ticket.ToString(), reason, true);
            Emit("aborted", now);
        }

        public bool Tick(long now)
        {
            if (Terminal || now < 0 || now < lastReceipt) return false;
            lastReceipt = now;
            if (Dock != null && !Dock.Allowed(now * .001))
            {
                if (Dock.Revoked) Abort("dock_lost", now);
                else Reason = "not_docked";
                return false;
            }
            if (Reason == "not_docked") Reason = null;
            return !Busy || now - lastObservation <= CarryGap || Cancel("timeout", now);
        }

        bool Reject(string why, long now, Food item)
        {
            Reason = why;
            Emit("reject", now, item);
            return false;
        }

        public bool Feed(Sample s, long now)
        {
            if (s.epoch != Epoch || !Tick(now) || s.seq <= lastSeq) return false;
            lastSeq = s.seq;
            if (Busy && (s.hand != Hand || s.ticket != Ticket || s.item != Target)) return false;
            if (s.hand != Hand) return Reject("wrong_hand", now, s.item);
            if (s.motion == Motion.Cancel || !s.tracked ||
                (Busy && Level == 4 && !s.braced))
                return Cancel(!s.tracked ? "tracking_lost" : s.motion == Motion.Cancel ? "aborted" : "brace_lost", now);
            if (s.at <= lastAt || s.at < 0 || s.at > now || now - s.at >= ContactAge)
                return Busy ? Cancel("stale", now) : Reject("stale", now, s.item);
            lastAt = s.at;
            if (!s.pos.InRange) return Cancel("bounds", now);
            if (State == Step.Waiting)
            {
                if (s.motion == Motion.Open && s.open && !s.supported)
                {
                    AwaitingClear = false;
                    Ready = true;
                    Emit("open", now);
                    return true;
                }
                if (AwaitingClear) return false;
                if (s.motion == Motion.Push) return Push(s, now);
                if (s.motion != Motion.Begin || s.ticket <= Ticket) return false;
                Ticket = s.ticket;
                Attempts++;
                if (Input == Source.External && s.supported && !s.open) AwaitingClear = true;
                if (s.item != Target) return Reject(s.item == Food.Cup && Count > 0 ?
                    "duplicate" : "wrong_item", now, s.item);
                if (Blocked) return Reject("blocked", now, s.item);
                if (s.open && Input != Source.External) return Reject("early", now, s.item);
                if (!Ready) return Reject("open_first", now, s.item);
                if (Level == 4 && !s.braced) return Reject("brace", now, s.item);
                if (!s.contact || !s.supported || s.open || !Home.Near(s.pos, 10) || s.pos.Y > 4)
                    return Reject("contact", now, s.item);

                Reason = null;
                Position = s.pos;
                State = Step.Holding;
                begun = lastObservation = now;
                Emit("contact", now);
                return true;
            }
            if (State == Step.Settling && s.motion != Motion.Rest) return false;
            long gap = now - lastObservation;
            if (gap <= 0) return false;
            lastObservation = now;
            if (State == Step.Settling)
            {
                return Rest(s.pos, now, gap);
            }
            if (s.motion == Motion.Release)
            {
                Emit("release", now);
                if (s.open && !s.supported) AwaitingClear = false;
                if (!s.open || !Stable || !Lifted) return Cancel("early", now);
                if (!Inside || !InArea(s.pos) || !s.pos.Near(Position, 18) ||
                    Math.Abs(s.pos.Y - Position.Y) > 20) return Cancel("wrong_area", now);
                State = Step.Settling;
                Position = s.pos;
                Emit("settling", now);
                return true;
            }
            if (s.motion != Motion.Move || !s.supported || s.open) return Cancel("support_lost", now);
            if (SweptBox(Position, s.pos)) return Cancel("collision", now);
            Position = s.pos;
            if (!Stable && now - begun >= StableMs)
            {
                Stable = true;
                Emit("stable", now);
            }
            bool overTray = Math.Abs(s.pos.X - Tray.X) <= 171 && Math.Abs(s.pos.Z - Tray.Z) <= 104;
            if (!Lifted && !overTray && Stable && s.pos.Y >= Lift)
            {
                Lifted = true;
                Emit("lift", now);
            }
            if (!Lifted && !slid && !Home.Near(s.pos, 25) && s.pos.Y < Lift)
            {
                slid = true;
                Emit("slide", now);
            }
            bool inZone = Lifted && InArea(s.pos);
            if (inZone && !Inside) Emit("enter", now);
            Inside = inZone;
            return true;
        }

        bool Push(Sample s, long now)
        {
            // One-way slide. A contact is on the left panel, never the cup behind it.
            if (s.item != Food.Box || !s.contact || s.pos.Y < 8 || s.pos.Y > 91 ||
                Math.Abs(s.pos.Z - Box.Z) > 43 || s.pos.X < Box.X - 78 || s.pos.X > Box.X - 62)
                return Reject("miss_box", now, s.item);
            if (!touchedBox) { touchedBox = true; Emit("touch_box", now, Food.Box); }
            int dx = Math.Min(s.pos.X - (Box.X - 78), Cup.X + PushTravel - Box.X);
            if (dx <= 0) return false;
            bool wasBlocked = Blocked;
            Box = Box.Right(dx);
            Reason = null;
            Emit("push", now, Food.Box);
            if (wasBlocked && !Blocked) Emit("cleared", now, Food.Box);
            return true;
        }

        // Sweep a conservative footprint along the whole chord. Segment steps <= 4 mm.
        bool SweptBox(Point a, Point b)
        {
            int n = Math.Max(1, (Math.Max(Math.Abs(a.X-b.X), Math.Abs(a.Z-b.Z)) + 3) / 4);
            for (int j=0; j<=n; j++)
            {
                if (a.Y + (b.Y-a.Y)*j/n >= 99) continue;
                int dx = a.X + (b.X-a.X)*j/n - Box.X;
                int dz = a.Z + (b.Z-a.Z)*j/n - Box.Z;
                if (Target == Food.Bread ? Math.Abs(dx) < 134 && Math.Abs(dz) < 101 :
                    (Math.Abs(dx) < 122 && Math.Abs(dz) < 88) ||
                    (dx >= -148 && dx < -78 && Math.Abs(dz) < 57)) return true;
            }
            return false;
        }

        bool InArea(Point p) => p.Near(Area(Target), Target == Food.Cup ? 33 : 22)
            && p.Y >= Area(Target).Y && p.Y <= 220;

        bool Rest(Point p, long now, long gap)
        {
            Point area = Area(Target);
            if (!InArea(p)) return Cancel("fell", now);
            int dx = p.X - Position.X, dy = p.Y - Position.Y, dz = p.Z - Position.Z;
            Position = p;
            if (p.Y - area.Y > RestTolerance ||
                (dx*dx + dy*dy + dz*dz)*1000000L > RestSpeed*RestSpeed*gap*gap)
            {
                restSince = -1;
                return true;
            }
            if (restSince < 0 || !firstRest.Near(p, RestTolerance))
            {
                restSince = now;
                firstRest = p;
                Emit("rest", now);
            }
            if (now - restSince < SettleMs) return true;
            // A station ticket covers the entire order, including the gap between items.
            if (Dock != null && Count+1 == Goal && !Dock.Finish(now*.001, true, false, Layout.ToString(), Seed,
                Attempts, (int)Target, Ticket.ToString(), "placed")) { Abort("dock_lost", now); return false; }
            Emit("confirm", now);
            Count++;
            State = Count == Goal ? Step.Complete : Step.Waiting;
            if (State == Step.Complete) Emit("complete", now);
            else
            {
                Stable = Lifted = Inside = slid = false;
                restSince = -1;
                Position = Home;
            }
            return true;
        }
    }
}
