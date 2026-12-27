using System;

namespace GooseCove.Sorting
{
    public enum GoosePolicy { Classic, Fixed, Adaptive }
    public enum GooseSide { Either, Left, Right }

    // Coordinates are in metres from the table origin. Reach bounds are measured
    // from the seated forward axis and the tabletop, not from the tracked hand.
    public sealed class GooseCourse
    {
        public readonly GoosePolicy Policy;
        public readonly GooseSide Side;
        public readonly int Level, Goal, Columns;
        public readonly float Reach, Spacing, Lift, LimitX, Near, Far, Ceiling;
        public float TrayZ => -Spacing - .117f;
        public float TrayX => Bias;
        float Bias => Level == 0 || Side == GooseSide.Either ? 0 : Side == GooseSide.Left ? -.04f : .04f;
        public int Count => Goal * GooseRound.Copies;
        public int Rows => Count / Columns;

        public GooseCourse(GoosePolicy policy, GooseSide side, int level, float reach, float spacing,
                           float lift, float limitX, float near, float far, float ceiling)
        {
            if ((uint)policy > 2 || (uint)side > 2 || level < 1 || level > 3)
                throw new ArgumentOutOfRangeException(nameof(level));
            Policy = policy;
            Side = side;
            Level = policy == GoosePolicy.Classic ? 0 : level;
            Goal = Level == 0 ? 6 : 2 * Level;
            Columns = Goal == 2 ? 3 : Goal;
            Reach = reach;
            Spacing = spacing;
            Lift = lift;
            LimitX = limitX;
            Near = near;
            Far = far;
            Ceiling = ceiling;
        }

        public bool Allows(int hand) => Side == GooseSide.Either ? hand == 0 || hand == 1 :
            Side == GooseSide.Left ? hand == 0 : hand == 1;
        public float X(int cell) => Bias + (cell % Columns - (Columns - 1) * .5f) * Spacing;
        public float Y(int cell) => .002f + (Level < 2 ? 0 : cell / Columns * (Level == 2 ? .012f : .024f));
        public float Z(int cell) => (cell / Columns - (Rows - 1) * .5f) * Spacing;
        public bool Inside(float x, float y, float z) =>
            Math.Abs(x) <= LimitX && Reach + z >= Near && Reach + z <= Far && y >= 0 && y <= Ceiling;

        public bool Fits(float size)
        {
            if (!(size >= .06f && size <= .096f && Spacing >= .09f && Spacing <= .119f &&
                  Reach >= .36f && Reach <= .7f && Lift >= .005f && Lift <= .1f)) return false;
            if (Level == 0) return true;
            if (!(LimitX > 0 && LimitX <= .5f && Near >= 0 && Far <= .85f && Near < Far &&
                  Ceiling > 0 && Ceiling <= .35f && Spacing >= size)) return false;
            // Leave room to lift at each home, and a 50 mm-wide landing area.
            if (!Inside(TrayX - .025f, .06f, TrayZ - .025f) ||
                !Inside(TrayX + .025f, .06f, TrayZ + .025f)) return false;
            for (int i = 0; i < Count; i++)
                if (!Inside(X(i), Y(i) + size * .32f + Lift, Z(i) + size * .01f)) return false;
            return true;
        }

        // Update on an explicit new round, never mid-transfer. Hardware breaks and
        // interruptions without enough observations carry no difficulty signal.
        public int Next(GooseSession s, bool trackingFault)
        {
            if (Policy != GoosePolicy.Adaptive || trackingFault || s.Attempts < 3) return Level;
            if (s.Interruptions * 3 >= s.Attempts || s.Hints + s.Undos >= 3)
                return Math.Max(1, Level - 1);
            if (s.Board.Won && s.Hints + s.Undos + s.Interruptions == 0)
                return Math.Min(3, Level + 1);
            return Level;
        }
    }
}
