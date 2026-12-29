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
        readonly Color originalColor, originalPadColor;
        readonly Vector3 padScale;
        Transform shelf;
        const float ShelfRise = .14f;
        public Transform[] Pads { get; private set; }
        public bool Multi { get; private set; }
        public bool Batch { get; private set; }
        // Occupancy is earned only by a verified release. Keep the original bodies
        // dynamic and compare them with their own settled poses on every step.
        readonly int[] placed = new int[3]; // pad -> cup slot (zero is empty)
        readonly Vector3[] settled = new Vector3[3];
        float maxDrift;
        bool disturbed;
        public int CompletedCount { get; private set; }
        public int PadOwner(int pad) => pad >= 1 && pad <= placed.Length && placed[pad-1]!=0 ?
            BodyId(placed[pad-1]) : 0;
        internal bool Available(int slot,bool pad) => !Batch || (!disturbed &&
            (pad ? PadOwner(slot)==0 && !physics.Occupied(slot) : System.Array.IndexOf(placed,slot)<0));

        internal bool CanChoose(bool batch)
        {
            if (AwaitingSelection || NeedsCorrection || physics && physics.Busy) return false;
            if (!Batch) return !Holding;
            return batch && !disturbed && CompletedCount<placed.Length &&
                (SelectedPad==0 || PadOwner(SelectedPad)==BodyId(SelectedSlot));
        }

        internal bool CanLower(Vector3 current,Vector3 goal)
        {
            int pad = PadAt(current);
            if (pad==0 || pad!=PadAt(goal)) return false;
            if (!Available(pad,true))
            {
                log.Event("tray_blocked","occupied;attempt="+Attempt+";pad="+PadName(pad)+";id="+PadOwner(pad));
                return false;
            }
            for (int i=0; i<placed.Length; ++i)
            {
                if (placed[i]==0) continue;
                // Account for both the handle and the body on neighbouring pads.
                var offset = Options[placed[i]-1].position-goal;
                if (Mathf.Abs(offset.z) < Mathf.Abs(GripOffset.z)+.011f+radius+.002f &&
                    Mathf.Abs(offset.x) < radius*2) return false;
            }
            return true;
        }

        internal bool CheckPlaced()
        {
            if (disturbed) return false;
            for (int i=0; i<placed.Length; ++i)
            {
                if (placed[i]==0) continue;
                var previous = Options[placed[i]-1].GetComponent<Rigidbody>();
                maxDrift = Mathf.Max(maxDrift,Vector3.Distance(previous.position,settled[i]));
                if (maxDrift <= .005f && physics.StableOn(previous,i+1)) continue;
                disturbed = true;
                log.Event("tray_invalid","support_or_drift;pad="+PadName(i+1)+";id="+PadOwner(i+1));
                return false;
            }
            return true;
        }

        internal void Snapshot(string stage)
        {
            log.Event("tray_snapshot",System.FormattableString.Invariant(
                $"{stage};attempt={Attempt};A={PadOwner(1)};B={PadOwner(2)};C={PadOwner(3)};drift_m={maxDrift:R}"));
        }

        string Occupant(int index) => placed[index] switch {
            1=>"blue", 2=>"gold", 3=>"pink", _=>"-"
        };
        public string Progress => disturbed ? "Cup displaced   Abort and retry" :
            $"{CompletedCount}/3   A {Occupant(0)}   B {Occupant(1)}   C {Occupant(2)}";
        public int SelectedPad { get; private set; }
        public bool NeedsCorrection { get; private set; }
        public bool ChoosingPad => pending == "pad_end";
        internal static string PadName(int slot) => slot switch { 1=>"A", 2=>"B", 3=>"C", _=>"none" };
        internal string Destination => Multi ? PadName(SelectedPad) : "teal";
        // Maintain the original 14 cm lift above the highest support.
        internal float CarryY => pad.GetComponent<Renderer>().bounds.max.y + halfHeight + .14f;
        public Transform[] Options { get; private set; }
        public int SelectedSlot { get; private set; }
        public int Attempt { get; private set; }
        int cue;
        Plane carryPlane;
        string pending;
        public bool Guided => Attempt != 0;
        public bool AwaitingSelection => pending != null;
        string selectionHint;
        public string SelectionHint
        {
            get
            {
                if (!Multi || !Holding) return selectionHint;
                int over = PadAt(Options[SelectedSlot-1].position);
                if (Batch && PadOwner(over)!=0) return "Occupied "+PadName(over)+"   |   Target "+Destination;
                return over != 0 ? "Above "+PadName(over)+"   |   Target "+Destination :
                    "Carry to highlighted pad "+Destination;
            }
            private set => selectionHint = value;
        }
        internal string LinkFields => Guided ? ";attempt="+Attempt+";target="+SelectedSlot+";pad="+Destination : "";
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
        public bool CanExit => physics ? !physics.Busy && !NeedsCorrection &&
            (!Batch || CompletedCount==placed.Length && !disturbed) : !Holding;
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
            padScale = pad.localScale;
            originalPadColor = pad.GetComponent<Renderer>().material.color;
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
                    Pads = new[] { Object.Instantiate(pad,pad.parent),pad,Object.Instantiate(pad,pad.parent) };
                    Pads[0].name = "Pad A";
                    Pads[2].name = "Pad C";
                    physics = cup.gameObject.AddComponent<PhysicalCup>();
                    physics.Configure(this,driver);
                    Pads[0].gameObject.SetActive(false);
                    Pads[2].gameObject.SetActive(false);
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
        // spacing clears each neighbouring handle. V4 keeps its original pad.
        void SetLayout(bool triple,bool multi=false,bool batch=false)
        {
            Attempt = SelectedSlot = SelectedPad = cue = 0;
            pending = SelectionHint = null;
            NeedsCorrection = false;
            Multi = multi;
            Batch = batch;
            System.Array.Clear(placed,0,placed.Length);
            CompletedCount = 0;
            maxDrift = 0;
            disturbed = false;
            physics.ClearSupports();
            // The raised rear row is visible behind the three cup bodies. The
            // shoulder limit and hand-to-handle offset remain unchanged.
            if (multi && !shelf)
            {
                shelf = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                shelf.name = "Placement shelf";
                shelf.gameObject.layer = 2;
                shelf.SetParent(pad.parent,false);
                shelf.position = new Vector3(2.15f,table.max.y+ShelfRise/2,4.36f);
                shelf.localScale = new Vector3(.138f,ShelfRise,.44f);
                shelf.GetComponent<Collider>().contactOffset = .0005f;
                Paint(shelf,new Color(.22f,.29f,.35f));
            }
            if (shelf) shelf.gameObject.SetActive(multi);
            for (int i=0; i<Pads.Length; ++i)
            {
                var place = Pads[i];
                place.gameObject.SetActive(multi || place == pad);
                if (!place.gameObject.activeSelf) continue;
                // Adjacent V6 cups need room for the grip offset and both radii.
                // The 12 cm single-pair layout remains unchanged for old replays.
                place.position = multi ? LayoutPad(i,batch) :
                    triple ? new Vector3(2.05f,originalPad.y,4.13f) : originalPad;
                place.localScale = multi ? new Vector3(.11f,padScale.y,.11f) : padScale;
                Paint(place,multi ? TableChoice.PadTint(i+1) : originalPadColor);
            }
            for (int i=0; i<Options.Length; ++i)
            {
                var item = Options[i];
                item.gameObject.SetActive(triple || item == cup);
                if (!item.gameObject.activeSelf) continue;
                Paint(item,triple ? TableChoice.Tint(i+1) : originalColor);
                Vector3 point = multi ? LayoutCup(i) :
                    triple ? new Vector3(2.05f,spawn.y,4.44f+(1-i)*.15f) : spawn;
                PhysicalCup.ResetPose(item.GetComponent<Rigidbody>(),point);
            }
            physics.SelectCup(cup);
            Physics.SyncTransforms();
        }

        // Practice reads these same fixtures before C / N. No spawning or moving bodies.
        internal Vector3 LayoutPad(int index,bool batch) =>
            new Vector3(2.135f,originalPad.y+ShelfRise,4.36f+(1-index)*(batch ? .15f : .12f));
        internal Vector3 LayoutCup(int index) => new Vector3(2.04f,spawn.y,4.40f+(1-index)*.15f);
        internal Vector3 SingleStart => spawn;
        internal Vector3 SinglePad => originalPad;
        internal float PadRestHeight => halfHeight+padScale.y;
        internal Bounds TableBounds => table;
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
            if (!physics || physics.Busy || !input.ValidChoice) return false;
            string details = ";attempt="+input.attempt;
            if (input.action == "choice_start")
            {
                if (!CanChoose(input.batch) || input.attempt <= Attempt) return false;
                if (Batch)
                {
                    // The next selection only changes the prompt. It must never
                    // respawn a cup, even after a miss, timeout or cancellation.
                    SelectedSlot = SelectedPad = 0;
                    SelectionHint = null;
                    for (int i=0;i<Pads.Length;i++)
                        Paint(Pads[i],placed[i]==0 ? TableChoice.PadTint(i+1) : Color.gray);
                }
                else SetLayout(true,input.multi,input.batch);
                Attempt = input.attempt;
                cue = input.requested;
                pending = "choice_end";
                details += ";requested="+cue+(Multi ? ";pad=pending;multi=1" : ";pad=teal")+
                    (Batch ? ";batch=1" : "");
            }
            else
            {
                if (input.action != pending || input.attempt != Attempt || input.requested != cue ||
                    Multi != input.multi || Batch != input.batch ||
                    input.selected!=0 && !Available(input.selected,input.IsPad)) return false;
                pending = null;
                bool confirmed = input.reason == "confirmed";
                string selection = ";selected="+input.selected+";assist="+input.assist+";candidate="+input.candidate;
                if (input.action == "choice_end")
                {
                    if (confirmed)
                    {
                        SelectedSlot = input.selected;
                        slot = SelectedSlot == 1 ? "left" : SelectedSlot == 2 ? "center" : "right";
                        physics.SelectCup(Options[SelectedSlot-1]);
                        if (Multi) pending = "pad_start";
                    }
                    details += ";requested="+cue+selection+";id="+(confirmed ? BodyId(SelectedSlot) : 0)+
                        (Multi ? ";pad=pending;multi=1" : ";pad=teal");
                }
                else if (input.action == "pad_start")
                {
                    pending = "pad_end";
                    details += ";id="+BodyId(SelectedSlot);
                }
                else
                {
                    SelectedPad = confirmed ? input.selected : 0;
                    // Retain a visual cue for the confirmed destination. All pads
                    // remain solid and valid landing surfaces, even when dimmed.
                    if (confirmed)
                        for (int i=0; i<Pads.Length; ++i)
                            if (i+1 != SelectedPad)
                                Paint(Pads[i],Color.Lerp(TableChoice.PadTint(i+1),Color.black,.65f));
                    details += selection+";id="+BodyId(SelectedSlot)+";pad="+Destination;
                }
                if (!AwaitingSelection)
                {
                    if (confirmed)
                    {
                        PrepareCarry(Options[SelectedSlot-1].position);
                        SelectionHint = "Take "+slot.ToUpperInvariant()+" cup to pad "+Destination;
                    }
                    else SelectionHint = input.reason+"  |  choose again";
                }
            }
            log.Table(input);
            log.Event(input.action,(input.action.EndsWith("_start") ? "start" : input.reason)+details);
            return true;
        }

        // Use the actual starting pose for each grip. No reset or pose write is
        // permitted between an incorrect landing and its correction.
        internal void PrepareCarry(Vector3 start)
        {
            var goal = Multi ? Pads[SelectedPad-1].position : pad.position;
            Vector3 d = start-goal;
            // First transfer crosses the shelf front. A regrip moves along the shelf.
            var normal = Multi && Mathf.Abs(d.x)>.05f ?
                new Vector3(-d.y,d.x,0) : new Vector3(0,d.z,-d.y);
            carryPlane = new Plane(normal.sqrMagnitude > 1e-6f ? normal : Vector3.up,goal);
        }

        internal void Landed(int actual)
        {
            NeedsCorrection = actual != SelectedPad;
            if (Batch && !NeedsCorrection)
            {
                placed[actual-1] = SelectedSlot;
                settled[actual-1] = Options[SelectedSlot-1].GetComponent<Rigidbody>().position;
                ++CompletedCount;
                SelectionHint = CompletedCount==placed.Length ? "All placed   Exit and regrip stick" :
                    "Placed on "+Destination+"   Choose the next cup";
                return;
            }
            SelectionHint = NeedsCorrection ? "Wrong pad "+PadName(actual)+"  |  Regrip the same cup, move to "+Destination :
                "Placed on "+Destination+"  |  C exit and regrip stick";
        }

        internal void Exit(bool interrupted)
        {
            if (Batch && !interrupted) Snapshot("exit");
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
        internal float RestY(Vector3 p)
        {
            if (Multi && p.x < shelf.position.x - shelf.localScale.x*.5f) return spawn.y;
            return Multi || PadDistance(p) < padRadius + radius ?
                pad.GetComponent<Renderer>().bounds.max.y+halfHeight : table.max.y+halfHeight;
        }

        // The complete cup footprint must be within a single disk.
        internal int PadAt(Vector3 p)
        {
            if (!Multi) return PadDistance(p) + radius <= padRadius ? 2 : 0;
            for (int i=0; i<Pads.Length; ++i)
            {
                var offset = p-Pads[i].position;
                float limit = Pads[i].localScale.x*.5f-radius;
                if (offset.x*offset.x+offset.z*offset.z <= limit*limit) return i+1;
            }
            return 0;
        }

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

        internal bool OnPad(Vector3 p) => PadAt(p) != 0;

        // Same shoulder assumption as Design/Wheelchair/reach_check.py. Check the
        // centre and the side grip together, both at acquisition and while moving.
        internal bool Reachable(Vector3 centre, float reach)
        {
            Vector3 shoulder = room.Axle.TransformPoint(E50Workspace.ShoulderLocal(room.profile));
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
            var aimHeight = Multi && ChoosingPad ? pad.position :
                Multi && SelectedSlot > 0 ? Options[SelectedSlot-1].position : spawn;
            var aimPlane = Guided && Holding ? carryPlane : new Plane(Vector3.up,aimHeight);
            bool hit = aimPlane.Raycast(ray,out float distance);
            target = ray.GetPoint(distance);
            if (Multi && Holding && new Plane(Vector3.up,pad.position).Raycast(ray,out float shelfHit) &&
                PadAt(ray.GetPoint(shelfHit)) != 0)
                target = ray.GetPoint(shelfHit);
            if (Holding && !Guided && new Plane(Vector3.up,pad.position).Raycast(ray,out float padHit) &&
                PadDistance(ray.GetPoint(padHit)) <= padRadius)
                target = ray.GetPoint(padHit);
            return hit;
        }

        internal bool Apply(TableCommand input)
        {
            if (!room.AtTable || room.Authorized) return false;
            if (input.IsChoice) return (room.Task.Docked || input.action == "choice_end" || input.action == "pad_end") && Choose(input);
            if (!room.Task.Docked || AwaitingSelection || !(input.reach > 0 && input.reach <= 2)) return false;
            // Failed confirmation never falls back to free grabbing. T starts a new layout.
            if (Guided && (SelectedSlot == 0 || (Multi && SelectedPad == 0) || Status == "placed")) return true;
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
