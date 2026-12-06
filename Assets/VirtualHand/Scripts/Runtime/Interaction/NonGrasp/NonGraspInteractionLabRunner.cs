// GLM-H08-113: the saved non-grasp interaction lab's runtime driver.
// One source path only: the scene's own VirtualHandHost is the SOLE
// contact authority; this runner DRAINS the confirmed per-finger contact
// batch once per frame and feeds ONLY the accepted H08 processors
// (PressPokeProcessor / NonGraspMotionProcessor). Motion is applied
// exclusively through the processors' bounded force commands on the
// targets' Rigidbodys — never a predetermined trajectory, never a
// fabricated force number, never grasp ownership.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Interaction.NonGrasp
{
    /// <summary>One ordered interaction record (machine-readable trace).</summary>
    [Serializable]
    public struct NonGraspTraceEntry
    {
        public double Time;
        public string Finger;
        public string Region;
        public string ObjectId;
        public string Action;
        public string DisplacementM;
        public string SimulatedForceN;
        public bool GraspOwner; // always false: non-grasp lab
    }

    public class NonGraspInteractionLabRunner : MonoBehaviour
    {
        [Tooltip("The scene's own contact authority (sole authority).")]
        public VirtualHandHost host;

        [Tooltip("Press button target (press/poke processor).")]
        public PressPokeProcessor pressProcessor;

        [Tooltip("Push cube target (push profile).")]
        public NonGraspMotionProcessor pushProcessor;

        [Tooltip("Constrained slider target (slide profile).")]
        public NonGraspMotionProcessor slideProcessor;

        [Tooltip("Rigidbodys the processors act on (matched by ObjectId).")]
        public Rigidbody pushBody;
        public Rigidbody slideBody;

        [Tooltip("The scene's OWN tracked-source provider (wired by the "
            + "builder and persisted in the saved scene). The lost-tracking "
            + "button stops THIS chain for real — never a test callback.")]
        public XRHandsPoseProvider trackedProvider;

        [Tooltip("Status text (optional HUD).")]
        public UnityEngine.UI.Text statusText;

        public readonly List<NonGraspTraceEntry> Trace =
            new List<NonGraspTraceEntry>();

        Vector3 _pushDisplacementOrigin;
        Vector3 _slideDisplacementOrigin;

        // ---- r4/r5 (reviews hour12/13): a USER-OPERABLE authorized input
        // chain. The OnGUI panel is the operator's entry into the SAME
        // confirmed-contact production path: each control submits
        // positioned FingerContactSamples through host.SubmitFingerContact
        // (epoch/revision from the routed frame), the Host's FSM confirms
        // them, and Update's drain is the ONLY thing the processors ever
        // see. r5 (review hour13): the samples are honestly labeled
        // InferredContact — a GUI button has NO engine collision query
        // behind it, so claiming EngineCollision was a provenance lie.
        Vector3 _guiContactPoint = new Vector3(0f, 0.45f, 0f);
        float[] _guiDistances = { 0.05f, -0.01f, -0.01f };
        int _guiStep;
        int _guiTargetId;
        string _guiStatus = "pick a target, then press 'confirm contact' "
            + "3x (separate, in-zone, in-zone)";

        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(8f, 8f, 260f, 480f));
            GUILayout.Label("Non-grasp lab (operable)");
            GUILayout.Label("samples are GUI-synthesized (InferredContact), "
                + "NOT engine collisions");
            GUILayout.Label("contact point: " + _guiContactPoint.ToString("F2"));
            _guiContactPoint.x = GUILayout.HorizontalScrollbar(
                Mathf.Clamp(_guiContactPoint.x, -2f, 2f), 0.1f, -2f, 2f);
            _guiContactPoint.z = GUILayout.HorizontalScrollbar(
                Mathf.Clamp(_guiContactPoint.z, -2f, 2f), 0.1f, -2f, 2f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("push cube"))
            {
                OnGuiTargetSelected(NonGraspInteractionLabBuilder.PushObjectId);
            }
            if (GUILayout.Button("slider"))
            {
                OnGuiTargetSelected(NonGraspInteractionLabBuilder.SlideObjectId);
            }
            if (GUILayout.Button("button"))
            {
                OnGuiTargetSelected(NonGraspInteractionLabBuilder.PressObjectId);
            }
            GUILayout.EndHorizontal();

            if (GUILayout.Button("confirm contact") && _guiTargetId != 0)
            {
                OnGuiConfirmContactClicked();
            }
            if (GUILayout.Button("release (separate)") && _guiTargetId != 0)
            {
                OnGuiReleaseClicked();
            }
            if (GUILayout.Button("lost tracking") && _guiTargetId != 0)
            {
                OnGuiLostTrackingClicked();
            }
            if (_guiTargetId != 0)
            {
                // r6 (review hour14): the operable DISPLACEMENT control.
                // Three anchor scrollbars (X/Y/Z); dragging one calls the
                // SAME public OnGuiDisplacement handler the tests drive,
                // and Update feeds the accumulated world delta into
                // SetUserDisplacement — the accepted contract (one
                // bounded command, consumed by the next Step). The Y
                // axis is what makes an UP-normal push drivable.
                GUILayout.Label("hand anchor drag (world m)");
                _guiAnchorX = GUILayout.HorizontalScrollbar(
                    _guiAnchorX, 0.02f, -0.3f, 0.3f);
                _guiAnchorY = GUILayout.VerticalScrollbar(
                    _guiAnchorY, 0.02f, -0.3f, 0.3f);
                _guiAnchorZ = GUILayout.HorizontalScrollbar(
                    _guiAnchorZ, 0.02f, -0.3f, 0.3f);
                var anchorDelta = new Vector3(_guiAnchorX, _guiAnchorY, _guiAnchorZ)
                                  - _guiAnchorLast;
                _guiAnchorLast = new Vector3(_guiAnchorX, _guiAnchorY, _guiAnchorZ);
                if (anchorDelta.sqrMagnitude > 0f)
                    OnGuiDisplacement(anchorDelta.x, anchorDelta.y, anchorDelta.z);
                if (GUILayout.Button("recenter anchor"))
                {
                    _guiAnchorX = _guiAnchorY = _guiAnchorZ = 0f;
                    _guiAnchorLast = Vector3.zero;
                }
            }
            GUILayout.Label(_guiStatus);
            GUILayout.EndArea();
        }

        /// <summary>r6: whether the operator stopped the source (the GUI
        /// "lost tracking" button) — read by the loss test.</summary>
        public bool SourceStopped => _sourceStopped;
        bool _sourceStopped;

        void SubmitGuiSample(float signedDistance)
        {
            if (host == null) return;
            // r6: the saved scene carries its own tracked chain — the
            // first GUI use lazily completes the wiring (idempotent).
            EnsureTrackedWiring();
            if (!host.TryGetContactFrame(SeatedHandSide.Right,
                    out _, out long epoch, out long revision))
            {
                _guiStatus = "no routed frame: tracking is down";
                return;
            }
            bool valid = !float.IsNaN(signedDistance);
            bool admitted = host.SubmitFingerContact(new FingerContactSample
            {
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Index,
                ObjectId = _guiTargetId,
                Region = FingerContactRegion.Tip,
                SignedDistance = valid ? signedDistance : 0f,
                Point = _guiContactPoint,
                Normal = Vector3.up,
                Valid = valid,
                // r5 (review hour13): a GUI button has no engine query
                // behind it — honest provenance is InferredContact, never
                // EngineCollision.
                TruthSource = FingerContactTruthSource.InferredContact,
            }, epoch, revision);
            _guiStatus = valid
                ? "sample " + (_guiStep % 3) + " admitted=" + admitted
                : "loss sample submitted (FSM Cancel path)";
            // r7 (review hour15): the ordered contact trace records the
            // OPERATOR's GUI input too — signed distance in metres, and
            // the honest InferredContact provenance of the GUI entry.
            Trace.Add(new NonGraspTraceEntry
            {
                Time = Math.Round(Time.timeAsDouble, 4),
                Finger = "Right/Index",
                Region = "Tip",
                ObjectId = _guiTargetId.ToString(),
                Action = "gui-contact-sample",
                DisplacementM = signedDistance.ToString("F3"),
                SimulatedForceN = "-",
                GraspOwner = false,
            });
        }

        // ---- r5 (review hour13): the OnGUI buttons forward to THESE
        // public handlers — the tests drive the same methods, so the
        // exercised chain is the real operable chain. ----

        /// <summary>The target-pick buttons' handler.</summary>
        public void OnGuiTargetSelected(int objectId)
        {
            _guiTargetId = objectId;
            _guiStep = 0;
            _guiAnchorX = _guiAnchorY = _guiAnchorZ = 0f;
            _guiAnchorLast = Vector3.zero;
        }

        /// <summary>The "confirm contact" button's handler: submits ONE
        /// FSM-sequence sample (separate / in-zone / in-zone across
        /// calls).</summary>
        public void OnGuiConfirmContactClicked()
        {
            SubmitGuiSample(_guiDistances[_guiStep % 3]);
            _guiStep++;
        }

        /// <summary>The "release" button's handler.</summary>
        public void OnGuiReleaseClicked()
        {
            SubmitGuiSample(0.05f);
            _guiStep = 0;
        }

        /// <summary>The "lost tracking" button's handler: REALLY stops the
        /// tracked source chain. r6 (review hour14): no test callback — the
        /// button detaches the LIVE attached source through the host's
        /// public TryDetachTrackedSource (provider goes inert, frames stop,
        /// the FSM stale path cancels), and stops the lab-owned replay
        /// source; the provider component gate covers trusted routes.</summary>
        public void OnGuiLostTrackingClicked()
        {
            EnsureTrackedWiring();
            _sourceStopped = true;
            if (_labSource != null) _labSource.Running = false;
            bool detached = false;
            if (host != null && host.AttachedTrackedSource != null)
                detached = host.TryDetachTrackedSource(
                    host.AttachedTrackedSource);
            if (!detached)
            {
                var provider = trackedProvider;
                if (host != null && host.inputRouter != null &&
                    host.inputRouter.TrackedSource != null)
                    provider = host.inputRouter.TrackedSource;
                if (provider != null) provider.enabled = false;
            }
            _guiStatus = "source stopped: real tracking loss";
        }

        /// <summary>
        /// r6 (review hour14): an operable DISPLACEMENT path — OnGUI's
        /// anchor scrollbars call THIS public handler with the drag delta;
        /// the accumulated world delta is fed into SetUserDisplacement by
        /// Update (one bounded command per Step, the accepted contract), so
        /// push/slide are completable from the interface alone. The tests
        /// drive the same handler the OnGUI control calls.
        /// </summary>
        Vector3 _guiDisplacement = Vector3.zero;
        float _guiAnchorX, _guiAnchorY, _guiAnchorZ;
        Vector3 _guiAnchorLast;

        public void OnGuiDisplacement(float dx, float dy, float dz)
        {
            _guiDisplacement += new Vector3(dx, dy, dz);
            // r7 (review hour15): record the operator's drag delta in the
            // same ordered trace (the displacement BEFORE the bounded
            // force command it produces).
            Trace.Add(new NonGraspTraceEntry
            {
                Time = Math.Round(Time.timeAsDouble, 4),
                Finger = "Right/Index",
                Region = "-",
                ObjectId = _guiTargetId.ToString(),
                Action = "gui-displacement",
                DisplacementM = "(" + dx.ToString("F3") + ", " +
                    dy.ToString("F3") + ", " + dz.ToString("F3") + ")",
                SimulatedForceN = "-",
                GraspOwner = false,
            });
        }

        /// <summary>
        /// r6 (review hour14): the saved scene carries its OWN real
        /// tracked-source chain (router + Elena rigs + provider, all built
        /// by the lab builder). This lazy, idempotent wiring REBINDS the
        /// non-serializable replay source through the production seams
        /// whenever the attached source is missing — the scene is operable
        /// WITHOUT any test injection. An already-live chain (a test's or
        /// a previous wiring) is adopted untouched.
        /// </summary>
        public void EnsureTrackedWiring()
        {
            EnsureProcessors();
            if (host == null) return;
            var router = host.inputRouter;
            if (router == null)
            {
                router = GetComponent<HandInputRouter>();
                if (router == null) router = gameObject.AddComponent<HandInputRouter>();
                host.inputRouter = router;
            }
            var provider = trackedProvider != null
                ? trackedProvider
                : router.TrackedSource;
            if (provider == null) return; // no chain in this scene
            trackedProvider = provider;
            if (host.AttachedTrackedSource != null) return; // live already
            // the scene cannot serialize the plain-C# source: rebind a
            // fresh declared replay source through the production seams
            _labSource = new NonGraspLabReplaySource();
            provider.SetSource(_labSource);
            host.SetTrackedSource(_labSource, trustedDevice: false);
            host.AuthorizeDeterministicReplayContacts(true);
        }

        NonGraspLabReplaySource _labSource;

        /// <summary>r6: the scene's own live replay source (null until
        /// EnsureTrackedWiring rebinds it after a scene reload).</summary>
        public NonGraspLabReplaySource LabSource => _labSource;

        void Update()
        {
            if (host != null)
            {
                // the Host is the SOLE contact authority: drain EXACTLY
                // the confirmed batch (once per frame by design).
                var batch = host.DrainFingerContactEvents();
                if (batch != null && batch.Length > 0) FeedBatch(batch);
            }
            // r6 (review hour14): the GUI's anchor drag is the operable
            // path for push/slide — the held target's processor consumes
            // the accumulated world delta the same way a test's
            // SetUserDisplacement would.
            if (_guiDisplacement.sqrMagnitude > 0f && _guiTargetId != 0)
            {
                SetUserDisplacement(_guiTargetId, _guiDisplacement);
                _guiDisplacement = Vector3.zero;
            }
            StepAll();
        }

        /// <summary>
        /// r2 (review hour08): the processors are PLAIN C# objects (not
        /// UnityEngine.Object) — a saved scene cannot serialize them.
        /// After the saved NonGraspInteractionLab.unity loads, this
        /// deterministically rebuilds the SAME profiles the builder used
        /// (push 201 free body, slide 202 constrained to +X, button 203
        /// one-finger poke) so the reopened scene runs without any editor
        /// assembly step. Idempotent.
        /// </summary>
        public void EnsureProcessors()
        {
            if (pushProcessor == null)
                pushProcessor = new NonGraspMotionProcessor(
                    new NonGraspMotionTargetProfile(NonGraspInteractionLabBuilder.PushObjectId));
            if (slideProcessor == null)
                slideProcessor = new NonGraspMotionProcessor(
                    new NonGraspMotionTargetProfile(NonGraspInteractionLabBuilder.SlideObjectId)
                    {
                        LocalPullAxis = Vector3.right,
                        PullAxisTolerance = 0.5f,
                    });
            if (pressProcessor == null)
                pressProcessor = new PressPokeProcessor(
                    new NonGraspActionTarget(NonGraspInteractionLabBuilder.PressObjectId,
                        requiredFingerCount: 1));
        }

        /// <summary>
        /// r1: steps BOTH motion processors (bounded force -> the target's
        /// own Rigidbody) and refreshes the trace. Called by Update after
        /// the batch drain and by the acceptance tests after injecting an
        /// authorized event — one physics seam, one caller shape.
        /// </summary>
        public void StepAll()
        {
            StepMotion(pushProcessor, pushBody, NonGraspMotionKind.Push,
                ref _pushDisplacementOrigin, "push");
            StepMotion(slideProcessor, slideBody, NonGraspMotionKind.Slide,
                ref _slideDisplacementOrigin, "slide");
        }

        void StepMotion(NonGraspMotionProcessor processor, Rigidbody body,
            NonGraspMotionKind kind, ref Vector3 origin, string actionName)
        {
            if (processor == null || body == null) return;
            var cmd = processor.Step(kind, body.transform);
            if (cmd.Refusal == NonGraspMotionRefusal.None &&
                cmd.Force.sqrMagnitude > 0f)
            {
                body.AddForce(cmd.Force, ForceMode.Force);
                Trace.Add(new NonGraspTraceEntry
                {
                    Time = Math.Round(Time.timeAsDouble, 4),
                    Finger = "batch",
                    Region = "-",
                    ObjectId = processor.ObjectId.ToString(),
                    Action = actionName,
                    DisplacementM = (body.position - origin).magnitude
                        .ToString("F4"),
                    SimulatedForceN = cmd.Force.magnitude.ToString("F3"),
                    GraspOwner = processor.IsOwner, // always false
                });
            }
        }

        void FeedBatch(FingerContactEvent[] batch)
        {
            if (pressProcessor != null)
            {
                var consumed = pressProcessor.ConsumeAuthorizedEvents(batch);
                var transitions = pressProcessor.EvaluatePressAll(consumed);
                for (int i = 0; i < consumed.Count && i < transitions.Count; i++)
                {
                    if (transitions[i] == PressPokeTransition.None) continue;
                    Trace.Add(Make(consumed[i],
                        transitions[i].ToString()));
                }
            }
            FeedMotion(pushProcessor, pushBody, batch, NonGraspMotionKind.Push,
                ref _pushDisplacementOrigin, "push");
            FeedMotion(slideProcessor, slideBody, batch,
                NonGraspMotionKind.Slide, ref _slideDisplacementOrigin, "slide");
        }

        void FeedMotion(NonGraspMotionProcessor processor, Rigidbody body,
            FingerContactEvent[] batch, NonGraspMotionKind kind,
            ref Vector3 origin, string actionName)
        {
            if (processor == null || body == null) return;
            processor.ConsumeAuthorizedEvents(batch);
            var cmd = processor.Step(kind, body.transform);
            if (cmd.Refusal == NonGraspMotionRefusal.None &&
                cmd.Force.sqrMagnitude > 0f)
            {
                // the accepted processors' bounded force through the ONLY
                // physics seam: the target's own Rigidbody.
                body.AddForce(cmd.Force, ForceMode.Force);
                Trace.Add(new NonGraspTraceEntry
                {
                    Time = Math.Round(Time.timeAsDouble, 4),
                    Finger = "batch",
                    Region = "-",
                    ObjectId = processor.ObjectId.ToString(),
                    Action = actionName,
                    DisplacementM = (body.position - origin).magnitude
                        .ToString("F4"),
                    SimulatedForceN = cmd.Force.magnitude.ToString("F3"),
                    GraspOwner = processor.IsOwner, // always false
                });
            }
        }

        /// <summary>r7 (review hour15): the ordered interaction trace as
        /// JSON — the spec artifact contact-motion-trace.json. Entries are
        /// time-ordered (appends only), each carrying the honest
        /// provenance of its input (gui-contact-sample /
        /// gui-displacement / push / slide motion commands with the
        /// bounded force numbers) and GraspOwner=false everywhere.</summary>
        public string ExportTrace()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"objectIdProfile\":{\"push\":");
            sb.Append(NonGraspInteractionLabBuilder.PushObjectId);
            sb.Append(",\"slide\":");
            sb.Append(NonGraspInteractionLabBuilder.SlideObjectId);
            sb.Append(",\"press\":");
            sb.Append(NonGraspInteractionLabBuilder.PressObjectId);
            sb.Append("},\"provenance\":\"gui samples are ");
            sb.Append("InferredContact (no engine query behind a GUI ");
            sb.Append("button); motion commands are the accepted ");
            sb.Append("processors' bounded forces\",\"entries\":[");
            for (int i = 0; i < Trace.Count; i++)
            {
                var t = Trace[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"time\":").Append(t.Time.ToString(
                    System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"finger\":\"").Append(t.Finger).Append('"');
                sb.Append(",\"region\":\"").Append(t.Region).Append('"');
                sb.Append(",\"objectId\":").Append(t.ObjectId);
                sb.Append(",\"action\":\"").Append(t.Action).Append('"');
                sb.Append(",\"displacementM\":\"").Append(t.DisplacementM)
                    .Append('"');
                sb.Append(",\"simulatedForceN\":\"").Append(t.SimulatedForceN)
                    .Append('"');
                sb.Append(",\"graspOwner\":").Append(t.GraspOwner
                    ? "true" : "false");
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>
        /// r1: records the user displacement for the processor owning the
        /// object id (the accepted contract: the hand-anchor delta is a
        /// SEPARATE input from the contact events, consumed by the next
        /// Step as one bounded command).
        /// </summary>
        public void SetUserDisplacement(int objectId, Vector3 worldDelta)
        {
            if (pushProcessor != null && pushProcessor.ObjectId == objectId)
                pushProcessor.SetUserDisplacement(worldDelta);
            if (slideProcessor != null && slideProcessor.ObjectId == objectId)
                slideProcessor.SetUserDisplacement(worldDelta);
        }

        /// <summary>
        /// r3 (review hour10): RESTRICTED injection seam. This was public,
        /// which let ANY runtime code drive the accepted processors with
        /// fabricated events outside the Host's sole contact authority.
        /// Now internal: reachable only by the test assembly through the
        /// project's InternalsVisibleTo — production callers have no
        /// access, and the ONLY production feed is the Host's confirmed
        /// batch drained in Update.
        /// </summary>
        internal void RunProcessorFeed(int objectId, FingerContactEvent e)
        {
            var single = new FingerContactEvent[] { e };
            if (pressProcessor != null && pressProcessor.ObjectId == objectId)
            {
                var consumed = pressProcessor.ConsumeAuthorizedEvents(single);
                var transitions = pressProcessor.EvaluatePressAll(consumed);
                for (int i = 0; i < consumed.Count && i < transitions.Count; i++)
                    if (transitions[i] != PressPokeTransition.None)
                        Trace.Add(Make(consumed[i], transitions[i].ToString()));
                return;
            }
            if (pushProcessor != null && pushProcessor.ObjectId == objectId)
            {
                pushProcessor.ConsumeAuthorizedEvents(single);
                return;
            }
            if (slideProcessor != null && slideProcessor.ObjectId == objectId)
            {
                slideProcessor.ConsumeAuthorizedEvents(single);
                return;
            }
        }

        NonGraspTraceEntry Make(FingerContactEvent e, string action)
        {
            return new NonGraspTraceEntry
            {
                Time = Math.Round(Time.timeAsDouble, 4),
                Finger = e.Hand + "/" + e.Finger,
                Region = e.Region.ToString(),
                ObjectId = e.ObjectId.ToString(),
                Action = action,
                DisplacementM = "-",
                SimulatedForceN = "-",
                GraspOwner = false,
            };
        }
    }

    /// <summary>
    /// The lab's OWN declared synthetic tracked source (r6): 26 canonical
    /// joints at a fixed valid pose, a new timestamp (and therefore a new
    /// revision) on every read so per-finger sample gates stay live.
    /// Honest provenance: a replay label, never a device claim.
    /// </summary>
    public sealed class NonGraspLabReplaySource : ITrackedJointEpochSource
    {
        public bool Running = true;
        double _timestamp;

        public double Timestamp => _timestamp;
        public bool IsRunning => Running;
        public string TrackingOriginId => "nongrasp-lab-origin";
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
}
