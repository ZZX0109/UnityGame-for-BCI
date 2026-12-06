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
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    /// <summary>
    /// r2: the lab's OWN declared synthetic tracked source - 26 canonical
    /// joints at a fixed valid pose, a new timestamp (and therefore a new
    /// revision) on every read so per-finger sample gates stay live.
    /// Honest provenance: a replay label, never a device claim.
    /// </summary>
    public sealed class ConstrainedLabReplaySource : ITrackedJointEpochSource
    {
        public bool Running = true;
        double _timestamp;

        public double Timestamp => _timestamp;
        public bool IsRunning => Running;
        public string TrackingOriginId => "constrained-lab-origin";
        public string InputSource => "replay";
        public long GetSourceEpoch(SeatedHandSide side) => 1;

        public bool TryGetJoints(SeatedHandSide side,
                                 out TrackedJointSample[] samples)
        {
            if (!Running) { samples = null; return false; }
            _timestamp += 1d / 60d;
            samples = new TrackedJointSample[26];
            for (int i = 0; i < 26; i++)
            {
                samples[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = new Pose(new Vector3(
                        side == SeatedHandSide.Left ? -0.08f : 0.08f,
                        0.03f, 0f), Quaternion.identity),
                    IsValid = true,
                };
            }
            return true;
        }
    }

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
        [Tooltip("The scene's own contact authority (sole authority) — " +
            "the ONLY production feed: Update drains its confirmed batch.")]
        public VirtualHandHost host;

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

        // ---- r2 (review hour17): the OPERATOR's GUI entry into the SAME
        // confirmed-contact production path. The buttons submit
        // positioned FingerContactSamples through host.SubmitFingerContact
        // (honest InferredContact provenance — no engine query behind a
        // GUI button), the Host FSM confirms them, and Update's drain is
        // the ONLY thing the processors ever see. The displacement drag
        // feeds SetUserDisplacement via the accumulated delta.
        Vector3 _guiContactPoint = new Vector3(0f, 0.44f, 0f);
        float[] _guiDistances = { 0.05f, -0.01f, -0.01f };
        int _guiStep;
        int _guiTargetId;
        Vector3 _guiDisplacement = Vector3.zero;
        string _guiStatus = "pick a target, then press 'confirm contact' "
            + "3x, then drag the displacement";

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(8f, 8f, 280f, 420f));
            GUILayout.Label("Constrained-object lab (operable)");
            GUILayout.Label("samples are GUI-synthesized (InferredContact)");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("door"))
                OnGuiTargetSelected(ConstrainedObjectLabBuilder.HingeObjectId);
            if (GUILayout.Button("drawer"))
                OnGuiTargetSelected(ConstrainedObjectLabBuilder.DrawerObjectId);
            GUILayout.EndHorizontal();
            GUILayout.Label("contact point: " + _guiContactPoint.ToString("F2"));
            _guiContactPoint.x = GUILayout.HorizontalScrollbar(
                Mathf.Clamp(_guiContactPoint.x, -2f, 2f), 0.1f, -2f, 2f);
            _guiContactPoint.z = GUILayout.HorizontalScrollbar(
                Mathf.Clamp(_guiContactPoint.z, -2f, 2f), 0.1f, -2f, 2f);
            if (_guiTargetId != 0 &&
                GUILayout.Button("confirm contact"))
                OnGuiConfirmContactClicked();
            if (_guiTargetId != 0 && GUILayout.Button("release"))
                OnGuiReleaseClicked();
            GUILayout.Label("displacement drag (X/Y/Z)");
            _guiDisplacement += new Vector3(
                GUILayout.HorizontalScrollbar(0f, 0.02f, -0.3f, 0.3f),
                GUILayout.VerticalScrollbar(0f, 0.02f, -0.3f, 0.3f),
                GUILayout.HorizontalScrollbar(0f, 0.02f, -0.3f, 0.3f));
            GUILayout.Label(_guiStatus);
            GUILayout.EndArea();
        }

        /// <summary>r3: the contact-point field's handler (the same
        /// pattern as the other GUI handlers) - the sample Point must sit
        /// ON the target body (an off-body point makes AddForceAtPosition
        /// a pure torque/miss).</summary>
        public void OnGuiContactPoint(float x, float z)
        {
            _guiContactPoint = new Vector3(x, 0.44f, z);
        }

        /// <summary>r3: the contact-NORMAL handler - the push command's
        /// drive is dot(displacement, normal), so the operator's declared
        /// normal picks which drag direction drives the push.</summary>
        public void OnGuiNormal(float x, float y, float z)
        {
            _guiNormal = new Vector3(x, y, z);
        }
        Vector3 _guiNormal = Vector3.up;

        /// <summary>The target-pick buttons' handler (r2).</summary>
        public void OnGuiTargetSelected(int objectId)
        {
            _guiTargetId = objectId;
            _guiStep = 0;
            _guiDisplacement = Vector3.zero; // a target switch drops any
            // pending drag delta (it belonged to the previous target)
        }

        /// <summary>The "confirm contact" button's handler: submits ONE
        /// FSM-sequence sample (separate / in-zone / in-zone across
        /// calls) through the Host's authorized ingress (r2).</summary>
        public void OnGuiConfirmContactClicked()
        {
            SubmitGuiSample(_guiDistances[_guiStep % 3]);
            _guiStep++;
        }

        /// <summary>The "release" button's handler (r2).</summary>
        public void OnGuiReleaseClicked()
        {
            SubmitGuiSample(0.05f);
            _guiStep = 0;
        }

        void SubmitGuiSample(float signedDistance)
        {
            if (host == null) return;
            EnsureTrackedWiring();
            if (!host.TryGetContactFrame(SeatedHandSide.Right,
                    out _, out long epoch, out long revision))
            {
                _guiStatus = "no routed frame: tracking is down";
                return;
            }
            bool admitted = host.SubmitFingerContact(new FingerContactSample
            {
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Index,
                ObjectId = _guiTargetId,
                Region = FingerContactRegion.Tip,
                SignedDistance = signedDistance,
                Point = _guiContactPoint,
                Normal = _guiNormal,
                Valid = true,
                TruthSource = FingerContactTruthSource.InferredContact,
            }, epoch, revision);
            _guiStatus = "sample " + ((_guiStep + 2) % 3) +
                " admitted=" + admitted;
        }

        /// <summary>The GUI displacement drag handler — the accumulated
        /// world delta is consumed by Update into SetUserDisplacement on
        /// the held target (r2).</summary>
        public void OnGuiDisplacement(float dx, float dy, float dz)
        {
            _guiDisplacement += new Vector3(dx, dy, dz);
        }

        /// <summary>
        /// r2 (review hour17): the saved scene carries its OWN real
        /// tracked-source chain (router + provider + rigs). This lazy,
        /// idempotent wiring rebinds the non-serializable replay source
        /// through the production seams whenever the attached source is
        /// missing — the pure scene is operable WITHOUT any test
        /// injection. An already-live chain is adopted untouched.
        /// </summary>
        public void EnsureTrackedWiring()
        {
            EnsureProcessors();
            if (host == null) return;
            var provider = host.inputRouter != null
                ? host.inputRouter.TrackedSource : null;
            if (provider == null) return; // no chain in this scene
            if (host.AttachedTrackedSource != null) return; // live already
            _labSource = new ConstrainedLabReplaySource();
            provider.SetSource(_labSource);
            host.SetTrackedSource(_labSource, trustedDevice: false);
            host.AuthorizeDeterministicReplayContacts(true);
        }

        ConstrainedLabReplaySource _labSource;

        /// <summary>r3: last traced refusal per object id (refusal-run
        /// dedup: identical consecutive refusals are not re-logged).</summary>
        readonly Dictionary<int, string> _lastRefusalByObject =
            new Dictionary<int, string>();

        /// <summary>r2: the scene's own live replay source (null until
        /// EnsureTrackedWiring rebinds it after a scene reload).</summary>
        public ConstrainedLabReplaySource LabSource => _labSource;

        void Update()
        {
            if (host != null)
            {
                // the Host is the SOLE contact authority: drain EXACTLY
                // the confirmed batch once per frame
                var batch = host.DrainFingerContactEvents();
                if (batch != null && batch.Length > 0)
                {
                    if (hingeProcessor != null)
                        hingeProcessor.ConsumeAuthorizedEvents(batch);
                    if (drawerProcessor != null)
                        drawerProcessor.ConsumeAuthorizedEvents(batch);
                }
            }
            // the GUI drag is the operable path for hinge/drawer motion
            if (_guiDisplacement.sqrMagnitude > 0f && _guiTargetId != 0)
            {
                if (hingeProcessor != null &&
                    hingeProcessor.ObjectId == _guiTargetId)
                    hingeProcessor.SetUserDisplacement(_guiDisplacement);
                if (drawerProcessor != null &&
                    drawerProcessor.ObjectId == _guiTargetId)
                    drawerProcessor.SetUserDisplacement(_guiDisplacement);
                _guiDisplacement = Vector3.zero;
            }
            // step both processors and apply their commands — the SAME
            // adapter seam, driven by the scene's own frame loop
            StepAdapter(hingeProcessor, hingeBody, NonGraspMotionKind.Push);
            StepAdapter(drawerProcessor, drawerBody,
                NonGraspMotionKind.ConstrainedPull);
        }

        void StepAdapter(NonGraspMotionProcessor processor, Rigidbody body,
            NonGraspMotionKind kind)
        {
            if (processor == null || body == null) return;
            var cmd = processor.Step(kind, body.transform);
            ApplyForceCommand(processor.ObjectId, cmd);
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
            // r4 (review hour19): a world-anchored HingeJoint freezes its
            // world anchor when the joint is CREATED; an unforeseen
            // placement of the door would leave the joint dragging the
            // door back toward its authored spot (angle 0.00 -> 0.00,
            // with the timing of the fight depending on the machine's
            // frame profile). RE-ANCHOR the joint to the door's CURRENT
            // world pose so the unforeseen placement is real physics,
            // not a fight against a stale anchor.
            if (hingeBody != null)
            {
                var hinge = hingeBody.GetComponent<HingeJoint>();
                if (hinge != null && hinge.connectedBody == null)
                {
                    // connectedBody == null: connectedAnchor is in WORLD
                    // space (Unity semantics), so pin the joint to the
                    // door's CURRENT world hinge position directly.
                    hinge.connectedAnchor =
                        hingeBody.transform.TransformPoint(hinge.anchor);
                }
            }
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
            // record typed refusals (OffAxis, ...) ONCE per contiguous
            // run (the per-frame NoContact stream otherwise drowns the
            // real refusals); a same-refusal repeat is not traced again
            if (cmd.Force == Vector3.zero)
            {
                if (cmd.Refusal == NonGraspMotionRefusal.None)
                    return "zero-command";
                string zeroRefusal = cmd.Refusal.ToString();
                if (_lastRefusalByObject.TryGetValue(objectId, out var prev)
                    && prev == zeroRefusal)
                    return zeroRefusal; // dedup: same run continues
                _lastRefusalByObject[objectId] = zeroRefusal;
                Trace.Add(Make(objectId, "refusal", "0",
                    CurrentGate(objectId), zeroRefusal));
                return zeroRefusal;
            }
            _lastRefusalByObject.Remove(objectId); // a non-zero command
            // ends any refusal run - the NEXT refusal is traced again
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
