// GLM-H08-115 r2 (review hour17): the SAVED scene is driven END-TO-END
// through its OWN runtime chain: the GUI handlers submit positioned
// FingerContactSamples through the scene Host's authorized ingress (the
// FSM confirms), Update drains the confirmed batch into the ACCEPTED
// NonGraspMotionProcessors, and the thin adapter applies the bounded
// commands at the confirmed contact points. The tests drive ONLY the
// public GUI handlers (the same methods the OnGUI buttons call) - no
// direct processor/ApplyForceCommand scene-bypass calls. The
// ManualHandStreamClock is the ONLY test seam (determinism).
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.NonGrasp;
using Neuralife.VirtualHand.StreamTime;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    public class ConstrainedObjectLabTests
    {
        GameObject _root;
        ConstrainedObjectLabAdapter _adapter;
        VirtualHandHost _host;
        ConstrainedLabReplaySource _source;
        ManualHandStreamClock _clock;
        XRHandsPoseProvider _provider;
        HandInputRouter _router;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            SceneManager.LoadScene(
                ConstrainedObjectLabBuilder.ScenePath,
                LoadSceneMode.Single);
            yield return null;
            yield return null;
            yield return null;
            var active = SceneManager.GetActiveScene();
            _root = GameObject.Find(
                ConstrainedObjectLabBuilder.RootName);
            if (_root == null)
            {
                foreach (var go in active.GetRootGameObjects())
                    if (go.name == ConstrainedObjectLabBuilder.RootName)
                        _root = go;
            }
            Assert.That(_root, Is.Not.Null,
                "the lab root survives the scene load (active scene: " +
                active.path + ")");
            _adapter = _root.GetComponent<ConstrainedObjectLabAdapter>();
            Assert.That(_adapter, Is.Not.Null);
            _host = _adapter.host;
            Assert.That(_host, Is.Not.Null,
                "the saved scene wires its own Host authority");

            // the scene's OWN tracked chain (r2 builder): adopt it, inject
            // ONLY the manual stream clock, then rebind the plain-C#
            // replay source through the production seams
            _provider = _host.inputRouter != null
                ? _host.inputRouter.TrackedSource : null;
            Assert.That(_provider, Is.Not.Null,
                "the saved scene carries its own tracked provider");
            _clock = new ManualHandStreamClock();
            _provider.SetStreamClock(_clock);
            _adapter.EnsureTrackedWiring();
            _source = _adapter.LabSource;
            Assert.That(_source, Is.Not.Null,
                "EnsureTrackedWiring rebound a live replay source");
            _router = _host.inputRouter;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return null;
        }

        IEnumerator RoutedFrame()
        {
            _clock.AdvanceBy(1d / 60d);
            _provider.PollFromSource();
            _router.RouteInputForTesting(1f / 60f, Time.frameCount);
            yield return null;
        }

        /// <summary>The GUI three-sample FSM sequence on a target: pick ->
        /// confirm x3 (separate / in-zone / in-zone) - the tested path IS
        /// the rendered path (r2, review hour17).</summary>
        IEnumerator GuiConfirmDown(int objectId)
        {
            _adapter.OnGuiTargetSelected(objectId);
            for (int i = 0; i < 3; i++)
            {
                yield return RoutedFrame();
                _adapter.OnGuiConfirmContactClicked();
                yield return RoutedFrame();
            }
        }

        IEnumerator GuiRelease()
        {
            _adapter.OnGuiReleaseClicked();
            yield return RoutedFrame();
            _adapter.OnGuiReleaseClicked();
            yield return RoutedFrame();
        }

        [UnityTest]
        public IEnumerator SavedScene_HingeAndDrawer_RespondThroughGuiChain()
        {
            // unforeseen placements: neither object at its authored spot
            var door = GameObject.Find("HingeDoor");
            var drawer = GameObject.Find("Drawer");
            door.transform.position = new Vector3(-1.2f, 0.5f, 0.3f);
            drawer.transform.position = new Vector3(0.3f, 0.5f, -0.6f);
            yield return null;
            _adapter.ResetObjects();

            // ---- HINGE via GUI chain: confirm ON the door's free edge
            // (the sample point is what the frame carries), then drag -X
            // (perpendicular to the door plane -> real hinge torque) ----
            // r4: the contact point must sit on the door's FREE edge —
            // 0.4 m from the hinge axis (world x = -1.4) — so the -X push
            // makes real hinge torque; a point AT the axis is a pure
            // axial shove with no lever arm.
            _adapter.OnGuiContactPoint(-1.4f, 0.3f); // door free edge
            // r4: the door face normal is +Z for a swing INTO the
            // allowed 0..75 deg limit range (the -Z torque is outside the
            // limit and the joint blocks it completely — the third
            // cross-machine failure mode). drive = dot(drag, normal).
            _adapter.OnGuiNormal(0f, 0f, 1f);
            yield return GuiConfirmDown(HingeObjectId());
            Assert.That(_adapter.hingeProcessor.HasActiveContact, Is.True,
                "the GUI chain produced a confirmed Down on the door");

            // r4: let the re-anchored hinge SETTLE before sampling the
            // start angle — the solver swings the door on the frame right
            // after ResetObjects, and pushes fired during that transient
            // are lost in it (the cross-machine 0.00 -> 0.00 mystery).
            for (int settle = 0; settle < 60; settle++)
            {
                yield return new WaitForFixedUpdate();
                var rb = door.GetComponent<Rigidbody>();
                if (rb.angularVelocity.magnitude < 1e-3f &&
                    Mathf.Abs(CurrentHingeAngle() -
                        _adapter.hingeTransform.eulerAngles.y) < 1e-3f)
                    break;
            }
            for (int calm = 0; calm < 5; calm++)
                yield return new WaitForFixedUpdate();
            float angleBefore = CurrentHingeAngle();
            // r4 (review hour19): the FIXEDDeltaTime is LOCKED so an
            // independent batchmode run (any graphics/frame-rate profile)
            // steps physics deterministically
            float savedDeltaTime = Time.fixedDeltaTime;
            Time.fixedDeltaTime = 0.02f;
            int pushesBefore = CountAction("push");
            for (int drag = 0; drag < 6; drag++)
            {
                int before = CountAction("push");
                _adapter.OnGuiDisplacement(0f, 0f, 0.12f);
                // each displacement is consumed by Update into ONE bounded
                // push command; WAIT until a physics step has actually
                // applied it (frame-rate independent), with a hard cap
                for (int waits = 0;
                     waits < 20 && CountAction("push") == before;
                     waits++)
                    yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
            }
            // every applied push waits for one more physics step to move
            // the door before the angle is read
            for (int settle = 0; settle < 5; settle++)
                yield return new WaitForFixedUpdate();
            Time.fixedDeltaTime = savedDeltaTime;
            var doorBody = door.GetComponent<Rigidbody>();
            var hj = doorBody.GetComponent<HingeJoint>();
            Debug.Log("[H08-115 r4 angle] before=" + angleBefore +
                " after=" + CurrentHingeAngle() +
                " angVel=" + doorBody.angularVelocity.ToString("F4") +
                " vel=" + doorBody.velocity.ToString("F4") +
                " useGravity=" + doorBody.useGravity +
                " IsSleeping=" + doorBody.IsSleeping() +
                " jointAngle=" + hj.angle.ToString("F3") +
                " anchorW=" + doorBody.transform.TransformPoint(hj.anchor).ToString("F3") +
                " connAnchor=" + hj.connectedAnchor.ToString("F3"));
            float angleAfter = CurrentHingeAngle();
            Assert.That(CountAction("push"),
                Is.GreaterThanOrEqualTo(pushesBefore + 6),
                "all six GUI drags produced non-zero authorized pushes");
            Assert.That(Mathf.Abs(angleAfter - angleBefore),
                Is.GreaterThan(0.5f),
                "the GUI-driven push rotated the hinged DOOR (angle " +
                angleBefore.ToString("F2") + " -> " +
                angleAfter.ToString("F2") + " deg) through the joint");
            Assert.That(_adapter.hingeProcessor.IsOwner, Is.False,
                "non-grasp lab: never a grasp owner");
            // r3 (review hour18): the trace MUST record the non-zero
            // authorized push that caused the rotation
            int recordedPush = CountAction("push");
            Assert.That(recordedPush, Is.GreaterThanOrEqualTo(1),
                "the trace records at least one non-zero authorized push "
                + "on the door");
            yield return GuiRelease();

            // ---- DRAWER via GUI chain: confirm, then an OFF-AXIS drag
            // (perpendicular to +X) does NOT move it, an ON-AXIS drag does
            yield return GuiConfirmDown(DrawerObjectId());
            Assert.That(_adapter.drawerProcessor.HasActiveContact, Is.True,
                "diag: the GUI chain produced a confirmed Down on the drawer");
            float drawerBefore = drawer.transform.position.x;
            _adapter.OnGuiDisplacement(0f, 0f, 0.15f);
            yield return null;   // Update consumes + steps THIS frame
            Assert.That(_adapter.LastRefusal(), Does.Contain("OffAxis"),
                "the off-axis pull was typed as a refusal");
            yield return new WaitForFixedUpdate();
            Assert.That(drawer.transform.position.x,
                Is.EqualTo(drawerBefore).Within(0.0005f),
                "an OFF-AXIS GUI drag did not move the drawer");

            _adapter.OnGuiDisplacement(0.15f, 0f, 0f);
            yield return null;
            // r4: wait until the on-axis pull has actually been applied by
            // a physics step (frame-rate independent), then settle
            int pullCount = CountAction("pull");
            for (int waits = 0;
                 waits < 20 && CountAction("pull") == pullCount;
                 waits++)
                yield return new WaitForFixedUpdate();
            for (int settle = 0; settle < 5; settle++)
                yield return new WaitForFixedUpdate();
            float drawerDelta = drawer.transform.position.x - drawerBefore;
            Assert.That(drawerDelta, Is.GreaterThan(0.0005f),
                "the on-axis GUI drag moved the drawer (" +
                drawerDelta.ToString("F4") + " m) along its joint axis");

            // ---- spec artifacts: ordered physics trace ----
            var evidenceDir = System.IO.Path.Combine(
                Application.dataPath, "..", "evidence", "GLM-H08-115");
            System.IO.Directory.CreateDirectory(evidenceDir);
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(evidenceDir, "physics-trace.json"),
                _adapter.ExportTrace());
            var traceText = System.IO.File.ReadAllText(
                System.IO.Path.Combine(evidenceDir, "physics-trace.json"));
            Assert.That(traceText.Contains("\"graspOwner\":false"), Is.True,
                "never a grasp owner anywhere in the trace");
            Assert.That(traceText.Contains("software physics queries"),
                Is.True, "the trace carries the software-query provenance");
        }

        [UnityTest]
        public IEnumerator NoContactNoDrag_DoorDoesNotMove_Counterfactual()
        {
            // r3 (review hour18) COUNTERFACTUAL: the same frame count with
            // NO contact and NO drag must leave the door angle within the
            // physics-rest band - the rotation in the other test is
            // caused by the authorized push, not by physics rebound.
            var door = GameObject.Find("HingeDoor");
            door.transform.position = new Vector3(-1.2f, 0.5f, 0.3f);
            yield return null;
            _adapter.ResetObjects();
            // r4: the counterfactual runs the SAME locked physics step as
            // the push test — the rest band is measured, not assumed
            float savedDeltaTime = Time.fixedDeltaTime;
            Time.fixedDeltaTime = 0.02f;
            for (int settle = 0; settle < 10; settle++)
            {
                yield return RoutedFrame();
                yield return new WaitForFixedUpdate();
            }
            float angleBefore = CurrentHingeAngle();
            for (int frame = 0; frame < 6; frame++)
            {
                yield return RoutedFrame();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
            }
            Time.fixedDeltaTime = savedDeltaTime;
            float angleAfter = CurrentHingeAngle();
            Assert.That(Mathf.Abs(angleAfter - angleBefore),
                Is.LessThanOrEqualTo(0.5f),
                "COUNTERFACTUAL: without contact and without drag the "
                + "door angle stays in the rest band (" +
                angleBefore.ToString("F2") + " -> " +
                angleAfter.ToString("F2") + " deg)");
            Assert.That(CountAction("push"), Is.EqualTo(0),
                "no push command exists without authorized contact");
        }

        int CountAction(string action)
        {
            int n = 0;
            foreach (var t in _adapter.Trace)
                if (t.Action == action) n++;
            return n;
        }

        [UnityTest]
        public IEnumerator Loss_NeverTriggersLateForces_ThroughSceneChain()
        {
            var door = GameObject.Find("HingeDoor");
            door.transform.position = new Vector3(-0.6f, 0.5f, 0f);
            yield return null;
            _adapter.ResetObjects();
            yield return GuiConfirmDown(HingeObjectId());
            Assert.That(_adapter.hingeProcessor.HasActiveContact, Is.True);
            int appliedBefore = CountApplied();

            // THE LOSS: the scene's own replay source stops producing -
            // the FSM stale-frame path cancels the live hold
            _source.Running = false;
            _clock.AdvanceBy(2.0);
            yield return null;
            yield return null;
            yield return null;
            _adapter.OnGuiDisplacement(0f, 0f, 0.12f);
            yield return null;
            yield return null;
            Assert.That(CountApplied(), Is.EqualTo(appliedBefore),
                "after REAL tracking loss the dead episode emits no new "
                + "force command through the scene chain");
        }

        float CurrentHingeAngle()
        {
            var e = _adapter.hingeTransform.eulerAngles;
            float y = e.y;
            if (y > 180f) y -= 360f;
            return y;
        }

        int CountApplied()
        {
            int n = 0;
            foreach (var t in _adapter.Trace)
                if (t.Action == "push" || t.Action == "pull") n++;
            return n;
        }

        int HingeObjectId() => ConstrainedObjectLabBuilder.HingeObjectId;
        int DrawerObjectId() => ConstrainedObjectLabBuilder.DrawerObjectId;
    }
}
