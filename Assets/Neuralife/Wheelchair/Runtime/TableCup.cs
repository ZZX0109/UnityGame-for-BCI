using UnityEngine;
using UnityEngine.InputSystem;

namespace Neuralife.Wheelchair
{
    // One input path for physical carrying and the old kinematic archives.
    public sealed class TableCup
    {
        readonly WheelchairIndoor room;
        readonly SeatedDriver driver;
        readonly Transform cup, pad;
        readonly Vector3 spawn, originalPad;
        readonly Color originalColor;
        public Transform[] Options { get; private set; }
        public int SelectedSlot { get; private set; }
        public int Attempt { get; private set; }
        int cue;
        Plane carryPlane;
        bool awaitingSelection;
        public bool Guided => Attempt != 0;
        public bool AwaitingSelection => awaitingSelection;
        public string SelectionHint { get; private set; }
        internal string LinkFields => Guided ? ";attempt="+Attempt+";target="+SelectedSlot+";pad=teal" : "";
        internal static int BodyId(int slot) => slot switch {
            1 => 403, 2 => 404, 3 => 405, _ => throw new System.ArgumentOutOfRangeException(nameof(slot))
        };
        readonly Bounds table;
        readonly float radius, halfHeight, padRadius;
        // The baked Elena grip fits a 22 mm handle, not the 70 mm cup body.
        // Grip centre 91 mm above the surface leaves the wrist above the table.
        internal static readonly Vector3 GripOffset = new Vector3(0,.046f,-.085f);
        TrialRecorder log;
        string slot = "center";
        int liftSteps;
        bool lifted, carried;
        PhysicalCup physics;
        bool legacyHolding;
        string legacyStatus;
        public bool Holding { get => physics ? physics.Bound : legacyHolding; private set => legacyHolding = value; }
        public bool CanExit => physics ? !physics.Busy : !Holding;
        public string Status { get => physics ? physics.Status : legacyStatus; private set => legacyStatus = value; }
        internal float Radius => radius;
        internal void Step(float dt) { if (physics) physics.Step(dt); }
        public string Hint => physics ? physics.Hint : $"Kinematic | {Status} | Drive locked\nMouse + hold left   E/Q +/-4cm   1/2/3 reset   C exit\n";

        public TableCup(WheelchairIndoor room, SeatedDriver driver)
        {
            this.room = room;
            this.driver = driver;
            cup = room.transform.Find("Cup reference");
            pad = room.transform.Find("Placement pad");
            spawn = cup.position;
            originalPad = pad.position;
            originalColor = cup.GetComponent<Renderer>().material.color;
            table = room.transform.Find("Table").GetComponent<Renderer>().bounds;
            var size = cup.GetComponent<Renderer>().bounds.extents;
            radius = size.x;
            halfHeight = size.y;
            padRadius = pad.GetComponent<Renderer>().bounds.extents.x;
        }

        // The physical task adds colliders to this handle only when the user enters it.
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
            if (room.PhysicalTable)
            {
                if (!physics)
                {
                    // Copy the existing visual and handle before adding physics. The two
                    // neighbours reuse the same contact and grasp chain as the centre cup.
                    Options = new[] { Object.Instantiate(cup,cup.parent), cup, Object.Instantiate(cup,cup.parent) };
                    Options[0].name = "Cup left";
                    Options[2].name = "Cup right";
                    physics = cup.gameObject.AddComponent<PhysicalCup>();
                    physics.Configure(this,driver,pad);
                    Options[0].gameObject.SetActive(false);
                    Options[2].gameObject.SetActive(false);
                }
                if (Guided)
                {
                    SetLayout(false);
                    slot = "center";
                }
                physics.Enter(recorder);
            }
            driver.Release();
            Status = "Aim at cup";
        }

        static void Paint(Transform item,Color color)
        {
            foreach (var renderer in item.GetComponentsInChildren<Renderer>())
                renderer.material.color = color;
        }

        // Only reset unconstrained bodies on explicit task setup. The 150 mm
        // spacing clears each neighbouring handle. The pad is right of the row.
        void SetLayout(bool triple)
        {
            Attempt = SelectedSlot = cue = 0;
            awaitingSelection = false;
            SelectionHint = null;
            pad.position = triple ? new Vector3(2.05f,originalPad.y,4.13f) : originalPad;
            for (int i=0; i<Options.Length; ++i)
            {
                var item = Options[i];
                item.gameObject.SetActive(triple || item == cup);
                if (!item.gameObject.activeSelf) continue;
                Paint(item,triple ? TableChoice.Tint(i+1) : originalColor);
                Vector3 point = triple ? new Vector3(2.05f,spawn.y,4.44f+(1-i)*.15f) : spawn;
                PhysicalCup.ResetPose(item.GetComponent<Rigidbody>(),point);
            }
            physics.SelectCup(cup);
            Physics.SyncTransforms();
        }

        internal bool HitsOtherCup(Vector3 p)
        {
            foreach (var option in Options)
                if (option != Options[SelectedSlot-1] &&
                    Vector3.ProjectOnPlane(option.position-p,Vector3.up).sqrMagnitude <= radius*radius)
                    return true;
            return false;
        }

        bool Choose(TableCommand input)
        {
            if (!physics || !CanExit || !input.ValidChoice) return false;
            if (input.action == "choice_start")
            {
                if (awaitingSelection || input.attempt <= Attempt) return false;
                SetLayout(true);
                Attempt = input.attempt;
                cue = input.requested;
                awaitingSelection = true;
                log.Table(input);
                log.Event("choice_start","start;attempt="+Attempt+";requested="+cue+";pad=teal");
                return true;
            }
            if (!awaitingSelection || input.attempt != Attempt || input.requested != cue) return false;
            awaitingSelection = false;
            log.Table(input);
            if (input.reason == "confirmed")
            {
                SelectedSlot = input.selected;
                slot = SelectedSlot == 1 ? "left" : SelectedSlot == 2 ? "center" : "right";
                var selected = Options[SelectedSlot-1];
                physics.SelectCup(selected);
                // The pointer moves from the centre of the cup to the pad surface.
                // Project onto that plane continuously, avoiding a jump at the pad edge.
                Vector3 delta = selected.position - pad.position;
                carryPlane = new Plane(new Vector3(0,delta.z,-delta.y),pad.position);
                SelectionHint = "Take "+slot.ToUpperInvariant()+" cup to teal pad";
            }
            else SelectionHint = input.reason+"  |  choose again";
            log.Event("choice_end",input.reason+";attempt="+Attempt+";requested="+cue+
                ";selected="+input.selected+";assist="+input.assist+";candidate="+input.candidate+
                ";id="+(SelectedSlot==0 ? 0 : BodyId(SelectedSlot))+";pad=teal");
            return true;
        }

        internal void Exit(bool interrupted)
        {
            if (physics) physics.Exit();
            else if (Holding) Finish(interrupted ? "interrupted" : "cancelled");
            driver.Release();
            log = null;
        }

        void Record(string kind, string reason, string details = "")
        {
            var p = cup.position;
            log?.Event(kind,System.FormattableString.Invariant(
                $"{reason};mode={(physics?"physical":"kinematic")};x_m={p.x:F4};y_m={p.y:F4};z_m={p.z:F4}{details}"),"Elena_R/Cup");
        }

        float PadDistance(Vector3 p) => Vector2.Distance(new Vector2(p.x,p.z),new Vector2(pad.position.x,pad.position.z));
        internal float RestY(Vector3 p) => (PadDistance(p) < padRadius + radius ?
            pad.GetComponent<Renderer>().bounds.max.y : table.max.y) + halfHeight;

        void Finish(string outcome)
        {
            var p = cup.position;
            // No dynamics: an early release settles vertically at the last legal footprint.
            cup.position = new Vector3(p.x,RestY(p),p.z);
            Status = outcome;
            Record(outcome == "placed" ? "cup_placed" : "cup_failed",outcome);
            Holding = lifted = carried = false;
            liftSteps = 0;
            driver.ReachCup(cup.position + GripOffset,0);
        }

        internal bool OnPad(Vector3 p) => PadDistance(p) + radius <= padRadius;

        // Same shoulder assumption as Design/Wheelchair/reach_check.py. Check the
        // centre and the side grip together, both at acquisition and while moving.
        internal bool Reachable(Vector3 centre, float reach)
        {
            Vector3 shoulder = room.Axle.TransformPoint(new Vector3(.18f,1.04f,0));
            Vector3 grip = centre + GripOffset;
            return centre.x >= table.min.x + radius && centre.x <= table.max.x - radius &&
                grip.z >= table.min.z + .012f && centre.z <= table.max.z - radius &&
                (centre-shoulder).sqrMagnitude <= reach*reach && (grip-shoulder).sqrMagnitude <= reach*reach;
        }

        internal bool Poll(Camera camera, Mouse mouse, Keyboard keys)
        {
            if (mouse == null || !mouse.added || !mouse.enabled) return false;
            var pointer = mouse.position.ReadValue();
            if (!camera.pixelRect.Contains(pointer)) return false;
            var ray = camera.ScreenPointToRay(pointer);
            return Apply(new TableCommand {
                action = "pointer", pointer = pointer, origin = ray.origin, direction = ray.direction,
                reach = room.tableReachMetres,
                held = mouse.leftButton.isPressed, pressed = mouse.leftButton.wasPressedThisFrame && mouse.leftButton.isPressed,
                up = keys.eKey.wasPressedThisFrame, down = keys.qKey.wasPressedThisFrame,
                reset = keys.digit1Key.wasPressedThisFrame ? 1 : keys.digit2Key.wasPressedThisFrame ? 2 :
                    keys.digit3Key.wasPressedThisFrame ? 3 : 0
            });
        }

        internal bool Aim(Ray ray,out Vector3 target)
        {
            var aimPlane = Guided && Holding ? carryPlane : new Plane(Vector3.up,spawn);
            bool hit = aimPlane.Raycast(ray,out float distance);
            target = ray.GetPoint(distance);
            if (Holding && !Guided && new Plane(Vector3.up,pad.position).Raycast(ray,out float padHit) &&
                PadDistance(ray.GetPoint(padHit)) <= padRadius)
                target = ray.GetPoint(padHit);
            return hit;
        }

        internal bool Apply(TableCommand input)
        {
            if (!room.AtTable || room.Authorized) return false;
            if (input.IsChoice) return (room.Task.Docked || input.action == "choice_end") && Choose(input);
            if (!room.Task.Docked || awaitingSelection || !(input.reach > 0 && input.reach <= 2)) return false;
            // Failed confirmation never falls back to free grabbing. T starts a new layout.
            if (Guided && (SelectedSlot == 0 || Status == "placed")) return true;
            log?.Table(input);
            if (!physics && Holding && !input.held)
            {
                // At zero height the support locks the horizontal position. Unlike a
                // rigidbody the kinematic cup has no residual velocity after lowering.
                bool settled = OnPad(cup.position) && Mathf.Abs(cup.position.y-RestY(cup.position)) < .0001f;
                Finish(!lifted ? "not_lifted" : liftSteps > 0 ? "dropped" :
                    !settled ? "off_pad" : !carried ? "not_carried" : "placed");
                return true;
            }
            if (!Guided && CanExit && !input.held && input.reset >= 1 && input.reset <= 3)
            {
                slot = input.reset == 1 ? "left" : input.reset == 3 ? "right" : "center";
                Vector3 point = spawn + Vector3.forward*((2-input.reset)*.09f);
                if (physics) physics.ResetFreeCup(point);
                else cup.position = point;
                Status = "Aim at cup";
                Record("cup_reset",slot);
            }

            bool hit = Aim(input.Ray,out var target);
            if (physics)
            {
                physics.Input(input,hit,target,slot);
                return true;
            }

            bool pressed = !Holding && input.pressed && input.held;
            if (pressed) Record("cup_attempt","press",System.FormattableString.Invariant(
                $";slot={slot};hand=Right;input={(input.controller ? "controller" : "mouse")};reach_m={input.reach:R}"));
            bool airborne = liftSteps > 0;
            if (Holding)
            {
                if (input.up != input.down) liftSteps = Mathf.Clamp(liftSteps+(input.up ? 1 : -1),0,3);
                // The pick-up and final descent are vertical. Only a step entirely
                // above the table may move the cup laterally or count as transport.
                if (!airborne || liftSteps == 0) target = cup.position;
            }
            target.y = RestY(target) + liftSteps*.04f;
            bool near = pressed && Vector3.Distance(target,cup.position) <= radius;
            if (!hit || !Reachable(target,input.reach) || (near && !Reachable(cup.position,input.reach)))
            {
                if (Holding || pressed) Finish("out_of_reach");
                driver.Release();
                return true;
            }

            if (pressed)
            {
                if (!near)
                {
                    Status = "missed";
                    Record("cup_failed",Status);
                }
                else
                {
                    Holding = true;
                    Status = "held";
                    Record("cup_held","near_press");
                }
            }
            else if (Holding)
            {
                if (airborne && liftSteps > 0 && !OnPad(cup.position) && OnPad(target))
                    carried = true;
                cup.position = target;
                if (!airborne && liftSteps > 0)
                {
                    lifted = true;
                    Status = "lifted";
                    Record("cup_lifted",Status);
                }
                if (airborne && liftSteps == 0)
                {
                    if (!OnPad(target)) { Finish("off_pad"); return true; }
                    Status = "lowered";
                }
            }
            driver.ReachCup((Holding ? cup.position : target) + GripOffset,Holding ? 1 : 0);
            return true;
        }
    }
}
