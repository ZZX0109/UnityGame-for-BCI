using System;

namespace GooseCove.Workshop
{
    // Table-local metres, +Y up, +Z away from the participant.
    [Serializable]
    public struct Point
    {
        public float x, y, z;
        public Point(float x, float y, float z) { this.x=x; this.y=y; this.z=z; }
        public static Point operator +(Point a, Point b) => new Point(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Point operator -(Point a, Point b) => new Point(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Point operator *(Point p, float f) => new Point(p.x*f, p.y*f, p.z*f);
        public float Dot(Point b) => x*b.x+y*b.y+z*b.z;
        public Point Cross(Point b) => new Point(y*b.z-z*b.y, z*b.x-x*b.z, x*b.y-y*b.x);
        public float Length => (float)Math.Sqrt(Dot(this));
        public bool Valid => Length < 10;
        public Point Planar => new Point(x, 0, z);
        public Point Unit => Length > 1e-6f ? this * (1 / Length) : default;
        public static readonly Point Right = new Point(1,0,0), Up = new Point(0,1,0), Front = new Point(0,0,1);
    }

    public enum Bench { Free, Door, Drawer, Dial, Press, Lid, Peg, Sort }
    public enum ToolAxis { X, Y, Z }

    [Serializable]
    public sealed class ToolSetup
    {
        public ToolAxis axis;
        public int direction = 1;
        public float start, travel, radius;
        public Point Axis => (axis == ToolAxis.X ? Point.Right : axis == ToolAxis.Y ? Point.Up : Point.Front) * direction;

        public static ToolSetup Preset(Bench task, bool alternate)
        {
            bool linear = task == Bench.Drawer || task == Bench.Sort || task == Bench.Peg || task == Bench.Press;
            return new ToolSetup {
                axis = task == Bench.Drawer || task == Bench.Sort || (task == Bench.Peg && alternate)
                    ? ToolAxis.Z : ToolAxis.Y,
                direction = linear ? -1 : 1,
                start = !alternate || task == Bench.Press || task == Bench.Peg || task == Bench.Lid ||
                    task == Bench.Sort ? 0 : linear ? .015f : 12,
                travel = task == Bench.Press ? .006f : task == Bench.Peg ? .036f :
                         linear ? .09f : task == Bench.Door ? 65 : 90,
                radius = task == Bench.Lid ? (alternate ? .022f : .027f) : .023f
            };
        }

        public void Validate(Bench task)
        {
            bool linear = task == Bench.Drawer || task == Bench.Sort || task == Bench.Peg || task == Bench.Press;
            float min = linear ? .004f : 15, max = linear ? .12f : 175;
            if ((uint)axis > 2 || (direction != 1 && direction != -1) ||
                !(radius >= .015f && radius <= .034f && start >= 0 && start < travel &&
                  travel >= min && travel <= max)) throw new ArgumentOutOfRangeException(nameof(travel));
        }
    }

    // Incremental motion is measured about the configured axis. The input for a lid
    // or peg is explicitly relative to the other hand's base, never world rotation.
    public sealed class ToolMotion
    {
        public readonly Bench Task;
        public readonly ToolSetup Setup;
        public float Value { get; private set; }
        public float RelativeDegrees { get; private set; }
        public float AxialM { get; private set; }
        public float LateralM => lateral.Length;
        public bool Done { get; private set; }
        public bool Unlocked { get; private set; }
        Point lateral;
        float prematureLift;

        public ToolMotion(Bench task, ToolSetup setup)
        {
            setup.Validate(task);
            Task = task;
            Setup = new ToolSetup { axis=setup.axis, direction=setup.direction, start=setup.start,
                travel=setup.travel, radius=setup.radius };
            Value = setup.start;
        }

        public void Release()
        {
            prematureLift = 0;
            if (!Done && (Task == Bench.Peg || Task == Bench.Press))
            {
                Value = Setup.start;
                lateral = default;
                AxialM = RelativeDegrees = 0;
            }
        }

        public string Step(Point delta, float angle, bool pressed, bool grasped, bool anchored, bool closing = false)
        {
            if (Done && Task != Bench.Sort) return null;
            if (!delta.Valid || !(Math.Abs(angle) <= 50) || delta.Length > .04f) return "jump";
            if (Task == Bench.Press)
            {
                if (grasped || !pressed) return "press_only";
            }
            else if (pressed || !grasped) return "grasp_required";
            if ((Task == Bench.Lid || Task == Bench.Peg) && !anchored) return "base_required";

            float axial = Setup.Axis.Dot(delta);
            float turn = angle * Setup.direction;
            if (Task == Bench.Peg || Task == Bench.Lid)
            {
                lateral += delta - Setup.Axis * axial;
                RelativeDegrees += turn;
                if (LateralM > .005f) return "off_axis";
            }
            if (Task == Bench.Peg)
            {
                if (Math.Abs(RelativeDegrees) > 8) return "peg_angle";
                // A rejection does not move the pin. The caller requires release
                // and a new approach before another insertion can start.
                AxialM += axial;
            }
            if (Task == Bench.Lid)
            {
                if (!Unlocked)
                {
                    prematureLift = Math.Max(0,prematureLift+axial);
                    if (prematureLift > .003f) return "lift_locked";
                }
                if (Unlocked)
                {
                    if (axial < -.002f) return "reverse";
                    AxialM = Math.Max(0, AxialM + axial);
                    if (AxialM < .025f) return null;
                    Done = true;
                    return "lid_lifted";
                }
            }
            bool rotation = Task == Bench.Door || Task == Bench.Dial || Task == Bench.Lid;
            float increment = rotation ? turn : axial;
            if (closing ? increment > 0 : increment < 0) return "reverse";
            if (increment == 0) return null;
            float value = Value + increment;
            if (value < -.00001f || value > Setup.travel + .00001f) return "over_limit";
            Value = Math.Max(0, Math.Min(Setup.travel, value));
            float tolerance = rotation ? 2 : Task == Bench.Press ? .0005f : .002f;
            if (closing ? Value > tolerance : Value < Setup.travel - tolerance) return null;
            Value = closing ? 0 : Setup.travel;
            if (Task == Bench.Lid)
            {
                Unlocked = true;
                return "unlocked";
            }
            Done = true;
            return Task == Bench.Press ? "pressed" : closing ? "closed" : "target";
        }
    }

    // Classification and release are different observations. Only a verified
    // release in the same pocket may consume an item, even after interruption.
    public sealed class DrawerOrder
    {
        public bool Open { get; private set; }
        public int Stored { get; private set; }
        public bool Complete { get; private set; }
        public bool CanClose => Stored == 7;
        readonly bool[] classified = new bool[3];
        public bool Placed(int id) => (Stored & (1<<id)) != 0;
        public void Interrupt() => Array.Clear(classified, 0, classified.Length);

        public string Rail(bool close)
        {
            if (Complete || Open == !close) return null;
            if (close && !CanClose) return "missing_items";
            Open = !close;
            Complete = close;
            return close ? "finished" : "drawer_open";
        }

        public string Place(int id, int pocket, bool lifted, bool release)
        {
            if (!Open || id < 0 || id >= 3 || Placed(id)) return "not_available";
            if (release)
            {
                bool confirmed = classified[id] && pocket == id && lifted;
                classified[id] = false;
                if (!confirmed) return "wrong_place";
                Stored |= 1 << id;
                return "put_back";
            }
            bool seen = pocket == id && lifted;
            bool changed = !classified[id] && seen;
            classified[id] = seen;
            return changed ? "classified" : null;
        }
    }
}
