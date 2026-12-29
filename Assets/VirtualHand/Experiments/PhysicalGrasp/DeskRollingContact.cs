using UnityEngine;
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
                // Replace only the friction behaviour, before the first
                // physics step. Keep every collider and the original body.
                contact._prior = prior;
                Object.Destroy(prior);
            }
        }

        DeskCylinderRollingResistance _prior;
        Collider _table;
        Rigidbody _body;
        float _radius;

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
                Vector3 impulse = RollingImpulse(_body.angularVelocity, contact.normal,
                    _body.rotation * _body.inertiaTensorRotation, _body.inertiaTensor, load, _radius);
                if (impulse.sqrMagnitude > 0f) _body.AddTorque(impulse, ForceMode.Impulse);
                break;
            }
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
