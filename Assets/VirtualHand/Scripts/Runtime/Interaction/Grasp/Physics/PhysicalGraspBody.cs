using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.Grasp.Physics
{
    /// <summary>
    /// Explicit physical profile for one graspable body. Geometry identity is
    /// never inferred from a hierarchy index or collider order.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PhysicalGraspBody : MonoBehaviour
    {
        [Min(1)] public int objectId = 1;
        public Rigidbody body;
        public Collider[] colliders = Array.Empty<Collider>();

        [Header("Physical profile")]
        [Min(0.0001f)] public float massKg = 0.20f;
        [Range(0f, 1f)] public float staticFriction = 0.60f;
        [Range(0f, 1f)] public float dynamicFriction = 0.40f;

        [Header("Soft constraint drive")]
        [Min(0f)] public float linearSpring = 1200f;
        [Min(0f)] public float linearDamper = 80f;
        [Min(0f)] public float angularSpring = 600f;
        [Min(0f)] public float angularDamper = 40f;
        [Min(0f)] public float maxForceN = 80f;
        [Min(0f)] public float maxTorqueNm = 12f;
        [Min(0.0001f)] public float maxSlipM = 0.08f;

        [Header("Solver")]
        [Range(1, 255)] public int solverIterations = 12;
        [Range(1, 255)] public int solverVelocityIterations = 4;

        public bool UseSpeculativeCcd { get; set; }
        public bool PreserveReleasePose { get; set; }

        PhysicMaterial _runtimeMaterial;
        PhysicMaterial[] _originalMaterials;

        public int ObjectId => objectId;
        public Rigidbody Body => body;
        public IReadOnlyList<Collider> Colliders => colliders;
        public float MassKg => massKg;
        public float StaticFriction => staticFriction;
        public float DynamicFriction => dynamicFriction;
        public float MaxSlipM => maxSlipM;

        public bool TryValidate(out PhysicalGraspRefusal refusal, out string reason)
        {
            if (objectId <= 0)
            {
                refusal = PhysicalGraspRefusal.InvalidObjectId;
                reason = "objectId must be positive";
                return false;
            }

            if (body == null)
            {
                refusal = PhysicalGraspRefusal.MissingRigidbody;
                reason = "an explicit Rigidbody is required";
                return false;
            }

            if (colliders == null || colliders.Length == 0)
            {
                refusal = PhysicalGraspRefusal.MissingCollider;
                reason = "at least one explicit Collider is required";
                return false;
            }

            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] == null || colliders[i].attachedRigidbody != body)
                {
                    refusal = PhysicalGraspRefusal.MissingCollider;
                    Collider collider = colliders[i];
                    string colliderBody = collider != null && collider.attachedRigidbody != null
                        ? collider.attachedRigidbody.name : "(none)";
                    string expectedBody = body != null ? body.name : "(none)";
                    bool isBodyAncestor = collider != null && body != null &&
                        (collider.transform == body.transform ||
                         collider.transform.IsChildOf(body.transform));
                    reason = "colliders[" + i + "] " +
                        (collider != null ? "'" + collider.name + "'" : "(null)") +
                        " is attached to '" + colliderBody + "', expected Rigidbody '" +
                        expectedBody + "' for objectId " + objectId +
                        "; collider is under body transform: " + isBodyAncestor;
                    return false;
                }
            }

            if (!FinitePositive(massKg) || !FiniteUnit(staticFriction) ||
                !FiniteUnit(dynamicFriction) || dynamicFriction > staticFriction ||
                !FiniteNonNegative(linearSpring) || !FiniteNonNegative(linearDamper) ||
                !FiniteNonNegative(angularSpring) || !FiniteNonNegative(angularDamper) ||
                !FiniteNonNegative(maxForceN) || !FiniteNonNegative(maxTorqueNm) ||
                !FinitePositive(maxSlipM) || solverIterations < 1 || solverIterations > 255 ||
                solverVelocityIterations < 1 || solverVelocityIterations > 255)
            {
                refusal = PhysicalGraspRefusal.InvalidProfile;
                reason = "profile contains a non-finite/out-of-range value or dynamic friction exceeds static friction";
                return false;
            }

            refusal = PhysicalGraspRefusal.None;
            reason = string.Empty;
            return true;
        }

        /// <summary>Applies only the explicit profile; it does not move or reparent the object.</summary>
        public void ApplyProfile()
        {
            if (!TryValidate(out PhysicalGraspRefusal refusal, out string reason))
                throw new InvalidOperationException(refusal + ": " + reason);

            body.mass = massKg;
            body.isKinematic = false;
            body.useGravity = true;
            body.solverIterations = solverIterations;
            body.solverVelocityIterations = solverVelocityIterations;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = UseSpeculativeCcd
                ? CollisionDetectionMode.ContinuousSpeculative
                : CollisionDetectionMode.ContinuousDynamic;

            if (_runtimeMaterial == null)
            {
                _runtimeMaterial = new PhysicMaterial("PhysicalGrasp_" + objectId)
                {
                    hideFlags = HideFlags.DontSave,
                    frictionCombine = PhysicMaterialCombine.Maximum,
                    bounceCombine = PhysicMaterialCombine.Minimum,
                    bounciness = 0f,
                };
                _originalMaterials = new PhysicMaterial[colliders.Length];
                for (int i = 0; i < colliders.Length; i++)
                    _originalMaterials[i] = colliders[i].sharedMaterial;
            }

            _runtimeMaterial.staticFriction = staticFriction;
            _runtimeMaterial.dynamicFriction = dynamicFriction;
            for (int i = 0; i < colliders.Length; i++)
                colliders[i].sharedMaterial = _runtimeMaterial;
        }

        void OnDestroy()
        {
            if (_runtimeMaterial == null)
                return;

            if (_originalMaterials != null && colliders != null)
            {
                int count = Mathf.Min(_originalMaterials.Length, colliders.Length);
                for (int i = 0; i < count; i++)
                {
                    if (colliders[i] != null)
                        colliders[i].sharedMaterial = _originalMaterials[i];
                }
            }

            DestroyRuntimeObject(_runtimeMaterial);
            _runtimeMaterial = null;
        }

        static bool FinitePositive(float value) => Finite(value) && value > 0f;
        static bool FiniteNonNegative(float value) => Finite(value) && value >= 0f;
        static bool FiniteUnit(float value) => Finite(value) && value >= 0f && value <= 1f;
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static void DestroyRuntimeObject(UnityEngine.Object value)
        {
            if (value == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(value);
            else
                UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
