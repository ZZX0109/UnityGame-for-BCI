using UnityEngine;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Interaction.Geometry;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.VirtualHand.Tests")]

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // A smooth convex hull has almost no rolling loss under Coulomb friction.
    // Approximate a compliant desk mat. Only resist roll on the table, never flight.
    internal sealed class DeskRollingContact : MonoBehaviour
    {
        // Only adjust newly instantiated runtime bodies. The R4 desk and
        // score definitions stay identical to the registered source files.
        internal static void ConfigureDesk(ManualGraspDesk desk, Collider table, bool loose)
        {
            if (!loose)
            {
                if (desk.Targets.Length < 2) return;
                foreach (var target in desk.Targets)
                    if (!target || target.wallM <= 0f) return;
                // Thin walls leave less error budget than the 0.3 mm IK stop.
                var options = desk.Arms.ikOptions;
                options.wristRefinementGoalM = .00005f;
                options.wristRefinementIterations = 8;
                options.maxIterations += options.wristRefinementIterations;
                desk.Arms.ikOptions = options;
                foreach (var sampler in desk.Samplers)
                    sampler.handDriver.GuardVesselOpposition = true;
                return;
            }

            for (int i=0; i<desk.Targets.Length; i++)
            {
                var target = desk.Targets[i];
                if (target.shape != GraspGeometryTarget.SurfaceShape.Cylinder) continue;
                var load = desk.Bodies[i];
                var prior = load.GetComponent<DeskCylinderRollingResistance>();
                if (!prior || load.GetComponent<DeskRollingContact>()) continue;
                var contact = load.gameObject.AddComponent<DeskRollingContact>();
                contact.Configure(table, load.body, target.cylinderRadiusM);
                contact._height=target.cylinderHeightM;
                // Replace only the friction behaviour, before the first
                // physics step. Keep every collider and the original body.
                contact._prior = prior;
                Object.Destroy(prior);
            }
        }

        DeskCylinderRollingResistance _prior;
        Collider _table;
        Rigidbody _body;
        float _radius, _height;

        internal void Configure(Collider table, Rigidbody body, float radius)
        {
            _table = table;
            _body = body;
            _radius = radius;
        }

        void OnCollisionEnter(Collision collision) => ResistRoll(collision);
        void OnCollisionStay(Collision collision)
        {
            // Deferred destruction can span several fixed steps in one render.
            if (!_prior) ResistRoll(collision);
        }

        void ResistRoll(Collision collision)
        {
            if (collision.collider != _table || _body.isKinematic || _body.IsSleeping()) return;
            for (int i = 0; i < collision.contactCount; ++i)
            {
                ContactPoint contact = collision.GetContact(i);
                // PhysX reports pre-solve separation. Restrict the impulse
                // to the existing contact envelope, excluding distant CCD hits.
                if (contact.normal.y < .95f ||
                    contact.separation > contact.thisCollider.contactOffset + _table.contactOffset) continue;

                // The rim can roll over an end before the cylinder lies flat.
                // Use the measured normal impulse once per manifold. No load
                // means no resistance, including speculative contacts in air.
                float load = Mathf.Abs(Vector3.Dot(collision.impulse, contact.normal));
                Apply(_body,_body.angularVelocity,contact.normal,load,_radius,
                    FlatBarrel(_body.rotation*Vector3.up,contact.normal,_height));
                break;
            }
        }

        // A 51c2c825 passive impact response only. Run once after the desk
        // publishes skin for this step. Keep ownership and scoring in the Host.
        const float CylinderContactOffset=.0045f;
        bool _carried;
        internal static void AfterContact(ManualGraspDesk desk,PhysicalGraspExecutor executor)
        {
            for(int i=0;i<desk.Targets.Length;i++)
            {
                var prop=desk.Targets[i];
                if (prop.shape!=GraspGeometryTarget.SurfaceShape.Cylinder ||
                    !desk.Bodies[i].TryGetComponent<DeskRollingContact>(out var contact) ||
                    !desk.TryGetFeedback(prop.objectId,out var reading)) continue;
                if(reading.Owner.HasValue)contact._carried=true;
                if(!contact._carried)continue;
                bool free=!reading.Owner.HasValue && !executor.TryGetBinding(prop.objectId,out _);
                var body=desk.Bodies[i].body;
                float margin = CylinderContactOffset;
                if (free && !body.IsSleeping())
                {
                    float reach = .5f * Mathf.Sqrt(4f * prop.cylinderRadiusM * prop.cylinderRadiusM +
                        prop.cylinderHeightM * prop.cylinderHeightM);
                    // Contact generation precedes the next solve. Include
                    // the velocity gravity will add during that step.
                    float dt = Time.fixedDeltaTime;
                    Vector3 predicted = body.velocity;
                    if (body.useGravity) predicted += Physics.gravity * dt;
                    float travel = (Mathf.Max(body.velocity.magnitude, predicted.magnitude) +
                        reach * body.angularVelocity.magnitude) * dt;
                    if (float.IsFinite(travel))
                        margin = Mathf.Max(margin, Mathf.Min(travel, .25f * prop.cylinderRadiusM));
                }
                if (prop.sceneCollider.contactOffset != margin) prop.sceneCollider.contactOffset = margin;
                if(free)contact.GuardFallingRim(desk.Samplers,prop,body,desk.Bodies[i].dynamicFriction);
            }
        }

        // A moving rim can cross a one-sided triangle before the next
        // manifold is built. Predict its pose and apply a unilateral normal
        // impulse at the closest point, using the full rotational inertia.
        void GuardFallingRim(ElenaSkinContactSampler[] Samplers, GraspGeometryTarget prop, Rigidbody body, float friction)
        {
            if (body.isKinematic || body.IsSleeping()) return;
            float dt = Time.fixedDeltaTime;
            Vector3 v = body.velocity, w = body.angularVelocity;
            if (body.useGravity) v += Physics.gravity * dt;
            // Rotation can move the closest point between the cap and
            // the barrel. Reserve a fraction of that rim travel for the
            // contact solver. There is no additional gap at rest.
            float rotationalTravel = w.magnitude * prop.DimensionsM.magnitude * .5f * dt;
            float guard = Mathf.Min(.002f, .2f * (v.magnitude * dt + rotationalTravel));
            // A second rim contact can redirect the spin during this solve.
            // Reserve up to half the angular sweep, bounded by the collider
            // contact skin. Pure translation keeps its original margin.
            guard = Mathf.Max(guard, Mathf.Min(.75f * CylinderContactOffset, .35f * rotationalTravel));
            Vector3 com = body.worldCenterOfMass;
            Vector3 localCom = body.centerOfMass;
            Vector3 inertia = body.inertiaTensor;
            if (inertia.x <= 0f || inertia.y <= 0f || inertia.z <= 0f) return;
            Quaternion principal = body.rotation * body.inertiaTensorRotation;
            for (int iteration = 0; iteration < 8; iteration++)
            {
                Quaternion rotation = Quaternion.AngleAxis(w.magnitude * dt * Mathf.Rad2Deg, w)
                    * body.rotation;
                Vector3 center = com + v * dt - rotation * localCom;
                Matrix4x4 inverse = Matrix4x4.TRS(center, rotation, Vector3.one).inverse;
                float gap = guard;
                Vector3 normal = default, point = default;
                foreach (var hand in Samplers)
                    hand.ClosestPassiveCylinderPoint(prop, inverse, ref gap, ref normal, ref point);
                if (!(gap < guard - .00001f)) return;
                Vector3 axis = -(rotation * normal);
                Vector3 arm = body.rotation * (point - localCom);
                Vector3 torque = Vector3.Cross(arm, axis);
                Vector3 t = Quaternion.Inverse(principal) * torque;
                Vector3 response = principal * new Vector3(t.x / inertia.x, t.y / inertia.y, t.z / inertia.z);
                float inverseMass = 1f / body.mass + Vector3.Dot(torque, response);
                float closing = -Vector3.Dot(axis, v + Vector3.Cross(w, arm));
                float impulse = Mathf.Min((guard - gap) / dt, closing) / inverseMass;
                if (!(impulse > 0f) || !float.IsFinite(impulse)) return;
                body.AddForceAtPosition(impulse * axis, com + arm, ForceMode.Impulse);
                v += impulse * axis / body.mass;
                w += impulse * response;
                // Account for sliding at this contact only. The passive mesh is
                // stationary during the solve. Limit the impulse by both the
                // load carried here and the effective mass at the rim.
                Vector3 drag = SlidingImpulse(v + Vector3.Cross(w,arm), axis, arm,
                    principal, inertia, body.mass, friction, impulse, out var spinChange);
                if (drag.sqrMagnitude > 0f)
                {
                    body.AddForceAtPosition(drag,com+arm,ForceMode.Impulse);
                    v += drag/body.mass;
                    w += spinChange;
                }
                // The predictive palm contact also carries a normal load.
                // Apply the same bounded rolling loss as for a tabletop hit.
                w += Apply(body,w,axis,impulse,prop.cylinderRadiusM);
            }
        }

        internal static Vector3 SlidingImpulse(Vector3 velocity, Vector3 normal, Vector3 arm,
            Quaternion principal, Vector3 inertia, float mass, float friction, float load, out Vector3 spinChange)
        {
            spinChange = Vector3.zero;
            if (!(mass > 0f && friction > 0f && load > 0f &&
                inertia.x > 0f && inertia.y > 0f && inertia.z > 0f)) return Vector3.zero;
            Vector3 slip = Vector3.ProjectOnPlane(velocity, normal);
            float speed = slip.magnitude;
            if (!(speed > 1e-6f) || !float.IsFinite(speed)) return Vector3.zero;
            Vector3 tangent = -slip / speed;
            Vector3 spin = Vector3.Cross(arm, tangent);
            Vector3 u = Quaternion.Inverse(principal) * spin;
            Vector3 angular = principal * new Vector3(u.x/inertia.x, u.y/inertia.y, u.z/inertia.z);
            float inverseMass = 1f/mass + Vector3.Dot(spin, angular);
            float impulse = Mathf.Min(friction * load, speed / inverseMass);
            if (!(impulse > 0f) || !float.IsFinite(impulse)) return Vector3.zero;
            spinChange = impulse * angular;
            return impulse * tangent;
        }

        // Both rims must be within the desk contact band. A leaning
        // cylinder pivots on one rim and has a different moment arm.
        internal static bool FlatBarrel(Vector3 axis,Vector3 normal,float height) =>
            height>0f && Mathf.Abs(Vector3.Dot(axis,normal))*height<=.001f;

        internal static float RollingDrag(float omega, float velocity, float mass, float radius,
            float inverseInertia, float budget, out float torque)
        {
            torque = 0f;
            if (!(velocity > 0f && omega > 0f && mass > 0f && radius > 0f &&
                inverseInertia > 0f && budget > 0f && float.IsFinite(budget))) return 0f;
            float effective = 1f / inverseInertia + mass * radius * radius;
            float dw = Mathf.Min(budget / effective, Mathf.Min(omega, velocity / radius));
            float drag = mass * radius * dw;
            if (!float.IsFinite(drag) || !(drag > 0f)) return 0f;
            torque = dw / inverseInertia;
            return drag;
        }

        static Vector3 Apply(Rigidbody body, Vector3 angularVelocity, Vector3 normal,
            float support, float radius, bool table = false)
        {
            if (!(support > 0f && radius > 0f)) return Vector3.zero;
            // A tilted cylinder also rolls around its rim. Oppose rotation
            // tangent to the contact plane, leaving normal spin alone.
            Vector3 roll = Vector3.ProjectOnPlane(angularVelocity, normal);
            float speed = roll.magnitude;
            if (!(speed > 1e-6f)) return Vector3.zero;
            Vector3 axis = roll / speed;
            Quaternion principal = body.rotation * body.inertiaTensorRotation;
            Vector3 u = Quaternion.Inverse(principal) * axis;
            Vector3 inertia = body.inertiaTensor;
            if (!(inertia.x > 0f && inertia.y > 0f && inertia.z > 0f)) return Vector3.zero;
            float inverse = u.x*u.x/inertia.x + u.y*u.y/inertia.y + u.z*u.z/inertia.z;
            if (!(inverse > 0f)) return Vector3.zero;
            // Resolve the actual normal impulse, including intermittent rim
            // contacts. A static weight cap would discard load across bounces.
            const float rollingCoefficient = .05f;
            float budget = rollingCoefficient * support * radius;
            float impulse = Mathf.Min(speed / inverse, budget);
            if (!(impulse > 0f) || !float.IsFinite(impulse)) return Vector3.zero;
            // A flat barrel rolling on the mat has coupled translation and
            // rotation. A torque alone leaves slip for the next solve, which
            // can restart motion. Share the same rolling moment between them.
            if (table && Mathf.Abs(Vector3.Dot(axis, body.rotation * Vector3.up)) > .999f)
            {
                Vector3 tangent = Vector3.Cross(axis, normal);
                float forward = Vector3.Dot(body.velocity, tangent);
                float drag = RollingDrag(speed, forward, body.mass, radius, inverse, budget, out float torque);
                if (drag > 0f)
                {
                    impulse = torque;
                    body.AddForce(-drag * tangent, ForceMode.Impulse);
                }
            }
            body.AddTorque(-axis * impulse, ForceMode.Impulse);
            return -impulse * (principal * new Vector3(u.x/inertia.x,u.y/inertia.y,u.z/inertia.z));
        }

        internal static Vector3 RollingImpulse(Vector3 spin, Vector3 normal,
            Quaternion principalAxes, Vector3 inertia, float normalImpulse, float radius)
        {
            const float rollingCoefficient = .05f;
            Vector3 roll = Vector3.ProjectOnPlane(spin, normal);
            float rate = roll.magnitude;
            if (rate <= 1e-6f || normalImpulse <= 0f || radius <= 0f ||
                inertia.x <= 0f || inertia.y <= 0f || inertia.z <= 0f) return Vector3.zero;
            Vector3 axis = roll / rate;
            Vector3 u = Quaternion.Inverse(principalAxes) * axis;
            float inverseInertia = u.x*u.x/inertia.x + u.y*u.y/inertia.y + u.z*u.z/inertia.z;
            // Bound angular impulse by Crr * r * Jn and never reverse the roll.
            return -axis * Mathf.Min(rate / inverseInertia, rollingCoefficient * radius * normalImpulse);
        }
    }
}
