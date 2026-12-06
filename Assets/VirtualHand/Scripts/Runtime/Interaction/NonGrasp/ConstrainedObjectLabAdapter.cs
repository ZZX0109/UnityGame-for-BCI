// GLM-H08-115: thin task-owned adapter between the ACCEPTED
// NonGraspMotionProcessor (push/slide/pull with its bounded force
// commands) and Unity physics constraints — a HINGE-JOINTED object (door)
// and a CONFIGURABLE-JOINTED drawer. One source of truth: the command
// comes from the processor (which only fires on CONFIRMED contact), the
// adapter applies it at the contact point through Rigidbody.AddForceAtPosition
// and records an ordered trace. No second FSM/Host/coordinator, no grasp
// ownership, no prescribed trajectory: the joint limits and the physics
// engine produce the actual response.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    /// <summary>One ordered physics-response record (machine-readable
    /// trace for the spec artifact physics-trace.json).</summary>
    [Serializable]
    public struct ConstrainedObjectTraceEntry
    {
        public double Time;
        public string ObjectId;
        public string Action;          // push / slide / pull / refusal
        public string ForceN;          // the bounded force magnitude
        public string Gate;            // angle (deg) or displacement (m)
        public string Refusal;         // processor refusal (None when applied)
        public bool GraspOwner;        // always false: non-grasp lab
    }

    public class ConstrainedObjectLabAdapter : MonoBehaviour
    {
        [Tooltip("The accepted processor driving the hinged object.")]
        public NonGraspMotionProcessor hingeProcessor;

        [Tooltip("The accepted processor driving the drawer.")]
        public NonGraspMotionProcessor drawerProcessor;

        [Tooltip("The hinged rigidbody (HingeJoint anchor).")]
        public Rigidbody hingeBody;

        [Tooltip("The drawer rigidbody (ConfigurableJoint).")]
        public Rigidbody drawerBody;

        [Tooltip("Resettable state origins for the trace gates.")]
        public Transform hingeTransform;
        public Transform drawerTransform;

        /// <summary>Ordered trace (machine-readable, appends only).</summary>
        public readonly List<ConstrainedObjectTraceEntry> Trace =
            new List<ConstrainedObjectTraceEntry>();

        float _hingeStartAngle;
        Vector3 _drawerStartPosition;

        /// <summary>
        /// EnsureProcessors: the processors are PLAIN C# objects (not
        /// UnityEngine.Object) — a saved scene cannot serialize them.
        /// After the saved scene loads, this deterministically rebuilds
        /// the SAME profiles the builder used (hinge 301 push, drawer 302
        /// constrained to +X). Idempotent.
        /// </summary>
        public void EnsureProcessors()
        {
            if (hingeProcessor == null)
                hingeProcessor = new NonGraspMotionProcessor(
                    new NonGraspMotionTargetProfile(
                        ConstrainedObjectLabBuilder.HingeObjectId)
                    { MaxForceN = 12f });
            if (drawerProcessor == null)
                drawerProcessor = new NonGraspMotionProcessor(
                    new NonGraspMotionTargetProfile(
                        ConstrainedObjectLabBuilder.DrawerObjectId)
                    {
                        MaxPullForceN = 15f,
                        LocalPullAxis = Vector3.right,
                        PullAxisTolerance = 0.5f,
                    });
        }

        void Start()
        {
            EnsureProcessors();
            ResetObjects();
        }

        /// <summary>ResetObjects: the trace gates (hinge angle, drawer
        /// displacement) are measured from HERE — after any test moved the
        /// objects to unforeseen placements.</summary>
        public void ResetObjects()
        {
            if (hingeTransform != null)
                _hingeStartAngle = HingeAngle();
            if (drawerTransform != null)
                _drawerStartPosition = drawerTransform.position;
        }

        /// <summary>
        /// ApplyForceCommand: applies ONE bounded processor command to the
        /// matching physics body at the contact point (the hinge torque
        /// arises naturally from the offset; the drawer's ConfigurableJoint
        /// constrains the motion to the declared axis). Non-finite forces
        /// and missing bodies are refused and traced. Returns the refusal
        /// label for the trace.
        /// </summary>
        public string ApplyForceCommand(int objectId, NonGraspMotionCommand cmd)
        {
            // a zero command is the processor's typed refusal carrier —
            // record WHICH refusal it was (OffAxis, NoContact, ...)
            if (cmd.Force == Vector3.zero)
            {
                string zeroRefusal = cmd.Refusal == NonGraspMotionRefusal.None
                    ? "zero-command" : cmd.Refusal.ToString();
                Trace.Add(Make(objectId, "refusal", "0",
                    CurrentGate(objectId), zeroRefusal));
                return zeroRefusal;
            }
            if (float.IsNaN(cmd.Force.x) || float.IsNaN(cmd.Force.y) ||
                float.IsNaN(cmd.Force.z) || float.IsInfinity(cmd.Force.x) ||
                float.IsInfinity(cmd.Force.y) || float.IsInfinity(cmd.Force.z))
            {
                Trace.Add(Make(objectId, "refusal", "0", "-", "nonfinite-force"));
                return "nonfinite-force";
            }
            Rigidbody body;
            string action;
            if (hingeProcessor != null && hingeProcessor.ObjectId == objectId)
            {
                body = hingeBody;
                action = "push";
            }
            else if (drawerProcessor != null && drawerProcessor.ObjectId == objectId)
            {
                body = drawerBody;
                action = "pull";
            }
            else
            {
                Trace.Add(Make(objectId, "refusal", "0", "-", "unknown-object"));
                return "unknown-object";
            }
            if (body == null)
            {
                Trace.Add(Make(objectId, "refusal", "0", "-", "missing-body"));
                return "missing-body";
            }
            // the ONLY physics seam: the accepted bounded force at the
            // confirmed contact point (an offset point makes hinge torque)
            body.AddForceAtPosition(cmd.Force, cmd.Position);
            Trace.Add(Make(objectId, action,
                cmd.Force.magnitude.ToString("F3"), CurrentGate(objectId),
                cmd.Refusal.ToString()));
            return "applied";
        }

        /// <summary>CurrentGate: the ACTUAL physics response read-back —
        /// hinge angle in degrees or drawer displacement in metres.</summary>
        public string CurrentGate(int objectId)
        {
            if (hingeProcessor != null && hingeProcessor.ObjectId == objectId
                && hingeTransform != null)
                return HingeAngle().ToString("F2");
            if (drawerProcessor != null && drawerProcessor.ObjectId == objectId
                && drawerTransform != null)
                return Vector3.Distance(
                    drawerTransform.position, _drawerStartPosition).ToString("F4");
            return "-";
        }

        float HingeAngle()
        {
            // signed deviation from the recorded start heading, in the
            // hinge's rotation plane (Y for the lab door)
            float y = hingeTransform.eulerAngles.y - _hingeStartAngle;
            if (y > 180f) y -= 360f;
            if (y < -180f) y += 360f;
            return y;
        }

        ConstrainedObjectTraceEntry Make(int objectId, string action,
            string force, string gate, string refusal)
        {
            return new ConstrainedObjectTraceEntry
            {
                Time = Math.Round(Time.timeAsDouble, 4),
                ObjectId = objectId.ToString(),
                Action = action,
                ForceN = force,
                Gate = gate,
                Refusal = refusal,
                GraspOwner = false,
            };
        }

        /// <summary>The MOST RECENT refusal label (tests assert on the
        /// latest typed refusal, not the first).</summary>
        public string LastRefusal()
        {
            for (int i = Trace.Count - 1; i >= 0; i--)
                if (Trace[i].Action == "refusal") return Trace[i].Refusal;
            return "";
        }

        /// <summary>ExportTrace: the spec artifact physics-trace.json —
        /// ordered entries with the bounded forces, actual gates and the
        /// no-owner label everywhere.</summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"provenance\":\"software physics queries over the ")
                .Append("accepted NonGraspMotionProcessor commands; no real ")
                .Append("device or clinical force\",\"entries\":[");
            for (int i = 0; i < Trace.Count; i++)
            {
                var t = Trace[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"time\":").Append(t.Time.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"objectId\":").Append(t.ObjectId);
                sb.Append(",\"action\":\"").Append(t.Action).Append('"');
                sb.Append(",\"forceN\":\"").Append(t.ForceN).Append('"');
                sb.Append(",\"gate\":\"").Append(t.Gate).Append('"');
                sb.Append(",\"refusal\":\"").Append(t.Refusal).Append('"');
                sb.Append(",\"graspOwner\":").Append(
                    t.GraspOwner ? "true" : "false");
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }
    }
}
