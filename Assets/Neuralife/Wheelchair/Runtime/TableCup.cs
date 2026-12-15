using UnityEngine;
using UnityEngine.InputSystem;

namespace Neuralife.Wheelchair
{
    // Desktop kinematic manipulation. No tracked hand, contact sensor or force inference.
    public sealed class TableCup
    {
        readonly WheelchairIndoor room;
        readonly SeatedDriver driver;
        readonly Transform cup, pad;
        readonly Vector3 spawn;
        readonly Bounds table;
        readonly float radius, halfHeight, padRadius;
        // The baked Elena grip fits a 22 mm handle, not the 70 mm cup body.
        // Grip centre 91 mm above the surface leaves the wrist above the table.
        static readonly Vector3 GripOffset = new Vector3(0,.046f,-.085f);
        const float Reach = .70f;
        TrialRecorder log;
        float lift;
        bool lifted;
        public bool Holding { get; private set; }
        public bool CanExit => !Holding;
        public string Status { get; private set; }
        public string Hint => $"Kinematic | {Status} | Drive locked\nMouse + hold left   E/Q +/-4cm   1/2/3 reset   C exit\n";

        public TableCup(WheelchairIndoor room, SeatedDriver driver)
        {
            this.room = room;
            this.driver = driver;
            cup = room.transform.Find("Cup reference");
            pad = room.transform.Find("Placement pad");
            spawn = cup.position;
            table = room.transform.Find("Table").GetComponent<Renderer>().bounds;
            var size = cup.GetComponent<Renderer>().bounds.extents;
            radius = size.x;
            halfHeight = size.y;
            padRadius = pad.GetComponent<Renderer>().bounds.extents.x;
        }

        // Small side handle on the reference cylinder, visual only. Leave the
        // original tabletop and all collision filters intact for older trials.
        void AddHandle()
        {
            void Part(PrimitiveType shape, string name, Vector3 offset, Vector3 scale)
            {
                var part = GameObject.CreatePrimitive(shape);
                part.name = name;
                part.GetComponent<Collider>().enabled = false;
                part.GetComponent<Renderer>().sharedMaterial = cup.GetComponent<Renderer>().sharedMaterial;
                part.transform.position = cup.position + offset;
                part.transform.localScale = scale;
                part.transform.SetParent(cup,true);
            }
            Part(PrimitiveType.Cube,"Handle base",new Vector3(0,-.039f,-.06f),new Vector3(.016f,.01f,.064f));
            Part(PrimitiveType.Cylinder,"Cup grip",new Vector3(0,.014f,GripOffset.z),new Vector3(.022f,.058f,.022f));
        }

        internal void Enter(TrialRecorder recorder)
        {
            log = recorder;
            if (!cup.Find("Cup grip")) AddHandle();
            driver.Release();
            Status = "Aim at cup";
        }

        internal void Exit(bool interrupted)
        {
            if (Holding) Finish(interrupted ? "interrupted" : "cancelled");
            driver.Release();
            log = null;
        }

        void Record(string kind, string reason)
        {
            var p = cup.position;
            log?.Event(kind,System.FormattableString.Invariant(
                $"{reason};mode=kinematic;x_m={p.x:F4};y_m={p.y:F4};z_m={p.z:F4}"),"Elena_R/Cup");
        }

        float PadDistance(Vector3 p) => Vector2.Distance(new Vector2(p.x,p.z),new Vector2(pad.position.x,pad.position.z));
        float RestY(Vector3 p) => (PadDistance(p) < padRadius + radius ?
            pad.GetComponent<Renderer>().bounds.max.y : table.max.y) + halfHeight;

        void Finish(string outcome)
        {
            var p = cup.position;
            // No dynamics: an early release settles vertically at the last legal footprint.
            cup.position = new Vector3(p.x,RestY(p),p.z);
            Status = outcome;
            Record(outcome == "placed" ? "cup_placed" : "cup_failed",outcome);
            Holding = lifted = false;
            lift = 0;
            driver.ReachCup(cup.position + GripOffset,false);
        }

        internal bool Poll(Camera camera, Mouse mouse, Keyboard keys)
        {
            if (!room.AtTable || !room.Task.Docked || room.Authorized || mouse == null ||
                !camera.pixelRect.Contains(mouse.position.ReadValue())) return false;
            bool held = mouse.leftButton.isPressed;
            bool pressed = mouse.leftButton.wasPressedThisFrame && held;
            if (Holding && !held)
            {
                Finish(!lifted ? "not_lifted" : lift > .001f ? "dropped" :
                    PadDistance(cup.position) + radius <= padRadius ? "placed" : "off_pad");
                return true;
            }
            if (!Holding && !held && (keys.digit1Key.wasPressedThisFrame || keys.digit2Key.wasPressedThisFrame ||
                                      keys.digit3Key.wasPressedThisFrame))
            {
                int slot = keys.digit1Key.wasPressedThisFrame ? 1 : keys.digit3Key.wasPressedThisFrame ? -1 : 0;
                cup.position = spawn + Vector3.forward*(slot*.09f);
                Status = "Aim at cup";
                Record("cup_reset",slot == 1 ? "left" : slot == -1 ? "right" : "center");
            }

            var ray = camera.ScreenPointToRay(mouse.position.ReadValue());
            var plane = new Plane(Vector3.up,spawn);
            bool hit = plane.Raycast(ray,out float distance);
            Vector3 target = ray.GetPoint(distance);
            // Point at the visible pad surface, even while the cup is elevated.
            if (Holding && new Plane(Vector3.up,pad.position).Raycast(ray,out float padHit) &&
                PadDistance(ray.GetPoint(padHit)) <= padRadius)
                target = ray.GetPoint(padHit);
            if (pressed) Record("cup_attempt","press");
            if (Holding)
            {
                if (keys.eKey.wasPressedThisFrame) lift = Mathf.Min(.12f,lift+.04f);
                if (keys.qKey.wasPressedThisFrame) lift = Mathf.Max(0,lift-.04f);
                if (!lifted) target = cup.position; // No sliding the cup to the pad without lifting.
            }
            target.y = RestY(target) + lift;
            var grip = target + GripOffset;
            // Same assumed shoulder and reach as Design/Wheelchair/reach_check.py.
            Vector3 shoulder = room.Axle.TransformPoint(new Vector3(.18f,1.04f,0));
            bool reachable = hit && target.x >= table.min.x + radius && target.x <= table.max.x - radius &&
                grip.z >= table.min.z + .012f && target.z <= table.max.z - radius &&
                (target-shoulder).sqrMagnitude <= Reach*Reach && (grip-shoulder).sqrMagnitude <= Reach*Reach;
            if (!reachable)
            {
                if (Holding || pressed) Finish("out_of_reach");
                driver.Release();
                return true;
            }

            if (pressed && !Holding)
            {
                if (Vector3.Distance(target,cup.position) > radius)
                {
                    Status = "missed";
                    Record("cup_failed",Status);
                }
                else
                {
                    Holding = true;
                    Status = "held";
                    Record("cup_held","near_press");
                    grip = cup.position + GripOffset;
                }
            }
            else if (Holding)
            {
                cup.position = target;
                if (!lifted && lift >= .03f)
                {
                    lifted = true;
                    Status = "lifted";
                    Record("cup_lifted",Status);
                }
                if (lifted && lift <= .001f) Status = "lowered";
            }
            driver.ReachCup(grip,Holding);
            return true;
        }
    }
}
