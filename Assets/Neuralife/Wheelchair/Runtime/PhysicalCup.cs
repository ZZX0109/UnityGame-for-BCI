using System;
using System.Globalization;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Task adapter only. The finger FSM, ownership, commands and solver live in HandGrasp.
    // The mouse/controller addresses the hand. The solver alone moves a held cup.
    [DisallowMultipleComponent]
    public sealed class PhysicalCup : MonoBehaviour
    {
        internal int Id { get; private set; }
        const FingerContactHand Right = FingerContactHand.Right;
        const float Clearance = .015f, StableSeconds = .25f;
        readonly FingerContactStateMachine contacts = new FingerContactStateMachine(.004f,.008f);
        readonly BimanualGraspCoordinator coordinator = new BimanualGraspCoordinator();
        PhysicalGraspExecutor executor;
        GraspConstraintCommandMapper mapper;
        ElenaGripContacts skin;
        SeatedDriver driver;
        TableCup desk;
        TrialRecorder log;
        Transform handle;
        Rigidbody body;
        CupPadContact[] supports;
        int ActualPad
        {
            get
            {
                int place = desk.PadAt(body.position);
                return place != 0 && supports[place-1].Supports(body) ? place : 0;
            }
        }
        internal bool Occupied(int pad) => supports[pad-1].Occupied;
        internal void ClearSupports()
        {
            foreach (var surface in supports) surface.Clear();
        }

        internal bool StableOn(Rigidbody cup,int pad) =>
            pad != 0 && supports[pad-1].Supports(cup) && desk.PadAt(cup.position) == pad &&
            Upright(cup) && Mathf.Abs(cup.position.y-desk.RestY(cup.position)) <= .003f &&
            cup.velocity.magnitude < .02f && cup.angularVelocity.magnitude < .2f;
        Vector3 destination, start, graspOffset;
        bool pressed, lifting, transported, released, descending;
        float elapsed, stable, reach, closure;
        int level;
        long revision;
        double clock;
        ulong generation;
        public bool Busy { get; private set; }
        public bool Bound => Id > 0 && executor && executor.TryGetBinding(Id,out var b) &&
            b.Valid && b.Joint && b.AnchorBody && b.Joint.connectedBody == b.AnchorBody &&
            coordinator.TryGetOwner(Id,out var owner) && owner == Right;
        public string Status { get; private set; }
        public float Slip { get; private set; }
        public int ContactMask { get; private set; }
        public string Hint => $"Drive locked  |  {Status}  |  {(Bound ? "Joint" : "Free")}  |  slip {Slip*1000:F1} mm\n" +
            NextAction()+"\n";

        string NextAction()
        {
            if (released) return "Wait for the cup to settle";
            if (!Busy)
            {
                if (Status == "out_of_reach" && desk.Batch) return "Out of reach   Esc abort batch   Regrip and dock closer";
                if (desk.NeedsCorrection) return $"Regrip here   E lift   Q lower on {desk.Destination}   Esc abort";
                if (desk.Batch && desk.CanChoose(true)) return "N next cup   Esc abort";
                if (desk.Batch && desk.CanExit) return "All three placed   C exit then regrip stick";
                if (!desk.Guided) return "N continuous    P cup + pad    T three cups    Hold cup    C exit";
                if (Status == "out_of_reach") return "C exit and dock closer to the table";
                if (Status == "placed") return "C exit then regrip stick   P new pair";
                if (desk.SelectedSlot == 0 || desk.Multi && desk.SelectedPad == 0)
                    return (desk.Multi ? "P" : "T")+" choose again   C exit";
                return "Hold selected cup   Move to "+desk.Destination+" pad";
            }
            if (!Bound) return "Keep holding until Joint appears";
            if (!lifting) return "Press E to lift   Wait until Lifted before moving";
            int over = desk.PadAt(body.position);
            if (over==0) return "Move above "+desk.Destination+" pad   Keep holding";
            if (desk.Batch && desk.PadOwner(over)!=0) return "Occupied   Keep lifted and move to a free pad";
            if (desk.Multi && over!=desk.SelectedPad) return "Wrong pad   Aim for "+desk.Destination+"   E to lift if lowered";
            return Status=="Lowered" ? "Release the cup on the pad" : "Press Q to lower   Release only when Lowered";
        }

        // Ignore Raycast is excluded from the vehicle's layer-0 sweep, but collides with the support.
        static Collider Hull(Transform part)
        {
            part.gameObject.layer = 2;
            var hull = part.gameObject.AddComponent<MeshCollider>();
            hull.sharedMesh = part.GetComponent<MeshFilter>().sharedMesh;
            hull.convex = true;
            hull.contactOffset = .0005f;
            return hull;
        }

        static PhysicalGraspBody Prepare(Transform cup,int id)
        {
            var bridge = cup.Find("Handle base").GetComponent<BoxCollider>();
            bridge.gameObject.layer = 2;
            bridge.enabled = true;
            bridge.contactOffset = .0005f;
            var hulls = new Collider[] { Hull(cup), Hull(cup.Find("Cup grip")), bridge };
            var spec = cup.gameObject.AddComponent<PhysicalGraspBody>();
            spec.objectId = id;
            spec.body = cup.gameObject.AddComponent<Rigidbody>();
            spec.colliders = hulls;
            spec.massKg = .16f;
            spec.linearSpring = 2000;
            spec.linearDamper = 36;
            spec.maxSlipM = .025f;
            return spec;
        }

        internal void Configure(TableCup task, SeatedDriver seated)
        {
            desk = task;
            driver = seated;
            skin = new ElenaGripContacts(driver.Fingers);
            supports = new CupPadContact[task.Pads.Length];
            for (int i=0;i<supports.Length;i++)
            {
                Hull(task.Pads[i]);
                supports[i] = task.Pads[i].gameObject.AddComponent<CupPadContact>();
            }
            var specs = new PhysicalGraspBody[task.Options.Length];
            for (int i=0; i<specs.Length; ++i)
                specs[i] = Prepare(task.Options[i],TableCup.BodyId(i+1));

            var go = new GameObject("Cup constraint");
            go.SetActive(false);
            go.transform.SetParent(transform.parent,false);
            executor = go.AddComponent<PhysicalGraspExecutor>();
            executor.initializeOnAwake = executor.physicsStepInFixedUpdate = false;
            executor.throwOnSubmitRefusal = false;
            go.SetActive(true);
            executor.Initialize(specs);
            // One registry, solver and skin sampler for all reachable cups.
            foreach (var spec in specs) spec.body.interpolation = RigidbodyInterpolation.None;
            mapper = new GraspConstraintCommandMapper(executor);
            SelectCup(transform);
        }

        internal void SelectCup(Transform cup)
        {
            if (Busy || Bound) throw new InvalidOperationException("Cannot switch a live grip");
            var spec = cup.GetComponent<PhysicalGraspBody>();
            Id = spec.objectId;
            body = spec.body;
            handle = cup.Find("Cup grip");
            Slip = 0;
            Status = "Aim at cup";
        }

        void OnDestroy() => skin?.Dispose();

        internal void Enter(TrialRecorder recorder)
        {
            log = recorder;
            Status = "Aim at cup";
        }

        internal void Exit()
        {
            if (Busy) Finish("interrupted");
            log = null;
        }

        internal void ResetFreeCup(Vector3 p)
        {
            if (Busy || Bound) return;
            ResetPose(body,p);
            ClearSupports();
            Status = "Aim at cup";
        }

        // Only used to lay out a free trial, never during a grasp.
        internal static void ResetPose(Rigidbody cup,Vector3 position)
        {
            cup.velocity = cup.angularVelocity = Vector3.zero;
            cup.position = position;
            cup.rotation = Quaternion.identity;
            cup.WakeUp();
        }

        static string F(float f) => f.ToString("R",CultureInfo.InvariantCulture);
        void Record(string kind,string reason,string extra = "")
        {
            Vector3 p = body.position;
            log.Event(kind,reason+";mode=physical;hand=Right;id="+Id+";x_m="+F(p.x)+
                ";y_m="+F(p.y)+";z_m="+F(p.z)+extra+desk.LinkFields+
                (desk.Multi ? ";actual_pad="+TableCup.PadName(ActualPad) : ""),"Elena_R/Cup");
        }

        internal void Input(TableCommand input,bool hit,Vector3 p,string slot)
        {
            if (released || (Busy && !pressed)) return;
            if (!Busy)
            {
                if (!input.pressed || !input.held) return;
                Busy = true;
                elapsed = stable = Slip = closure = 0;
                level = ContactMask = 0;
                generation = 0;
                lifting = transported = descending = false;
                start = body.position;
                reach = input.reach;
                Record("cup_attempt","press",";slot="+slot+";input="+(input.controller?"controller":"mouse")+";reach_m="+F(reach));
                p.y = start.y;
                if (!hit || !desk.Reachable(p,reach) || !desk.Reachable(start,reach))
                { Finish("out_of_reach"); return; }
                if (desk.Guided && desk.HitsOtherCup(p))
                { Finish("wrong_cup"); return; }
                if ((p-start).magnitude > desk.Radius || Vector3.Angle(body.rotation*Vector3.up,Vector3.up)>10)
                { Finish("missed"); return; }
                if (desk.Multi) desk.PrepareCarry(start);
                // Keep the commanded rigid grip fixed. A small support impact must
                // not be fed back to the palm target as an extra wrist movement.
                graspOffset = body.rotation * TableCup.GripOffset;
                destination = start;
                Status = "Reaching";
            }
            pressed = input.held;
            if (!pressed) return;
            if (!hit) { Finish("out_of_reach"); return; }
            if (!Bound) return;
            // A level change controls the wrist. A lateral move is possible only aloft.
            if (input.up != input.down)
            {
                if (desk.Guided && input.down && !desk.OnPad(body.position)) return;
                // Refuse descent onto an occupied disk, including a pending wrist
                // destination while the physical body is still catching up.
                if (desk.Batch && input.down && level > 0 &&
                    !desk.CanLower(body.position,destination)) return;
                level = Mathf.Clamp(level + (input.up ? 1 : -1),0,desk.Guided ? 1 : 3);
                descending = input.down && level == 0;
            }
            if (level > 0 && lifting && !input.down && (!desk.Multi || body.position.y >= desk.CarryY-.012f))
            {
                destination.x = p.x;
                destination.z = p.z;
            }
            // Clear the other handles before translating across the three-cup row.
            destination.y = desk.Multi && level > 0 ? desk.CarryY :
                desk.RestY(destination)+(desk.Guided ? .14f : .04f)*level;
            if (!desk.Reachable(destination,reach)) Finish("out_of_reach");
        }

        GraspObservationIdentity Identity => new GraspObservationIdentity(Right,1,revision);
        bool Dispatch(System.Collections.Generic.IReadOnlyList<GraspTransition> transitions)
        {
            foreach (var change in transitions)
            {
                var result = mapper.Submit(change,new GraspConstraintObservation(Identity,
                    new Pose(body.position,body.rotation),driver.Palm));
                if (!result.Accepted || !result.HasCommand || !executor.LastResult.Accepted) return false;
            }
            return true;
        }

        bool Observe()
        {
            if (!skin.Sample(handle,Id,.011f,.058f)) return false;
            for (int i=0;i<5;i++)
            {
                var p = skin[i];
                contacts.Step(new FingerContactSample {
                    Hand=Right, Finger=(FingerContactFinger)i, ObjectId=Id, Time=clock,
                    TruthSource=FingerContactTruthSource.EngineCollision, Valid=p.Valid,
                    Point=p.Surface, Normal=p.Normal, SignedDistance=p.SignedDistance
                });
            }
            var edges = contacts.DrainEvents();
            foreach (var edge in edges)
            {
                int bit = 1 << (int)edge.Finger;
                if (edge.Type == FingerContactEventType.Down)
                {
                    ContactMask |= bit;
                    var point = skin[(int)edge.Finger];
                    Record("cup_contact","down",";finger="+edge.Finger+";distance_m="+F(point.SignedDistance)+
                        ";px="+F(point.Surface.x)+";py="+F(point.Surface.y)+";pz="+F(point.Surface.z)+
                        ";nx="+F(point.Normal.x)+";ny="+F(point.Normal.y)+";nz="+F(point.Normal.z));
                }
                else if (edge.Type == FingerContactEventType.Up || edge.Type == FingerContactEventType.Cancel)
                    ContactMask &= ~bit;
            }
            return Dispatch(coordinator.ConsumeAuthorizedFrame(edges));
        }

        internal void Step(float dt)
        {
            if (!Busy) return;
            revision++;
            clock += dt;
            elapsed += dt;
            if (released)
            {
                int actual = ActualPad;
                bool still = StableOn(body,actual) && (!desk.Batch || desk.PadOwner(actual)==0);
                stable = still ? stable+dt : 0;
                if (stable >= StableSeconds)
                {
                    Record("cup_settled","stable",";stable_s="+F(stable));
                    if (desk.Multi) desk.Landed(actual);
                    Finish(desk.NeedsCorrection ? "wrong_pad" : "placed");
                    if (desk.Batch && !desk.NeedsCorrection) desk.Snapshot("placed");
                }
                else if (elapsed > 2) Finish("unstable");
                else LogStep();
                return;
            }

            bool held = Bound;
            if (generation != 0 && !held) { Finish("lost_constraint"); return; }
            if (!pressed && !held && generation == 0) { Finish("no_contact"); return; }
            if (!desk.Reachable(body.position,reach)) { Finish("out_of_reach"); return; }
            Vector3 aim = destination + (desk.Multi ? graspOffset : body.rotation * TableCup.GripOffset);
            var next = Vector3.MoveTowards(driver.Grip,aim,(held ? .14f : .65f)*dt);
            bool close = pressed && (held || (next-aim).sqrMagnitude < .000004f);
            closure = close ? Mathf.MoveTowards(closure,1,dt/.10f) : 0;
            driver.ReachCup(next,closure);
            // During approach, passing near the handle with an open hand is not a grasp.
            if (!close && !held) { LogStep(); return; }
            if (!Observe()) { Finish("invalid_contact"); return; }

            if (Bound)
            {
                if (!executor.UpdateAuthorizedAnchor(Id,Identity,driver.Palm,clock,out var error))
                { Finish(error.ToString()); return; }
                executor.PhysicsStep(dt);
                if (!executor.TryGetBinding(Id,out var b)) { Finish("slipped"); return; }
                Slip = b.SlipM;
                if (generation == 0)
                {
                    generation = b.BindingGeneration;
                    Status = "Held";
                    Record("cup_held","joint",";binding="+generation+";grasp="+b.Mode);
                }
                bool above = desk.Multi ? body.position.y >= desk.CarryY-.012f :
                    Gap() >= (desk.Guided ? .128f : Clearance);
                if (!lifting && above && level>0)
                {
                    lifting = true;
                    Status = "Lifted";
                    Record("cup_lifted","clear");
                }
                if (lifting && !transported && above && desk.OnPad(body.position) &&
                    Vector3.ProjectOnPlane(body.position-start,Vector3.up).magnitude >= .05f)
                {
                    transported = true;
                    Status = "Over pad";
                    Record("cup_transported","over_pad");
                }
                if (lifting && above)
                    Status = desk.OnPad(body.position) ? "Over pad" : "Lifted";
                if (lifting && Gap() < .004f && (!desk.Multi || descending))
                {
                    if (!transported || !desk.OnPad(body.position)) { Finish("off_pad"); return; }
                    Status = "Lowered";
                }
            }
            else if (held)
            {
                Record("cup_released","open",";binding="+generation);
                if (pressed) { Finish("lost_grip"); return; }
                if (!lifting) { Finish("not_lifted"); return; }
                if (!transported || !desk.OnPad(body.position)) { Finish("off_pad"); return; }
                if (!descending || Gap()>.004f || !Upright(body)) { Finish("dropped"); return; }
                released = true;
                elapsed = 0;
                Status = "Settling";
            }
            else if (elapsed > 1.6f) { Finish("no_contact"); return; }
            LogStep();
        }

        float Gap() => body.position.y-desk.RestY(body.position);
        static bool Upright(Rigidbody cup) => Vector3.Angle(cup.rotation*Vector3.up,Vector3.up) < 8;
        void LogStep()
        {
            log.PhysicsSample(new CupStep {
                object_id=Id, binding=(long)generation, phase=Status, joint=Bound,
                attempt=desk.Attempt, target=desk.SelectedSlot,
                finger_mask=ContactMask, pad_contact=ActualPad != 0, slip_m=Slip,
                requested_pad=desk.SelectedPad, actual_pad=desk.Multi ? ActualPad : 0,
                palm_m=driver.Palm.position, cup_m=body.position, cup_xyzw=body.rotation,
                velocity_m_s=body.velocity, clearance_m=Gap(),
                angular_speed_rad_s=body.angularVelocity.magnitude, tilt_deg=Vector3.Angle(body.rotation*Vector3.up,Vector3.up)
            });
        }

        void Finish(string reason)
        {
            revision++;
            clock += .000001;
            contacts.CancelHand(Right,clock);
            Dispatch(coordinator.ConsumeAuthorizedFrame(contacts.DrainEvents()));
            Dispatch(coordinator.ResetHand(Right));
            executor.ReleaseAll();
            Busy = pressed = released = false;
            ContactMask = 0;
            Status = reason;
            LogStep();
            Record(reason == "placed" ? "cup_placed" : "cup_failed",reason);
            // Remain open at the cup until the user leaves the table.
            driver.ReachCup(driver.Grip,0);
        }
    }

    [Serializable]
    internal struct CupStep
    {
        public string trial_id, phase;
        public long t_us, binding;
        public int object_id, finger_mask, attempt, target, requested_pad, actual_pad;
        public bool joint, pad_contact;
        public float slip_m, clearance_m, angular_speed_rad_s, tilt_deg;
        public Vector3 palm_m, cup_m, velocity_m_s;
        public Quaternion cup_xyzw;
    }
}
