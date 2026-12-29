using System.Collections.Generic;

namespace GooseCove.Sorting
{
    public enum GoosePlace { Table, Tray, Cleared, Hidden }
    public enum GooseResult { Rejected, Stored, Matched, Won, Undone, Reset }

    // Stable object IDs: type * 3 + copy. Each ID can move from the table only once
    // unless a successful undo puts it back. Removing triples preserves arrival order.
    public sealed class GooseRound
    {
        public const int TypeCount = 6, Copies = 3, Size = TypeCount * Copies, Capacity = 7;
        readonly GoosePlace[] places = new GoosePlace[Size];
        readonly List<int> slots = new List<int>(Capacity);
        public int SlotCount => slots.Count;
        public int Groups { get; private set; }
        public int Goal { get; private set; } = TypeCount;
        public bool Won => Groups == Goal;
        public bool Full => SlotCount == Capacity;
        public static bool Valid(int id) => id >= 0 && id < Size;
        public static int TypeOf(int id) => Valid(id) ? id / Copies : -1;
        public int Slot(int index) => index >= 0 && index < SlotCount ? slots[index] : -1;
        public GoosePlace Place(int id) => places[id];
        public bool CanTake(int id) => Valid(id) && !Won && !Full && places[id] == GoosePlace.Table;

        public GooseResult Store(int id)
        {
            if (!CanTake(id)) return GooseResult.Rejected;
            places[id] = GoosePlace.Tray;
            slots.Add(id);
            int type = TypeOf(id), count = 0;
            foreach (int item in slots)
                if (TypeOf(item) == type) count++;
            if (count < Copies) return GooseResult.Stored;
            for (int i = slots.Count - 1; i >= 0; --i)
            {
                int item = slots[i];
                if (TypeOf(item) != type) continue;
                places[item] = GoosePlace.Cleared;
                slots.RemoveAt(i);
            }
            Groups++;
            return Won ? GooseResult.Won : GooseResult.Matched;
        }

        public int Undo()
        {
            int id = Slot(SlotCount - 1);
            if (id < 0) return -1;
            slots.RemoveAt(SlotCount - 1);
            places[id] = GoosePlace.Table;
            return id;
        }

        public void Reset(int goal = TypeCount)
        {
            if (goal < 1 || goal > TypeCount) throw new System.ArgumentOutOfRangeException(nameof(goal));
            Goal = goal;
            System.Array.Clear(places, 0, Size);
            for (int i = Goal * Copies; i < Size; i++) places[i] = GoosePlace.Hidden;
            slots.Clear();
            Groups = 0;
        }
    }
}
