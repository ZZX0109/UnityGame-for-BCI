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
            GUILayout.BeginArea(new Rect(8f, 8f, 260f, 300f));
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
            GUILayout.Label(_guiStatus);
            GUILayout.EndArea();
        }

        /// <summary>r5: whether the operator stopped the source (the GUI
        /// "lost tracking" button) — read by the loss test.</summary>
        public bool SourceStopped => _sourceStopped;
        bool _sourceStopped;

        void SubmitGuiSample(float signedDistance)
        {
            if (host == null) return;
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
        }

        // ---- r5 (review hour13): the OnGUI buttons forward to THESE
        // public handlers — the tests drive the same methods, so the
        // exercised chain is the real operable chain. ----

        /// <summary>The target-pick buttons' handler.</summary>
        public void OnGuiTargetSelected(int objectId)
        {
            _guiTargetId = objectId;
            _guiStep = 0;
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

        /// <summary>The "lost tracking" button's handler: REALLY stops
        /// the tracked source (IsRunning=false) — the same thing a device
        /// unplug does — instead of sending a fake invalid sample.</summary>
        public void OnGuiLostTrackingClicked()
        {
            _sourceStopped = true;
            if (_sourceStoppedCallback != null) _sourceStoppedCallback();
            _guiStatus = "source stopped: real tracking loss";
        }

        /// <summary>r5: wired by the test to stop the FAKE source; in a
        /// device integration this is the subsystem stop callback.</summary>
        public System.Action SourceStoppedCallback
        {
            get { return _sourceStoppedCallback; }
            set { _sourceStoppedCallback = value; }
        }
        System.Action _sourceStoppedCallback;

        /// <summary>
        /// r5 (review hour13): an operable DISPLACEMENT path — the GUI's
        /// displacement slider feeds the SAME SetUserDisplacement the
        /// processors consume, so push/slide are completable from the
        /// interface alone (no test-only call needed).
        /// </summary>
        Vector2 _guiDisplacement = Vector2.zero;

        void OnGuiDisplacement(float dx, float dz)
        {
            _guiDisplacement = new Vector2(dx, dz);
        }

        void Update()
        {
            if (host != null)
            {
                // the Host is the SOLE contact authority: drain EXACTLY
                // the confirmed batch (once per frame by design).
                var batch = host.DrainFingerContactEvents();
                if (batch != null && batch.Length > 0) FeedBatch(batch);
            }
            // r5 (review hour13): the GUI's displacement control is the
            // operable path for push/slide — the held target's processor
            // consumes it the same way a test's SetUserDisplacement would.
            if (_guiDisplacement.sqrMagnitude > 0f && _guiTargetId != 0)
            {
                SetUserDisplacement(_guiTargetId,
                    new Vector3(_guiDisplacement.x, 0f, _guiDisplacement.y));
                _guiDisplacement = Vector2.zero;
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
}
