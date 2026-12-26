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

    static void Main(string[] args)
    {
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
        Console.WriteLine(steps + " shared steps, 128 seeds, 15 transfer cases passed");
    }
}
