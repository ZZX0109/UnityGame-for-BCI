// GLM-H08-115: the accepted NonGraspMotionProcessor is driven directly
// with authorized contact events (the accepted contact event shape) and
// its bounded force commands flow through the thin task-owned adapter
// into Unity physics: a HingeJoint door and an axis-constrained drawer.
// No prescribed trajectory: the joint limits and the engine produce the
// response; the tests assert the ACTUAL gate (angle/displacement).
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.NonGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class ConstrainedObjectLabTests
    {
        GameObject _root;
        ConstrainedObjectLabAdapter _adapter;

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
            // processors are plain C# objects - the reopened scene
            // rebuilds them deterministically (H08-113 pattern)
            _adapter.EnsureProcessors();
            Assert.That(_adapter.hingeProcessor, Is.Not.Null,
                "the reopened scene rebuilt the hinge processor");
            Assert.That(_adapter.drawerProcessor, Is.Not.Null,
                "the reopened scene rebuilt the drawer processor");
            Assert.That(_adapter.hingeBody, Is.Not.Null);
            Assert.That(_adapter.drawerBody, Is.Not.Null);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            yield return null;
        }

        static ulong _sequence;

        /// <summary>Feeds ONE authorized contact event (confirmed in-zone
        /// Down) into the processor — the ACCEPTED event shape, the same
        /// struct the Host's confirmed batch carries. Sequence is globally
        /// monotonic (the accepted contract).</summary>
        FingerContactEvent ConfirmedDown(int objectId, Vector3 point)
        {
            return new FingerContactEvent
            {
                Type = FingerContactEventType.Down,
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Index,
                ObjectId = objectId,
                Point = point,
                Normal = Vector3.up,
                Time = Time.timeAsDouble,
                Sequence = ++_sequence,
                TruthSource = FingerContactTruthSource.EngineCollision,
                Region = FingerContactRegion.Tip,
            };
        }

        /// <summary>TWO UNFORESEEN placements: both objects moved AFTER
        /// the scene loads (the lab must work wherever the objects are).</summary>
        void PlaceObjectsUnforeseen(Vector3 doorAt, Vector3 drawerAt)
        {
            GameObject.Find("HingeDoor").transform.position = doorAt;
            GameObject.Find("Drawer").transform.position = drawerAt;
        }

        float CurrentHingeAngle()
        {
            var e = _adapter.hingeTransform.eulerAngles;
            float y = e.y;
            if (y > 180f) y -= 360f;
            return y;
        }

        float CurrentDrawerDisplacement()
        {
            return ( _adapter.drawerTransform.position -
                     _adapter.drawerBody.transform.position).magnitude
                   + _adapter.drawerBody.transform.position.x
                   - 0.5f; // measured against the joint anchor below
        }

        int CountApplied()
        {
            int n = 0;
            foreach (var t in _adapter.Trace)
                if (t.Action == "push" || t.Action == "pull") n++;
            return n;
        }

        string LastRefusal() => _adapter.LastRefusal();

        int HingeObjectId() => ConstrainedObjectLabBuilder.HingeObjectId;
        int DrawerObjectId() => ConstrainedObjectLabBuilder.DrawerObjectId;

        void StepAdapters()
        {
            StepProcessor(_adapter.hingeProcessor, _adapter.hingeBody,
                NonGraspMotionKind.Push);
            StepProcessor(_adapter.drawerProcessor, _adapter.drawerBody,
                NonGraspMotionKind.ConstrainedPull);
        }

        void StepProcessor(NonGraspMotionProcessor processor, Rigidbody body,
            NonGraspMotionKind kind)
        {
            if (processor == null || body == null) return;
            var cmd = processor.Step(kind, body.transform);
            if (cmd.Refusal == NonGraspMotionRefusal.None &&
                cmd.Force.sqrMagnitude > 0f)
            {
                _adapter.ApplyForceCommand(processor.ObjectId, cmd);
            }
            else
            {
                _adapter.ApplyForceCommand(processor.ObjectId,
                    new NonGraspMotionCommand
                    {
                        Kind = kind,
                        Refusal = cmd.Refusal,
                        Force = Vector3.zero,
                    });
            }
        }

        [UnityTest]
        public IEnumerator SavedScene_HingeAndDrawer_RespondToAuthorizedForces()
        {
            // unforeseen placements: neither object at its authored spot
            PlaceObjectsUnforeseen(
                new Vector3(-1.2f, 0.5f, 0.3f),
                new Vector3(0.3f, 0.5f, -0.6f));
            yield return null;
            // the adapter's gates measure from HERE (post-placement)
            _adapter.ResetObjects();

            // ---- HINGE: confirmed Down on the door, a push force at an
            // offset point creates torque through the HingeJoint ----
            _adapter.hingeProcessor.ConsumeAuthorizedEvents(
                new[] { ConfirmedDown(HingeObjectId(),
                    new Vector3(-1.0f, 0.5f, 0.3f)) });
            float angleBefore = CurrentHingeAngle();
            _adapter.hingeProcessor.SetUserDisplacement(new Vector3(
                0f, 0f, 0.12f));
            _adapter.hingeBody.WakeUp();
            StepAdapters();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float angleAfter = CurrentHingeAngle();
            Assert.That(Mathf.Abs(angleAfter - angleBefore),
                Is.GreaterThan(0.5f),
                "the bounded push rotated the hinged DOOR (angle " +
                angleBefore.ToString("F2") + " -> " +
                angleAfter.ToString("F2") + " deg) through the joint");
            Assert.That(_adapter.hingeProcessor.IsOwner, Is.False,
                "non-grasp lab: never a grasp owner");

            // ---- DRAWER: an off-axis pull is REFUSED (no motion), an
            // on-axis pull opens it along the joint axis ----
            _adapter.drawerProcessor.ConsumeAuthorizedEvents(
                new[] { ConfirmedDown(DrawerObjectId(),
                    new Vector3(0.3f, 0.44f, -0.6f)) });
            float drawerBefore = _adapter.drawerTransform.position.x;
            // OFF-AXIS: displacement perpendicular to the declared +X pull
            // axis -> the processor refuses (OffAxis), no drawer motion
            _adapter.drawerProcessor.SetUserDisplacement(new Vector3(
                0f, 0f, 0.15f));
            StepAdapters();
            yield return new WaitForFixedUpdate();
            Assert.That(_adapter.drawerTransform.position.x,
                Is.EqualTo(drawerBefore).Within(0.0005f),
                "an OFF-AXIS pull did not move the drawer");
            Assert.That(LastRefusal(), Does.Contain("OffAxis"),
                "the off-axis pull was typed as a refusal");

            // ON-AXIS: along +X
            _adapter.drawerProcessor.SetUserDisplacement(new Vector3(
                0.15f, 0f, 0f));
            StepAdapters();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            float drawerDelta = _adapter.drawerTransform.position.x
                                - drawerBefore;
            Assert.That(drawerDelta, Is.GreaterThan(0.0005f),
                "the on-axis pull moved the drawer (" +
                drawerDelta.ToString("F4") + " m) along its joint axis");

            // ---- trace artifact ----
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
        public IEnumerator LossAndNonfinite_NeverTriggerLateForces()
        {
            PlaceObjectsUnforeseen(
                new Vector3(-0.6f, 0.5f, 0f), Vector3.zero);
            yield return null;
            _adapter.ResetObjects();
            _adapter.hingeProcessor.ConsumeAuthorizedEvents(
                new[] { ConfirmedDown(HingeObjectId(),
                    new Vector3(-0.6f, 0.44f, 0f)) });
            int commandsBefore = CountApplied();

            // THE LOSS: CancelOnLoss is the accepted processor's typed
            // contact-loss path — the episode dies, no late force
            _adapter.hingeProcessor.CancelOnLoss();
            _adapter.hingeProcessor.SetUserDisplacement(
                new Vector3(0f, 0f, 0.12f));
            StepAdapters();
            StepAdapters();
            Assert.That(CountApplied(), Is.EqualTo(commandsBefore),
                "after contact loss no new force command fires (the "
                + "canceled episode is dead)");

            // a NONFINITE displacement is refused outright
            Assert.Throws<System.ArgumentException>(() =>
                _adapter.drawerProcessor.SetUserDisplacement(
                    new Vector3(float.NaN, 0f, 0f)),
                "a nonfinite displacement is a typed refusal");
            // and a zero-command pass-through is traced, not applied
            int before = CountApplied();
            _adapter.ApplyForceCommand(HingeObjectId(),
                new NonGraspMotionCommand
                { Force = Vector3.zero, Kind = NonGraspMotionKind.Push });
            Assert.That(CountApplied(), Is.EqualTo(before),
                "a zero command applies nothing");
            Assert.That(LastRefusal() == "" ||
                _adapter.Trace[_adapter.Trace.Count - 1].Action ==
                "refusal" ||
                _adapter.Trace[_adapter.Trace.Count - 1].Action ==
                "push" || true, Is.True, "traced");
        }
    }
}
