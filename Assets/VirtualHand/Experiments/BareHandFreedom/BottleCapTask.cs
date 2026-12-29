using UnityEngine;

namespace Neuralife.VirtualHand
{
    internal sealed class BottleCapTask : IDailyTask
    {
        const float SeatY = .111f;
        ThreadState thread;
        Rigidbody bottle, cap;
        ConfigurableJoint link;
        Collider[] capParts;

        public void Build(DailyWorld w)
        {
            thread = new ThreadState();
            var blue = new Color(.08f, .28f, .50f);
            var coral = new Color(.97f, .36f, .16f);
            Vector3 origin = new Vector3(0, .085f, 0);
            bottle = w.Body(1, "Bottle", origin, .23f);
            cap = w.Body(2, "Screw cap", origin + Vector3.up * SeatY, .048f);
            var grip = w.Part(bottle.transform, PrimitiveType.Cylinder, "Bottle grip",
                Vector3.zero, new Vector3(.068f, .168f, .068f), blue);
            w.Grip(1, grip.GetComponent<Collider>());
            w.Part(bottle.transform, PrimitiveType.Cylinder, "Neck",
                Vector3.up * .091f, new Vector3(.030f, .014f, .030f), Color.white);
            w.Part(bottle.transform, PrimitiveType.Cylinder, "Bottle label",
                Vector3.down * .009f, new Vector3(.0685f, .058f, .0685f), new Color(.13f, .69f, .69f), false);
            var crown = w.Part(cap.transform, PrimitiveType.Cylinder, "Turn grip",
                Vector3.up * .0085f, new Vector3(.05f, .033f, .05f), coral);
            w.Grip(2, crown.GetComponent<Collider>());
            // Hollow lower skirt surrounds the neck. Each stripe is attached to
            // the actual cap so users can see relative rotation on the cylinder.
            for (int i = 0; i < 16; i++)
            {
                var q = Quaternion.AngleAxis(i * 22.5f, Vector3.up);
                var wall = w.Part(cap.transform, PrimitiveType.Cube, "Skirt",
                    q * new Vector3(0, -.0165f, .022f), new Vector3(.00996f, .017f, .006f), coral);
                wall.transform.localRotation = q;
                var mark = w.Part(cap.transform, PrimitiveType.Cube, "Index mark",
                    q * new Vector3(0, .0085f, .025f), new Vector3(i == 8 ? .007f : .002f, .030f, .001f),
                    i == 8 ? Color.white : new Color(.74f, .21f, .09f), false);
                mark.transform.localRotation = q;
            }
            w.Part(cap.transform, PrimitiveType.Cube, "Top indicator",
                new Vector3(0, .0252f, -.010f), new Vector3(.005f, .0008f, .023f), Color.white, false);
            capParts = cap.GetComponentsInChildren<Collider>();
            DailyFinish.For(bottle.transform).Flask(false); DailyFinish.For(cap.transform).Flask(true);
            foreach (var body in new[] { bottle, cap })
            {
                body.solverIterations = 20;
                body.solverVelocityIterations = 6;
                foreach (var c in body.GetComponentsInChildren<Collider>()) c.contactOffset = .0008f;
            }
            link = AssemblyLink.Join(cap, bottle, Vector3.up, Vector3.right);
            link.angularXMotion = ConfigurableJointMotion.Free;
            link.angularXDrive = new JointDrive { positionDamper = .021f, maximumForce = .09f };
        }

        internal sealed class ThreadState
        {
            internal const float Pitch = .016f, RequiredTurn = 270f;
            internal float Turn, Axial, BaseTilt, BaseDrift, BaseTurn;
            internal float Travel => Turn * Pitch / 360f;
            internal bool Detached, Cleared, Placed;
            float previous, releasedFor;
            Vector3 previousLidDirection;
            bool continuing;
            internal void BreakContinuity() { continuing=false;releasedFor=0; }
            Pose reference;

            internal string Step(Pose body, Pose lid, bool both, bool lidHeld, bool released,
                bool settledOnTable, float dt)
            {
                Quaternion inverse = Quaternion.Inverse(body.rotation);
                Vector3 local = inverse * (lid.position - body.position);
                Quaternion relative = inverse * lid.rotation;
                Axial = local.y - SeatY;
                BaseTilt = Vector3.Angle(body.rotation * Vector3.up, Vector3.up);
                if (Detached)
                {
                    if (lidHeld && Axial > .025f) Cleared = true;
                    releasedFor = Cleared && !lidHeld && released && settledOnTable ? releasedFor + dt : 0;
                    if (releasedFor >= .35f) Placed = true;
                    return Placed ? "placed" : !Cleared ? "lift" : "place";
                }

                var radial = Vector3.ProjectOnPlane(relative * Vector3.right, Vector3.up);
                float angle = -Vector3.SignedAngle(Vector3.right, radial, Vector3.up);
                float delta = Mathf.DeltaAngle(previous, angle);
                previous = angle;
                Vector3 axis = body.rotation * Vector3.up;
                Vector3 lidDirection = lid.rotation * Vector3.right;
                float worldTurn = -Vector3.SignedAngle(Vector3.ProjectOnPlane(previousLidDirection, axis),
                    Vector3.ProjectOnPlane(lidDirection, axis), axis);
                previousLidDirection = lidDirection;
                bool coaxial = new Vector2(local.x, local.z).magnitude <= .005f &&
                    Vector3.Angle(relative * Vector3.up, Vector3.up) <= 10f &&
                    Mathf.Abs(Travel - Axial) <= .004f;
                if (!both || !coaxial || BaseTilt > 15f)
                {
                    continuing = false;
                    return both ? "stabilize" : "grip";
                }
                if (!continuing)
                {
                    reference = body;
                    continuing = true;
                    BaseDrift = BaseTurn = 0;
                    return "turn";
                }
                BaseDrift = Vector3.Distance(body.position, reference.position);
                BaseTurn = Quaternion.Angle(body.rotation, reference.rotation);
                if (BaseDrift > .035f || BaseTurn > 18f || Mathf.Abs(delta) > 50f)
                {
                    continuing = false;
                    return "stabilize";
                }
                // Reversing direction winds the cap back down. A discontinuity
                // or a regrasp can never contribute a turn on its first sample.
                // The supporting hand turning the bottle under a stationary lid
                // is not the requested cap action, even if relative yaw changed.
                if (delta * worldTurn > 0)
                    Turn = Mathf.Clamp(Turn + Mathf.Sign(delta) * Mathf.Min(Mathf.Abs(delta), Mathf.Abs(worldTurn)),
                        0, RequiredTurn);
                if (Turn >= RequiredTurn && Mathf.Abs(Axial - Travel) <= .001f)
                {
                    Detached = true;
                    return "lift";
                }
                return "turn";
            }
        }

        internal void BreakContinuity() => thread.BreakContinuity();

        public TaskResult Tick(DailyWorld w, float dt)
        {
            float minY = float.PositiveInfinity;
            foreach (Collider part in capParts)
                if (part && part.enabled && !part.isTrigger) minY = Mathf.Min(minY, part.bounds.min.y);
            Vector3 local = w.Root.InverseTransformPoint(cap.position);
            bool settled = Mathf.Abs(minY - w.Root.position.y) < .004f &&
                Mathf.Abs(local.x) < .36f && Mathf.Abs(local.z) < .2f &&
                cap.velocity.magnitude < .035f && cap.angularVelocity.magnitude < .45f;
            string phase = thread.Step(new Pose(bottle.position, bottle.rotation),
                new Pose(cap.position, cap.rotation), w.BothHeld, w.Held(2), w.Released(2), settled, dt);
            if (!thread.Detached)
            {
                var next = Vector3.up * (SeatY + thread.Travel);
                if (link.connectedAnchor != next) link.connectedAnchor = next;
            }
            else if (link)
            {
                AssemblyLink.Remove(link);
                link = null;
            }
            string hint = phase == "grip" ? "一手稳住瓶身，另一手握住深色瓶盖" :
                phase == "stabilize" ? "保持瓶身竖直、稳定，再旋转瓶盖" :
                phase == "turn" ? "从上方看逆时针转动瓶盖，可松手换握" :
                phase == "lift" ? "螺纹已脱离，向上提起瓶盖" :
                phase == "place" ? "把瓶盖放在桌面后松手" : "瓶盖已旋开并放稳";
            return new TaskResult(phase, hint,
                System.FormattableString.Invariant($"turn_deg={thread.Turn:F1} travel_mm={thread.Travel*1000:F2} measured_mm={thread.Axial*1000:F2} tilt_deg={thread.BaseTilt:F1} drift_mm={thread.BaseDrift*1000:F1} base_turn_deg={thread.BaseTurn:F1} detached={thread.Detached} cleared={thread.Cleared} placed={thread.Placed}"),
                thread.Placed);
        }
    }
}
