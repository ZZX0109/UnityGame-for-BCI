using System;
using System.Collections.Generic;
using System.IO;
using GooseCove.Breakfast;
using Frame = GooseCove.Breakfast.BreakfastFacts.Frame;

// Synthetic inputs in table millimetres on a monotonic millisecond clock. No XR or vehicle.
static class BreakfastChecks
{
    static int assertions, paths;
    static long epoch;
    static string output;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        assertions++;
    }

    static void Write(string name, List<string> lines)
    {
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        File.WriteAllLines(Path.Combine(output, name), lines);
    }

    sealed class Trial
    {
        public readonly BreakfastOrder Game;
        public readonly List<string> Events = new List<string>();
        public readonly List<string> Trace = new List<string> {
            "epoch,level,layout,seed,input,hand,seq,source_ms,received_ms,ticket,motion,item_id,x_mm,y_mm,z_mm," +
            "tracked,supported,contact,open,braced,accepted,events,box_dx_mm,state,reason,attempts,count"
        };
        public long Now = 1000;
        public bool Heartbeat;
        long sequence;

        public Trial(int level = 1, int hand = 1, int seed = 73, Layout layout = Layout.Clear,
                     Source source = Source.Synthetic)
        {
            long id = ++epoch;
            var dock = level == 5 ? new BreakfastDock("order-" + id, "synthetic", id, true) : null;
            Game = new BreakfastOrder(level, hand, seed, layout, id, source, dock);
            Game.Changed += (action, item, at) => {
                Check(at == Now, "event reported the wrong receipt time");
                Events.Add(action);
            };
        }

        public Sample Next(Motion motion, Point pos, int dt = 20)
        {
            Now += dt;
            return new Sample {
                epoch = Game.Epoch, seq = ++sequence, at = Now, hand = Game.Hand,
                ticket = motion == Motion.Begin ? Game.Ticket + 1 : Game.Ticket,
                motion = motion, item = motion == Motion.Push ? Food.Box : Game.Target,
                pos = pos, tracked = true, contact = motion == Motion.Begin || motion == Motion.Push,
                supported = motion == Motion.Begin || motion == Motion.Move,
                open = motion == Motion.Release || motion == Motion.Open, braced = Game.Level == 4
            };
        }

        public bool Feed(Sample s)
        {
            if (Heartbeat && !Game.Terminal) Check(Game.Dock.Simulate(true, Now * .001), "dock heartbeat");
            int before = Events.Count;
            bool ok = Game.Feed(s, Now);
            Trace.Add(string.Join(",", s.epoch, Game.Level, Game.Layout, Game.Seed, Game.Input, s.hand,
                s.seq, s.at, Now, s.ticket, s.motion, (int)s.item, s.pos.X, s.pos.Y, s.pos.Z,
                s.tracked, s.supported, s.contact, s.open, s.braced, ok,
                string.Join("|", Events.GetRange(before, Events.Count - before)),
                Game.Box.X - Game.StartBox.X, Game.State, Game.Reason, Game.Attempts, Game.Count));
            return ok;
        }

        public void Send(Motion motion, Point pos, int dt = 20)
        {
            if (!Feed(Next(motion, pos, dt)))
                throw new InvalidOperationException("Unexpected rejection: " + Trace[Trace.Count - 1]);
        }

        public void Rejected(Sample s, string reason)
        {
            Check(!Feed(s) && Game.Reason == reason && !Game.Busy, "expected " + reason + " at " + Now +
                " ms, got " + Game.Reason + " in state " + Game.State);
        }

        public void Push(int mm)
        {
            while (mm > 0)
            {
                int dx = Math.Min(mm, 16);
                Send(Motion.Push, Game.Box.Right(-78 + dx).Up(42));
                mm -= dx;
            }
        }

        public void Raise()
        {
            Send(Motion.Begin, Game.Home);
            Send(Motion.Move, Game.Home, 79);
            Check(!Game.Stable && !Game.Lifted, "early hold");
            Send(Motion.Move, Game.Home.Up(25), 1);
            Check(Game.Stable && Game.Lifted, "80 ms hold and 25 mm lift");
            Send(Motion.Move, Game.Home.Up(118));
        }

        public void Lower()
        {
            Point area = Game.Area(Game.Target);
            Send(Motion.Move, area.Up(118), 100);
            Send(Motion.Move, area, 100);
            Check(Game.Inside && Game.State == Step.Holding, "missing in-zone observation");
        }

        public void Release()
        {
            Raise();
            Lower();
            Send(Motion.Release, Game.Area(Game.Target));
            Check(Game.State == Step.Settling, "premature confirmation");
        }

        public void Place()
        {
            int prior = Game.Count;
            Release();
            Point area = Game.Area(Game.Target);
            Send(Motion.Rest, area);
            Send(Motion.Rest, area, 120);
            Send(Motion.Rest, area, 119);
            Check(Game.Count == prior && Game.Busy, "239 ms cannot confirm");
            var last = Next(Motion.Rest, area, 1);
            Check(Feed(last) && Game.Count == prior + 1 && !Game.Busy, "240 ms must confirm once");
            Check(!Feed(last) && Game.Count == prior + 1, "same callback scored twice");
        }
    }

    static void Matrix()
    {
        var rows = new List<string> {
            "epoch,level,layout,seed,input,hand,cup_x_mm,cup_z_mm,box_start_x_mm,box_z_mm,box_dx_mm," +
            "area_x_mm,area_z_mm,duration_ms,attempts,count,goal,status"
        };
        foreach (Layout layout in new[] { Layout.Clear, Layout.Side, Layout.Blocked })
        foreach (int hand in new[] { 0, 1 })
        foreach (int seed in new[] { 73, 74, 75 })
        {
            var t = new Trial(layout == Layout.Blocked ? 2 : 1, hand, seed, layout);
            var g = t.Game;
            if (layout == Layout.Blocked) t.Push(160);
            t.Place();
            Check(g.State == Step.Complete && g.Count == 1 && g.Attempts == 1, "matrix completion");
            Check(t.Events.FindAll(e => e == "confirm").Count == 1, "one confirmation");
            Check(t.Events.Contains("cleared") == (layout == Layout.Blocked), "wrong clearance event");
            var area = g.Area(Food.Cup);
            rows.Add(string.Join(",", g.Epoch, g.Level, layout, seed, g.Input, hand, g.Cup.X, g.Cup.Z,
                g.StartBox.X, g.Box.Z, g.Box.X - g.StartBox.X, area.X, area.Z, t.Now - 1000,
                g.Attempts, g.Count, g.Goal, g.State));
            if (layout == Layout.Blocked && hand == 1 && seed == 73)
                Write("breakfast-cleared.csv", t.Trace);
            paths++;
        }
        Check(paths == 18, "expected 3 layouts x 2 hands x 3 seeds");
        Write("breakfast-matrix.csv", rows);
    }

    static void Obstruction()
    {
        var t = new Trial(2, layout: Layout.Blocked);
        var g = t.Game;
        t.Rejected(t.Next(Motion.Begin, g.Cup), "blocked");
        Check(g.Count == 0 && g.Blocked && !t.Events.Contains("contact"), "reached through box");
        Write("breakfast-blocked.csv", t.Trace);
        var miss = t.Next(Motion.Push, g.Box.Right(-62).Up(42));
        miss.contact = false;
        t.Rejected(miss, "miss_box");
        t.Rejected(t.Next(Motion.Push, g.Box.Right(160).Up(42)), "miss_box");
        Check(g.Box.X == g.StartBox.X, "box teleported without contact");
        t.Push(144);
        t.Rejected(t.Next(Motion.Begin, g.Cup), "blocked");
        t.Push(1);
        Check(!g.Blocked && g.Box.X - g.Cup.X == 145, "145 mm passage");
        t.Push(48);
        Check(g.Box.X - g.Cup.X == 178 && t.Events.FindAll(e => e == "touch_box").Count == 1 &&
            t.Events.FindAll(e => e == "cleared").Count == 1, "push stop and one clearance");
        t.Place();
        Check(g.Count == 1 && g.Attempts == 3, "blocked retry");

        foreach (int height in new[] { 98, 99 })
        {
            t = new Trial();
            g = t.Game;
            t.Send(Motion.Begin, g.Home);
            t.Send(Motion.Move, g.Home.Up(height), 80);
            // Both endpoints miss the box. The chord crosses its centre height band.
            var cross = t.Next(Motion.Move, g.Box.Right(220).Up(height));
            if (height == 98) t.Rejected(cross, "collision");
            else Check(t.Feed(cross), "99 mm overflight");
            Check(g.Count == 0, "collision created a delivery");
        }
    }

    static void Boundaries()
    {
        foreach (int age in new[] { 44, 45, 46 })
        {
            var t = new Trial();
            var begin = t.Next(Motion.Begin, t.Game.Cup);
            begin.at -= age;
            Check(t.Feed(begin) == (age < 45), "contact age " + age);
        }
        foreach (int gap in new[] { 149, 150, 151 })
        {
            var t = new Trial();
            t.Send(Motion.Begin, t.Game.Home);
            Check(t.Feed(t.Next(Motion.Move, t.Game.Home, gap)) == (gap <= 150), "carry gap " + gap);
            Check(gap <= 150 ? t.Game.Busy : !t.Game.Busy && t.Game.Reason == "timeout", "carry expiry");
        }
        foreach (int height in new[] { 24, 25, 26 })
        {
            var t = new Trial();
            t.Send(Motion.Begin, t.Game.Home);
            t.Send(Motion.Move, t.Game.Home.Up(height), 80);
            Check(t.Game.Lifted == (height >= 25), "lift threshold " + height);
        }
        foreach (int dt in new[] { 124, 125 })
        {
            var t = new Trial();
            t.Release();
            Point p = t.Game.Area(Food.Cup);
            t.Send(Motion.Rest, p);
            t.Send(Motion.Rest, p.Right(3), dt); // 3 mm / 125 ms = 24 mm/s
            t.Send(Motion.Rest, p.Right(3), 240 - dt);
            Check(t.Game.Count == (dt == 125 ? 1 : 0), "rest velocity and 3 mm tolerance");
        }
        var pending = new Trial();
        pending.Release();
        Point area = pending.Game.Area(Food.Cup);
        pending.Send(Motion.Rest, area);
        pending.Send(Motion.Rest, area.Up(area.Y + 4), 120);
        pending.Send(Motion.Rest, area.Up(area.Y + 4), 120);
        Check(pending.Game.Count == 0, "floating above support");
        pending.Rejected(pending.Next(Motion.Rest, area.Right(34)), "fell");

        pending = new Trial();
        pending.Release();
        pending.Send(Motion.Rest, area);
        Check(!pending.Feed(pending.Next(Motion.Move, area, 120)), "unsupported settling observation");
        pending.Rejected(pending.Next(Motion.Rest, area, 120), "timeout");
        Check(pending.Game.Count == 0, "invalid move bridged a missing settle sample");
    }

    static void Failures()
    {
        var t = new Trial();
        var g = t.Game;
        Point area = g.Area(Food.Cup);
        var s = t.Next(Motion.Begin, g.Jam);
        s.item = Food.Jam;
        t.Rejected(s, "wrong_item");
        t.Rejected(t.Next(Motion.Begin, area), "contact");
        s = t.Next(Motion.Begin, g.Home);
        s.contact = false;
        t.Rejected(s, "contact");
        s = t.Next(Motion.Begin, g.Home);
        s.hand = 0;
        t.Rejected(s, "wrong_hand");
        t.Send(Motion.Begin, g.Home);
        t.Rejected(t.Next(Motion.Release, g.Home), "early");
        t.Send(Motion.Begin, g.Home);
        t.Send(Motion.Move, g.Home.Right(35), 80);
        t.Send(Motion.Move, new Point(area.X, 12, g.Cup.Z));
        t.Send(Motion.Move, area);
        t.Send(Motion.Move, area.Up(100));
        Check(t.Events.Contains("slide") && !g.Lifted, "lift first observed inside tray");
        t.Rejected(t.Next(Motion.Release, area), "early");
        t.Raise();
        t.Lower();
        t.Send(Motion.Move, area.Right(45));
        t.Rejected(t.Next(Motion.Release, area.Right(45)), "wrong_area");
        t.Raise();
        t.Lower();
        s = t.Next(Motion.Release, area);
        s.open = false;
        t.Rejected(s, "early");
        t.Raise();
        t.Rejected(t.Next(Motion.Move, new Point(486, 80, 0)), "bounds");
        t.Raise();
        s = t.Next(Motion.Move, g.Position);
        s.supported = false;
        t.Rejected(s, "support_lost");
        Check(g.Count == 0 && !t.Events.Contains("confirm"), "invalid routes scored");
        t.Place();
        Check(g.Count == 1 && t.Events.Contains("recover"), "lost object retry");
    }

    static void Ownership()
    {
        var t = new Trial();
        var g = t.Game;
        var first = t.Next(Motion.Begin, g.Home);
        Check(t.Feed(first) && !t.Feed(first) && g.Attempts == 1, "duplicate begin");
        var rival = t.Next(Motion.Begin, g.Home);
        rival.hand = 0;
        Check(!t.Feed(rival) && g.Busy && g.Ticket == first.ticket, "second hand stole item");
        var old = t.Next(Motion.Cancel, g.Home);
        old.epoch--;
        Check(!t.Feed(old) && g.Busy, "wrong epoch interrupted hold");
        var backwards = t.Next(Motion.Move, g.Home);
        backwards.at = first.at - 1;
        t.Rejected(backwards, "stale");
        t.Raise();
        t.Lower();
        var lost = t.Next(Motion.Release, g.Position);
        lost.tracked = false;
        t.Rejected(lost, "tracking_lost");
        Check(!t.Events.Contains("release") && g.Count == 0, "loss must precede opening");
        var sameTicket = t.Next(Motion.Begin, g.Home);
        sameTicket.ticket = lost.ticket;
        Check(!t.Feed(sameTicket) && !g.Busy, "reused cancelled ticket");
        t.Release();
        t.Rejected(t.Next(Motion.Cancel, g.Position), "aborted");
        Check(!t.Feed(t.Next(Motion.Rest, g.Position)) && g.Count == 0, "rest after cancel");
        for (int n = 0; n < 10; n++)
        {
            t = new Trial();
            t.Send(Motion.Begin, t.Game.Cup);
            t.Game.Abort("restart", t.Now);
            Check(!t.Feed(t.Next(Motion.Release, t.Game.Cup)) && !t.Game.Busy &&
                t.Game.State == Step.Aborted && t.Game.Count == 0, "restart " + n);
        }
    }

    static void Levels()
    {
        foreach (int hand in new[] { 0, 1 })
        {
            var t = new Trial(0, hand);
            t.Rejected(t.Next(Motion.Begin, t.Game.Cup), "open_first");
            t.Send(Motion.Open, t.Game.Cup);
            t.Place();
            Check(t.Game.Count == 1 && t.Game.State == Step.Complete, "familiarisation");

            t = new Trial(3, hand);
            var g = t.Game;
            var bread = t.Next(Motion.Begin, g.Bread);
            bread.item = Food.Bread;
            t.Rejected(bread, "wrong_item");
            t.Raise();
            t.Send(Motion.Move, g.Area(Food.Bread).Up(118));
            t.Rejected(t.Next(Motion.Release, g.Area(Food.Bread).Up(118)), "wrong_area");
            t.Place();
            Check(g.Count == 1 && g.Target == Food.Bread && !g.Terminal, "second slot");
            var repeat = t.Next(Motion.Begin, g.Cup);
            repeat.item = Food.Cup;
            t.Rejected(repeat, "duplicate");
            t.Place();
            Check(g.State == Step.Complete && g.Count == 2, "cup and bread");

            t = new Trial(4, hand);
            var unsupported = t.Next(Motion.Begin, t.Game.Home);
            unsupported.braced = false;
            t.Rejected(unsupported, "brace");
            t.Release();
            var rest = t.Next(Motion.Rest, t.Game.Position);
            rest.braced = false;
            t.Rejected(rest, "brace_lost");
            Check(t.Game.Count == 0, "brace withdrawn before confirmation");
            t.Place();
            Check(t.Game.Count == 1, "braced tray with swapped roles");
        }
    }

    static void ParkedOrders()
    {
        var t = new Trial(5);
        t.Rejected(t.Next(Motion.Begin, t.Game.Cup), "not_docked");
        t.Heartbeat = true;
        t.Place();
        var result = t.Game.Dock.Result;
        Check(t.Game.Count == 1 && result.simulated && result.status == "ended" && result.handsFree &&
              !result.pending && result.objectId == 601, "standalone simulated completion");

        t = new Trial(5) { Heartbeat = true };
        t.Release();
        t.Send(Motion.Rest, t.Game.Position);
        t.Send(Motion.Rest, t.Game.Position, 120);
        var final = t.Next(Motion.Rest, t.Game.Position, 120);
        t.Heartbeat = false;
        Check(!t.Game.Dock.Simulate(false, t.Now * .001) && !t.Feed(final), "permission lost on final step");
        Check(t.Game.Count == 0 && !t.Game.Busy && t.Game.State == Step.Aborted &&
            t.Game.Dock.Result.status == "aborted" && t.Game.Dock.Result.reason == "dock_lost",
            "docking loss priority");
    }

    // A/C contract fixtures only. The position encodes the bottom anchor in metres.
    sealed class Link
    {
        public readonly BreakfastOrder Game;
        public readonly BreakfastFacts Facts;
        public readonly List<string> Events = new List<string>();
        public long Now = 1000;
        long seq;

        public Link(int level = 1)
        {
            var dock = level == 5 ? new BreakfastDock("fixture", "s1", 7, false) : null;
            Game = new BreakfastOrder(level, 0, 73, Layout.Clear, 7, Source.External, dock);
            Facts = new BreakfastFacts(Game, "fixture", "s1");
            Game.Changed += (action, item, time) => Events.Add(action);
        }

        public Frame Next(string phase, Point p, int dt = 20)
        {
            Now += dt;
            seq++;
            return new Frame {
                runId = "fixture", session = "s1", version = "1.0", epoch = 7, source = "A",
                kind = "grasp", hand = "left", objectId = 601, holdId = "hold-1", phase = phase,
                sourceSeq = seq, physicsStep = seq, frameId = "table-m", tracked = true,
                supported = phase == "start" || phase == "hold",
                explicitOpen = phase == "release" || phase == "rest",
                pose = new[] { p.X * .001f, p.Y * .001f, p.Z * .001f, 0f, 0f, 0f, 1f }
            };
        }

        public bool Read(Frame f, bool contact = true, int age = 0)
        {
            if (Game.Dock != null && !Game.Terminal)
                Check(Game.Dock.Receive(new DockFrame {
                    runId = "fixture", session = "s1", epoch = 7, seq = seq,
                    source = "C", version = "1.0", kind = "dock", vehicleId = "E50",
                    sourceTime = Now, sourceUnit = "ms", receivedTime = Now * .001, clock = "synthetic",
                    phase = "DOCKED", docked = true, driveLocked = true, fresh = true
                }, Now * .001), "linked heartbeat");
            return Facts.Read(f, Now - age, Now, contact);
        }

        public Point Area => Game.Area(Food.Cup);
        public void Deliver()
        {
            Check(Read(Next("start", Game.Cup)) && Facts.Holder == "hold-1", "mapped start");
            Check(Read(Next("hold", Game.Cup.Up(115), 80)) && Game.Lifted, "mapped lift");
            Check(Read(Next("hold", Area.Up(115), 100)) && Game.Inside, "mapped entry");
            Check(Read(Next("hold", Area, 100)), "mapped lower");
        }

        public void Place()
        {
            Deliver();
            Check(Read(Next("release", Area)) && Game.State == Step.Settling, "mapped release");
            Check(Read(Next("rest", Area)) && Read(Next("rest", Area, 120)) && Game.Count == 0,
                "no early external score");
            Frame end = Next("rest", Area, 120);
            Check(Read(end) && !Read(end) && Game.Count == 1 && Events.FindAll(e => e == "confirm").Count == 1,
                "exactly one external confirmation");
        }
    }

    static void ExternalFacts()
    {
        bool refused = false;
        try { new BreakfastFacts(new Trial().Game, "fixture", "s1"); }
        catch (ArgumentException) { refused = true; }
        Check(refused, "adapter must not take over synthetic or mouse input");
        var link = new Link();
        Check(!link.Read(default) && !link.Read(link.Next("start", link.Game.Cup), false), "no contact");
        foreach (var (name, mutate) in new (string, Func<Frame, Frame>)[] {
            ("run", f => { f.runId = "old"; return f; }),
            ("session", f => { f.session = "s0"; return f; }),
            ("epoch", f => { f.epoch--; return f; }),
            ("hand", f => { f.hand = "right"; return f; }),
            ("version", f => { f.version = "0"; return f; }),
            ("source", f => { f.source = "B"; return f; }),
            ("kind", f => { f.kind = "assist"; return f; }),
            ("sequence", f => { f.sourceSeq = 0; return f; }),
            ("step", f => { f.physicsStep = -1; return f; }),
            ("phase", f => { f.phase = "invalid"; return f; }),
            ("empty holder", f => { f.holdId = " "; return f; }),
            ("distractor", f => { f.objectId = 604; return f; }),
            ("tracking", f => { f.tracked = false; return f; }),
            ("support", f => { f.supported = false; return f; }),
            ("open", f => { f.explicitOpen = true; return f; }),
            ("frame", f => { f.frameId = "world"; return f; }),
            ("null pose", f => { f.pose = null; return f; }),
            ("short pose", f => { f.pose = new float[6]; return f; }),
            ("NaN", f => { f.pose[0] = float.NaN; return f; }),
            ("infinite", f => { f.pose[3] = float.PositiveInfinity; return f; }),
            ("outside desk", f => { f.pose[0] = .6f; return f; }),
            ("null quaternion", f => { f.pose[6] = 0; return f; }),
            ("upside down", f => { f.pose[3] = 1; f.pose[6] = 0; return f; })
        })
        {
            link = new Link();
            Frame invalid = mutate(link.Next("start", link.Game.Cup));
            Check(!link.Read(invalid) && !link.Game.Busy && link.Game.Count == 0,
                "accepted invalid start at " + link.Now + " ms: " + name);
        }
        link = new Link();
        Check(!link.Read(link.Next("start", link.Game.Cup), age: 45), "stale external sample");
        link = new Link();
        Frame first = link.Next("start", link.Game.Cup);
        Check(link.Read(first, age: 44) && !link.Read(first), "fresh sample and repeated frame");
        Frame repeated = link.Next("hold", link.Game.Cup.Up(110), 80);
        repeated.physicsStep = first.physicsStep;
        Check(!link.Read(repeated) && !link.Game.Lifted, "one observation per step");
        Check(!link.Read(link.Next("hold", link.Game.Cup.Up(110), 71)) && !link.Game.Busy &&
            link.Game.Reason == "timeout" && link.Events.Contains("view_reset"), "reused frame cannot renew");
        Check(!link.Read(link.Next("start", link.Game.Cup)), "expired hold ID");
        Frame next = link.Next("start", link.Game.Cup);
        next.holdId = "hold-2";
        Check(link.Read(next) && !link.Read(link.Next("cancel", link.Game.Cup)) && link.Game.Busy,
            "old binding cannot abort another hold");
        Frame loss = link.Next("hold", link.Game.Cup);
        loss.holdId = "hold-2";
        loss.supported = false;
        Check(!link.Read(loss) && !link.Game.Busy && link.Game.Reason == "support_lost", "lost support");

        foreach (string fault in new[] { "tracking", "open", "support", "pose", "cancel", "rest" })
        {
            link = new Link();
            link.Deliver();
            if (fault == "rest") Check(link.Read(link.Next("release", link.Area)), "begin settling");
            Frame f = link.Next(fault == "rest" || fault == "cancel" ? fault : "release", link.Area);
            if (fault == "tracking") f.tracked = false;
            if (fault == "open") f.explicitOpen = false;
            if (fault == "support" || fault == "rest") f.supported = true;
            if (fault == "pose") f.pose = null;
            Check(!link.Read(f) && !link.Game.Busy && link.Game.Count == 0 && link.Events.Contains("view_reset"),
                "bad external release or rest: " + fault);
        }

        link = new Link(3);
        link.Place();
        Frame duplicate = link.Next("start", link.Game.Cup);
        duplicate.holdId = "hold-2";
        Check(!link.Read(duplicate) && link.Game.Reason == "duplicate" && link.Game.Count == 1,
            "same cup cannot fill the bread slot");
        link = new Link(5);
        link.Place();
        var result = link.Game.Dock.Result;
        Check(result != null && result.mode == "linked" && !result.simulated && result.handsFree &&
            !result.pending && result.status == "ended" && result.objectId == 601, "synthetic A/C linked order");
        link = new Link(5);
        link.Deliver();
        Check(!link.Game.Tick(link.Now + 151) && !link.Game.Busy && link.Game.AwaitingClear,
            "hand timeout cannot certify an empty hand");
        Check(!link.Game.Tick(link.Now + 201) && link.Game.State == Step.Aborted && link.Game.Count == 0 &&
            !link.Game.Dock.Result.handsFree && link.Game.Dock.Result.pending, "external dock timeout while held");
        link = new Link(5);
        link.Deliver();
        Check(!link.Game.Tick(link.Now + 151), "lost source");
        var clear = link.Next("open", link.Game.Cup, 160);
        clear.explicitOpen = true;
        Check(link.Read(clear) && !link.Game.AwaitingClear, "new empty hand observation");
    }

    static void Main(string[] args)
    {
        output = args.Length > 0 ? args[0] : null;
        DockChecks.Run();
        Console.WriteLine("PASS DockChecks.Run (synthetic permit suite)");
        Matrix();
        Console.WriteLine($"PASS {paths}/18 synthetic paths, layouts Clear/Side/Blocked, hands 0/1, seeds 73/74/75");
        Obstruction();
        Boundaries();
        Failures();
        Ownership();
        Levels();
        ParkedOrders();
        Console.WriteLine($"PASS breakfast levels 0-5, {assertions} assertions including input and event checks (excludes DockChecks)");
        int before = assertions;
        ExternalFacts();
        Console.WriteLine($"PASS BreakfastFacts, {assertions - before} assertions (synthetic external and linked frames)");
    }
}
