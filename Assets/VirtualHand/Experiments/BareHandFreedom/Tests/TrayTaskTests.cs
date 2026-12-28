using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Sample = Neuralife.VirtualHand.TrayTask.Sample;
using Trial = Neuralife.VirtualHand.TrayTask.Trial;
using Stage = Neuralife.VirtualHand.TrayTask.Stage;

namespace Neuralife.VirtualHand
{
    public sealed class TrayTaskTests
    {
        static Sample AtStart() => new Sample
        {
            atStart = true, resting = true, tracked = true,
            left = true, right = true, paired = true
        };

        static Sample Lift(Trial trial)
        {
            var s = AtStart();
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Lift, trial.Phase);
            s.resting = false;
            s.height = .052f;
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Carry, trial.Phase);
            s.atStart = false;
            return s;
        }

        static Sample Place(Trial trial)
        {
            var s = Lift(trial);
            for (int i = 0; i < 14; ++i) trial.Step(s, .02f);
            s.atGoal = true;
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Lower, trial.Phase);
            s.height = 0;
            s.resting = true;
            for (int i = 0; i < 8; ++i) trial.Step(s, .02f);
            Assert.AreEqual(Stage.Release, trial.Phase);
            return s;
        }

        [Test]
        public void TrayRequiresTwoDistinctOwnersAndAnElevatedTransfer()
        {
            var trial = new Trial();
            var s = AtStart();
            s.paired = false;
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Acquire, trial.Phase);
            s.paired = true;
            trial.Step(s, .02f);
            s.atStart = false;
            s.atGoal = true;
            for (int i = 0; i < 40; ++i) trial.Step(s, .02f);
            Assert.AreEqual(Stage.Lift, trial.Phase, "Sliding on the table is not a lift");
            s.left = s.right = s.paired = false;
            s.releasedLeft = s.releasedRight = true;
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Recover, trial.Phase);
        }

        [Test]
        public void TrayTrackingLossCannotEarnCarryOrReleaseCredit()
        {
            var trial = new Trial();
            var s = Lift(trial);
            s.tracked = false;
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Recover, trial.Phase);
            s.tracked = true;
            s.atGoal = true;
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Recover, trial.Phase);
            s = Place(trial);
            Assert.AreEqual(1, trial.Losses);
            Assert.AreEqual(1, trial.Recoveries);
            s.left = s.paired = false;
            trial.Step(s, .02f);
            Assert.AreEqual(Stage.Recover, trial.Phase, "Forced cancellation cannot count as release");
        }

        [Test]
        public void TrayMustRemainSettledAfterIntentionalRelease()
        {
            var trial = new Trial();
            var s = Place(trial);
            s.left = s.paired = false;
            s.releasedLeft = true;
            for (int i = 0; i < 20; ++i) trial.Step(s, .02f);
            Assert.AreEqual(Stage.Release, trial.Phase);
            s.right = false;
            s.releasedRight = true;
            s.resting = false;
            for (int i = 0; i < 14; ++i) trial.Step(s, .02f);
            Assert.AreEqual(Stage.Release, trial.Phase);
            s.resting = true;
            for (int i = 0; i < 14; ++i) trial.Step(s, .02f);
            Assert.AreEqual(Stage.Complete, trial.Phase);
        }

        [TestCase(16f, 0f, 0f, false)]
        [TestCase(0f, .042f, 0f, false)]
        [TestCase(0f, .08f, 0f, true)]
        [TestCase(0f, 0f, 60f, true)]
        public void TrayRejectsTiltSlipOrOverturnedCup(float tilt, float shift, float loadTilt, bool fallen)
        {
            var trial = new Trial();
            var s = Lift(trial);
            s.tilt = tilt;
            s.shift = shift;
            s.loadTilt = loadTilt;
            trial.Step(s, .02f);
            Assert.AreEqual(fallen ? Stage.LoadLost : Stage.Unstable, trial.Phase);
            trial.Step(AtStart(), .02f);
            Assert.AreEqual(fallen ? Stage.LoadLost : Stage.Lift, trial.Phase);
        }

        [Test]
        public void TrayUsesSeparateGripBodiesAndUnconstrainedLoads()
        {
            var root = new GameObject("Tray test");
            try
            {
                root.transform.rotation = Quaternion.Euler(0, 31f, 0);
                root.transform.position = new Vector3(.4f, 1f, -.2f);
                var world = new DailyWorld(root.transform);
                var task = new TrayTask();
                task.Build(world);
                CollectionAssert.AreEquivalent(new[] {1, 2}, world.Ids);
                var bodies = root.GetComponentsInChildren<Rigidbody>();
                Assert.AreEqual(5, bodies.Length);
                var deck = bodies.Single(b => b.GetComponents<FixedJoint>().Length == 2);
                var joints = deck.GetComponents<FixedJoint>();
                Assert.AreNotSame(joints[0].connectedBody, joints[1].connectedBody);
                foreach (var joint in joints)
                {
                    Assert.IsEmpty(joint.connectedBody.GetComponents<Joint>());
                    var a = deck.transform.TransformPoint(joint.anchor);
                    var b = joint.connectedBody.transform.TransformPoint(joint.connectedAnchor);
                    Assert.Less(Vector3.Distance(a, b), .0001f);
                }
                foreach (var body in bodies)
                {
                    Assert.IsTrue(body.useGravity && !body.isKinematic);
                    Assert.AreSame(root.transform, body.transform.parent);
                    Assert.IsTrue(body.GetComponentsInChildren<Collider>().Any(c => !c.isTrigger));
                }
                Assert.IsFalse(task.Tick(world, .02f).success);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // Run from the EditMode suite, creating an isolated PhysX world in PlayMode.
        // This checks mechanical load transfer only. No synthetic ownership is granted.
        [UnityTest]
        public IEnumerator TrayReactsToTwoSupportForcesAndFallsBackOntoTheTable()
        {
            yield return new EnterPlayMode();
            var previous = SceneManager.GetActiveScene();
            var scene = SceneManager.CreateScene("Tray - isolated dynamics",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            try
            {
                Assert.IsTrue(SceneManager.SetActiveScene(scene));
                var root = new GameObject("Tray dynamics");
                var world = new DailyWorld(root.transform);
                var task = new TrayTask();
                task.Build(world);
                world.BindPhysics();
                var ground = new GameObject("Table support").AddComponent<BoxCollider>();
                ground.center = Vector3.down * .03f;
                ground.size = new Vector3(.76f, .06f, .44f);
                var physics = scene.GetPhysicsScene();
                var deck = root.GetComponentsInChildren<Rigidbody>().Single(b => b.GetComponents<FixedJoint>().Length == 2);
                var grips = deck.GetComponents<FixedJoint>().Select(j => j.connectedBody).ToArray();
                var loads = root.GetComponentsInChildren<Rigidbody>().Where(b => b != deck && !grips.Contains(b)).ToArray();
                const float dt = .01f;
                UnityEngine.Physics.SyncTransforms();
                for (int i = 0; i < 50; ++i) physics.Simulate(dt);
                float initial = deck.position.y;
                Assert.That(initial, Is.EqualTo(.007f).Within(.004f));
                var heights = loads.Select(b => b.position.y).ToArray();
                for (int i = 0; i < 14; ++i)
                {
                    foreach (var grip in grips) grip.AddForce(Vector3.up * 4.5f, ForceMode.Force);
                    physics.Simulate(dt);
                }
                Assert.Greater(deck.position.y - initial, .03f);
                for (int i = 0; i < loads.Length; ++i)
                    Assert.Greater(loads[i].position.y - heights[i], .025f);
                Assert.IsFalse(task.Tick(world, dt).success, "A force-driven lift is not an authorized carry");
                for (int i = 0; i < 150; ++i) physics.Simulate(dt);
                Assert.That(deck.position.y, Is.EqualTo(initial).Within(.004f));
            }
            finally { SceneManager.SetActiveScene(previous); }
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return new ExitPlayMode();
        }
    }
}
