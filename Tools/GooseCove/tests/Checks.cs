using System;
using System.IO;
using System.Linq;
using GooseCove.Sorting;

class Checks
{
    static void Require(bool condition, string note)
    {
        if (!condition) throw new Exception(note);
    }

    // Per type: 0, 1 or 2 in the tray, or 3 for an already cleared group.
    // Cover each reachable count vector in one canonical order, not every permutation.
    static int VerifyHintRecovery()
    {
        var session = new GooseSession();
        int checkedStates = 0;
        for (int pattern = 0; pattern < 1 << (2 * GooseRound.TypeCount); pattern++)
        {
            int slots = 0;
            for (int i = 0; i < GooseRound.TypeCount; i++)
                slots += ((pattern >> (2 * i)) & 3) % GooseRound.Copies;
            if (slots > GooseRound.Capacity) continue;
            session.Reset(GooseInput.Mouse, .025f);
            long seq = 1;
            // Clear completed triples first, so the construction never overfills the tray.
            for (int pass = 0; pass < 2; pass++)
            for (int type = 0; type < GooseRound.TypeCount; type++)
            {
                int count = (pattern >> (2 * type)) & 3;
                if ((count == GooseRound.Copies) != (pass == 0)) continue;
                for (int j = 0; j < count; j++)
                    Require(session.Tap(session.Epoch, seq++, GooseRound.Copies * type + j)
                        != GooseResult.Rejected, "cannot build tray " + pattern);
            }
            Require(session.Board.SlotCount == slots, "tray count " + pattern);
            // Allow a full tray to back out, but fail if the hint undoes its own progress.
            for (int step = 0; !session.Board.Won && step < 30; step++)
            {
                int id = session.Hint();
                if (id < 0)
                    Require(session.Undo() >= 0, "missing hint or undo " + pattern);
                else
                    Require(session.Tap(session.Epoch, seq++, id) != GooseResult.Rejected,
                        "unavailable hint " + pattern);
            }
            Require(session.Board.Won && session.Board.SlotCount == 0, "hint loop " + pattern);
            checkedStates++;
        }
        Require(checkedStates == 3787, "unexpected tray coverage");
        return checkedStates;
    }

    static GooseCourse Course(int level, GooseSide side = GooseSide.Either, float limit = .34f)
        => new GooseCourse(GoosePolicy.Adaptive, side, level, .46f, .101f, .025f, limit, .17f, .65f, .17f);

    static int VerifyCourses()
    {
        int trials = 0;
        var s = new GooseSession();
        for (int level = 1; level <= 3; level++)
        foreach (GooseSide side in Enum.GetValues(typeof(GooseSide)))
        {
            var course = Course(level, side);
            Require(course.Fits(.084f), "reachable course");
            Require(!Course(level, side, .05f).Fits(.084f), "reject narrow reach");
            Require(!course.Inside(0, -.01f, 0) && !course.Inside(float.NaN, 0, 0) &&
                !course.Inside(.1f, .25f, 0) && !course.Inside(.1f, .04f, -.42f), "guard extents");
            for (int i = 0; i < course.Count; i++)
            {
                Require(course.Inside(course.X(i), course.Y(i) + .1f, course.Z(i)), "target");
                if (level > 1 && i >= course.Columns)
                    Require(course.Y(i) > course.Y(i - course.Columns), "riser");
            }
            int hand = side == GooseSide.Right ? 1 : 0;
            for (int seed = 0; seed < 128; seed++)
            {
                var cells = GooseSession.Layout(seed, course.Count);
                Require(cells.Distinct().Count() == 18 && cells.Take(course.Count).All(c => c < course.Count),
                    "hidden toys cannot displace visible cells");
                s.Reset(GooseInput.ControllerRay, course.Lift, course);
                if (course.Count < 18) Require(!s.Board.CanTake(course.Count), "hidden");
                if (side != GooseSide.Either)
                    Require(s.Tap(s.Epoch, 1, 0, 1-hand) == GooseResult.Rejected, "wrong ray");
                long next = 2;
                foreach (int id in cells.Take(course.Count).OrderBy(i => i))
                    Require(s.Tap(s.Epoch, next++, id, hand) != GooseResult.Rejected, "course store");
                Require(s.Board.Won && s.Board.Groups == 2 * level, "goal");
                Require(course.Next(s, false) == Math.Min(3, level + 1), "progress");
                Require(course.Next(s, true) == level, "sensor break must not raise level");
                trials++;
            }
            s.Reset(GooseInput.PinchPractice, course.Lift, course);
            var retry = GooseSession.Layout(72, course.Count);
            int far = Array.IndexOf(retry, course.Count - 1);
            int old = retry[far];
            Require(s.RetryNear(far, retry) >= 0 && course.Z(retry[far]) < course.Z(old), "return closer");
            Require(retry.Distinct().Count() == 18 && s.Stores == 0 && s.Attempts == 0, "assistance only");
            Require(s.RetryNear(far, retry) < 0, "no second move");
            if (side != GooseSide.Either)
                Require(!s.Begin(s.Epoch, 1, 0, 1-hand, 0, true, true, false), "wrong side hold");
            for (int i = 0; i < 3; i++)
            {
                Require(s.Begin(s.Epoch, i + 2, 0, hand, i, true, true, false), "retry");
                s.Cancel();
            }
            Require(course.Next(s, false) == Math.Max(1, level - 1), "reduce");
            Require(course.Next(s, true) == level, "tracking failures must not lower level");
        }
        var narrow = Course(2, GooseSide.Either, .18f);
        Require(narrow.Fits(.084f) && !Course(3, narrow.Side, narrow.LimitX).Fits(.084f), "bounded upgrade");
        return trials;
    }

    static void VerifyClock()
    {
        var c = new GooseFrameClock();
        c.Reset(5, 10);
        Require(c.Accept(5, 10, .01, .02) == GooseSample.Lost, "stale on reset");
        Require(c.Accept(5, 11, .02, .03) == GooseSample.Fresh, "new");
        Require(c.Accept(5, 11, .02, .04) == GooseSample.Reused, "no scoring on reuse");
        Require(c.Accept(5, 11, .02, .07) == GooseSample.Lost, "expiry");
        Require(c.Accept(5, 12, .10, .09) == GooseSample.Lost, "future");
        Require(c.Accept(5, 13, .11, .12) == GooseSample.Fresh, "resumed");
        Require(c.Accept(5, 14, .08, .12) == GooseSample.Lost, "clock reversal");
        Require(c.Accept(6, 15, .13, .14) == GooseSample.Lost, "epoch");
        Require(c.Accept(6, 16, .15, .15) == GooseSample.Fresh, "new epoch");
        Require(c.Accept(6, 17, .23, .24) == GooseSample.Lost, "stall");
        Require(c.Accept(6, 18, double.NaN, .25) == GooseSample.Lost, "NaN");
        Require(c.Accept(6, 17, .25, .25) == GooseSample.Lost, "reordered");
    }

    static void VerifyAssessment()
    {
        var s = new GooseSession();
        var fixedCourse = new GooseCourse(GoosePolicy.Fixed, GooseSide.Left, 3,
            .46f, .101f, .025f, .34f, .17f, .65f, .17f);
        foreach (GooseInput input in Enum.GetValues(typeof(GooseInput)))
        {
            s.Reset(input, .025f, Course(3, GooseSide.Left), GoosePurpose.Assessment);
            Require(!s.Eligible && !s.Begin(s.Epoch, 1, 0, 0, 0, true, true, false) &&
                    s.Tap(s.Epoch, 2, 0, 0) == GooseResult.Rejected, "adaptive assessment");
            s.Reset(input, .025f, fixedCourse, GoosePurpose.Assessment);
            Require(s.Eligible == (input == GooseInput.ControllerRay || input == GooseInput.ExternalHold),
                    "assessment channel");
        }
        s.Reset(GooseInput.ControllerRay, .025f, fixedCourse, GoosePurpose.Assessment);
        foreach (int i in new [] {0,1,3,4,6,7,9})
            Require(s.Tap(s.Epoch, i+1, i, 0) == GooseResult.Stored, "fill assessment");
        Require(s.Board.Full && s.Undo() == -1 && s.Hint() == -1 &&
                s.Tap(s.Epoch, 15, 2, 0) == GooseResult.Rejected, "full assessment is terminal");
        s.Reset(GooseInput.ExternalHold, .025f, fixedCourse, GoosePurpose.Assessment);
        var cells = GooseSession.Layout(42);
        int id = Array.IndexOf(cells, 17);
        Require(s.Hint() == -1 && s.RetryNear(id, cells) == -1 && cells[id] == 17, "no assistance");
        Require(s.Begin(s.Epoch, 1, id, 0, 0, true, true, false), "hold");
        Require(!s.Sample(s.Epoch, 1, id, 0, .02, .04f, false, false, true), "tracking loss");
        Require(s.Release(s.Epoch, 1, id, 0, .03, true, true, true) == GooseResult.Rejected &&
                s.Attempts == 1 && s.Interruptions == 1 && s.Stores == 0, "no credit on loss");
        Require(s.Begin(s.Epoch, 2, id, 0, .1, true, true, false), "new hold");
        Require(s.Sample(s.Epoch, 2, id, 0, .14, .03f, false, true, true) &&
                s.Sample(s.Epoch, 2, id, 0, .19, .1f, true, true, true), "carry");
        Require(s.Release(s.Epoch, 2, id, 0, .27, true, true, true) == GooseResult.Stored &&
                s.Undo() == -1 && s.Hints == 0 && s.Undos == 0, "assessment store");
        Require(s.Observations == 2 && s.PeakRise == .03f && Math.Abs(s.LargestGap - .08) < 1e-9,
                "only outside rise, include release gap");
        s.Reset(GooseInput.ExternalHold, .025f, fixedCourse);
        Require(s.Practice && s.Hint() >= 0 && s.RetryNear(id, cells) >= 0, "practice restored");
    }

    static void Main(string[] args)
    {
        VerifyAssessment();
        Console.WriteLine("Purpose, assistance, recovery, transfer evidence and full-tray checks passed");
        VerifyClock();
        Console.WriteLine(VerifyCourses() + " course trials and W02 clock checks passed");
        var board = new GooseRound();
        int steps = 0;
        foreach (string line in File.ReadLines(args[0]).Skip(1))
        {
            string operation = line.Split('\t')[0];
            GooseResult result;
            if (operation == "reset") { board.Reset(); result = GooseResult.Reset; }
            else if (operation == "undo") result = board.Undo() < 0 ? GooseResult.Rejected : GooseResult.Undone;
            else result = board.Store(int.Parse(operation));
            string tray = string.Concat(Enumerable.Range(0, board.SlotCount).Select(i => GooseRound.TypeOf(board.Slot(i))));
            int count = Enumerable.Range(0, 18).Count(id => board.Place(id) == GoosePlace.Table);
            string actual = string.Join("\t", operation, result, tray.Length == 0 ? "-" : tray,
                board.Groups, count, board.Won ? "won" : board.Full ? "full" : "open");
            Require(line == actual, line + " vs " + actual);
            steps++;
        }
        var s = new GooseSession();
        s.Reset(GooseInput.Mouse, .025f);
        long ticket = 0;
        foreach (var id in new [] { 0, 1, 3, 6, 9, 12 }) s.Tap(s.Epoch, ++ticket, id);
        Require(s.Hint() == 2, "choose pair before last singleton");
        s.Reset(GooseInput.Mouse, .025f);
        foreach (var id in new [] { 0, 3, 6, 9, 12, 15 }) s.Tap(s.Epoch, ++ticket, id);
        Require(s.Hint() == -1 && s.Undo() == 15 && s.Hint() >= 0, "recover six singles");
        for (int seed = 0; seed < 128; seed++)
        {
            int[] ids = GooseSession.Layout(seed);
            Require(ids.Distinct().Count() == 18 && ids.All(GooseRound.Valid), "permutation");
            Require(GooseSession.Layout(seed).SequenceEqual(ids), "repeatable layout");
            s.Reset(GooseInput.ControllerRay, .025f);
            s.Tap(s.Epoch, 1, ids[0]);
            for (int next = 2; next <= 18; next++)
                Require(s.Tap(s.Epoch, next, s.Hint()) != GooseResult.Rejected, "hint");
            Require(s.Board.Won && s.Board.SlotCount == 0, "six groups");
        }
        s.Reset(GooseInput.Mouse, .025f);
        Require(s.Tap(s.Epoch, 1, 0) == GooseResult.Stored && s.Undo() == 0, "tap");
        Require(s.Tap(s.Epoch, 1, 0) == GooseResult.Rejected, "replay after undo");
        for (int n = 0; n <= 14; n++)
        {
            s.Reset(GooseInput.ExternalHold, .025f);
            long e = s.Epoch;
            Require(!s.Begin(e-1, 1, 0, 0, 0, true, true, false), "old round");
            Require(!s.Begin(e, 1, 0, 0, 0, true, false, false), "no hold");
            Require(!s.Begin(e, 2, 0, 0, 0, true, true, true), "started inside tray");
            Require(s.Tap(e, 3, 0) == GooseResult.Rejected, "no tap in carry");
            Require(s.Begin(e, 4, 0, 0, 0, true, true, false), "start");
            s.Sample(e, 4, 0, n == 1 ? 1 : 0, .05, n == 2 ? .024f : n == 3 ? float.NaN : .025f,
                n == 4, n != 5, n != 6);
            s.Sample(e, 4, 0, 0, n == 7 ? .21 : n == 8 ? .01 : .10, .02f, n != 9, true, true);
            if (n == 10) s.Cancel();
            if (n == 11) Require(s.Expire(.251), "timeout");
            if (n == 12) s.Reset(GooseInput.PinchPractice, .025f);
            var result = s.Release(e, 4, 0, 0, .12, n != 13, true, n != 14);
            Require(result == (n == 0 ? GooseResult.Stored : GooseResult.Rejected), "carry case " + n);
            Require(s.Release(e, 4, 0, 0, .12, true, true, true) == GooseResult.Rejected, "duplicate release");
            Require(s.Board.SlotCount == (n == 0 ? 1 : 0) && s.Held < 0, "end");
        }
        Console.WriteLine(steps + " shared steps, 128 seeds, 15 transfer cases, " +
            VerifyHintRecovery() + " tray count configurations passed");
    }
}
