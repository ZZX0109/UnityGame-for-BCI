using System;

namespace GooseCove.Sorting
{
    public enum GooseInput { Mouse, ControllerRay, PinchPractice, ExternalHold }
    public enum GoosePurpose { Practice, Assessment }

    // One input stream per round. No Unity calls or implicit world time in this class.
    public sealed class GooseSession
    {
        public readonly GooseRound Board = new GooseRound();
        public GooseInput Input { get; private set; }
        public GoosePurpose Purpose { get; private set; }
        public bool Practice => Purpose == GoosePurpose.Practice;
        public bool Eligible => Practice || (Purpose == GoosePurpose.Assessment &&
            Course?.Policy == GoosePolicy.Fixed && Course.Side != GooseSide.Either &&
            (Input == GooseInput.ControllerRay || Input == GooseInput.ExternalHold));
        public long Epoch { get; private set; }
        public int Held { get; private set; } = -1;
        public int Hand { get; private set; } = -1;
        public bool Lifted { get; private set; }
        public bool Entered { get; private set; }
        public long Ticket { get; private set; }
        // Keep these through release for the terminal store or automatic-return event.
        public int Observations { get; private set; }
        public float PeakRise { get; private set; }
        public double LargestGap { get; private set; }
        public int Attempts { get; private set; }
        public int Interruptions { get; private set; }
        public int Stores { get; private set; }
        public int Undos { get; private set; }
        public int Hints { get; private set; }
        public float RequiredLift { get; private set; }
        public const double GapLimit = .15;
        double last;
        long previous;
        public bool IsCarry => Input == GooseInput.PinchPractice || Input == GooseInput.ExternalHold;

        public GooseCourse Course { get; private set; }

        public void Reset(GooseInput input, float lift, GooseCourse course = null,
                          GoosePurpose purpose = GoosePurpose.Practice)
        {
            if ((uint)input > (uint)GooseInput.ExternalHold || (uint)purpose > (uint)GoosePurpose.Assessment)
                throw new ArgumentOutOfRangeException();
            if (!Finite(lift) || lift <= 0) throw new ArgumentOutOfRangeException(nameof(lift));
            Cancel();
            Epoch++;
            previous = 0;
            Input = input;
            Purpose = purpose;
            RequiredLift = lift;
            Interruptions = Attempts = Stores = Undos = Hints = 0;
            Course = course;
            Board.Reset(course?.Goal ?? GooseRound.TypeCount);
        }

        public int Hint()
        {
            if (!Practice || Held >= 0 || Board.Full || Board.Won) return -1;
            int target = GooseRound.TypeOf(Board.Slot(Board.SlotCount - 1));
            int seen = 0;
            for (int i = 0; i < Board.SlotCount; i++)
            {
                int type = GooseRound.TypeOf(Board.Slot(i));
                if ((seen & (1 << type)) != 0) { target = type; break; }
                seen |= 1 << type;
            }
            // With six distinct singles, any next choice would fill the tray.
            if (seen == (1 << GooseRound.TypeCount) - 1) return -1;
            for (int id = 0; id < GooseRound.Size; id++)
                if (Board.CanTake(id) && (target < 0 || GooseRound.TypeOf(id) == target))
                {
                    Hints++;
                    return id;
                }
            return -1;
        }

        public int Undo()
        {
            if (!Practice || Held >= 0) return -1;
            int item = Board.Undo();
            if (item >= 0) Undos++;
            return item;
        }

        bool NewAction(long epoch, long ticket, int id)
        {
            if (!Eligible || epoch != Epoch || ticket <= previous) return false;
            previous = ticket;
            return Held < 0 && Board.CanTake(id);
        }

        public GooseResult Tap(long epoch, long ticket, int id, int hand = -1)
        {
            if (IsCarry || !NewAction(epoch, ticket, id)) return GooseResult.Rejected;
            if (Course != null && Course.Side != GooseSide.Either &&
                (Input == GooseInput.Mouse || !Course.Allows(hand))) return GooseResult.Rejected;
            Attempts++;
            Stores++;
            return Board.Store(id);
        }

        public bool Begin(long epoch, long ticket, int id, int hand, double time, bool tracked,
                          bool confirmed, bool insideTray)
        {
            if (!IsCarry || !NewAction(epoch, ticket, id) || hand < 0 || hand > 1 ||
                (Course != null && !Course.Allows(hand)) || !tracked || !confirmed || insideTray || !Finite(time) || time < 0) return false;
            Attempts++;
            Held = id;
            Hand = hand;
            Ticket = ticket;
            Observations = 0;
            PeakRise = 0;
            LargestGap = 0;
            last = time;
            return true;
        }

        public bool Current(long epoch, long ticket, int id)
            => Held >= 0 && Epoch == epoch && Ticket == ticket && Held == id;

        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        bool Fresh(double now) => Finite(now) && now >= last && now - last <= GapLimit;

        // Use receipt times on the same monotonic clock, never a render frame counter.
        public bool Sample(long epoch, long ticket, int id, int hand, double now,
                           float bottomRise, bool insideTray, bool tracked, bool supported)
        {
            if (!Current(epoch, ticket, id)) return false;
            if (Hand != hand || !Fresh(now) || !Finite(bottomRise) || !tracked || !supported)
            {
                Cancel();
                return false;
            }
            LargestGap = Math.Max(LargestGap, now - last);
            Observations++;
            last = now;
            // Sliding into the tray then lifting inside it is not a valid transfer.
            if (!insideTray) PeakRise = Math.Max(PeakRise, bottomRise);
            if (!insideTray && bottomRise >= RequiredLift) Lifted = true;
            Entered = Lifted && insideTray;
            return true;
        }

        public GooseResult Release(long epoch, long ticket, int id, int hand, double now,
                                    bool insideTray, bool tracked, bool explicitOpen)
        {
            if (!Current(epoch, ticket, id)) return GooseResult.Rejected;
            bool valid = Hand == hand && Fresh(now) && Entered && insideTray && tracked && explicitOpen;
            if (valid) LargestGap = Math.Max(LargestGap, now - last);
            Clear();
            if (!valid)
            {
                Interruptions++;
                return GooseResult.Rejected;
            }
            Stores++;
            return Board.Store(id);
        }

        public bool Expire(double now)
        {
            if (Held < 0 || Fresh(now)) return false;
            Cancel();
            return true;
        }

        public void Cancel()
        {
            if (Held >= 0) Interruptions++;
            Clear();
        }

        public void Invalidate()
        {
            Cancel();
            Epoch++;
            previous = 0;
        }

        void Clear()
        {
            Held = Hand = -1;
            Ticket = 0;
            Lifted = Entered = false;
        }

        // Swap cells, not object identities. Prefer an empty foreground cell;
        // preserve a bijection even on a full board and after undo.
        public int RetryNear(int id, int[] cells)
        {
            if (!Practice || Course == null || Held >= 0 || !IsCarry || !Board.CanTake(id)) return -1;
            int best = id;
            float Rank(int i) => Course.Z(cells[i]) + .12f * Math.Abs(Course.X(cells[i]) - Course.TrayX);
            for (int i = 0; i < Course.Count; i++)
            {
                if (Rank(i) >= Rank(id)) continue;
                bool empty = Board.Place(i) != GoosePlace.Table;
                bool bestEmpty = Board.Place(best) != GoosePlace.Table;
                if (best == id || (empty && !bestEmpty) || (empty == bestEmpty && Rank(i) < Rank(best)))
                    best = i;
            }
            if (best == id) return -1;
            int prior = cells[id];
            cells[id] = cells[best];
            cells[best] = prior;
            return best;
        }

        // All objects are simultaneously accessible, with three of each kind.
        public static int[] Layout(int seed, int count = GooseRound.Size)
        {
            if (count < 1 || count > GooseRound.Size) throw new ArgumentOutOfRangeException(nameof(count));
            var rng = new Random(seed);
            var ids = new int[GooseRound.Size];
            for (int i = count; i < ids.Length; i++) ids[i] = i;
            for (int i = 0; i < count; i++)
            {
                int slot = rng.Next(i + 1);
                ids[i] = ids[slot];
                ids[slot] = i;
            }
            return ids;
        }
    }
}
