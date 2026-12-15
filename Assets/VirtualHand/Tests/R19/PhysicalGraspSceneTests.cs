using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Tests.R19
{
    public sealed class PhysicalGraspSceneTests
    {
        const string ScenePath =
            "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";

        Scene _scene;

        [SetUp]
        public void OpenScene()
        {
            _scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert.That(_scene.IsValid() && _scene.isLoaded, Is.True);
        }

        [Test]
        public void Scene_ReusesOneProductionAuthorityChainAndRealElenaPair()
        {
            Assert.That(All<VirtualHandHost>(), Has.Length.EqualTo(1));
            Assert.That(All<HandInputRouter>(), Has.Length.EqualTo(1));
            Assert.That(All<ContactGraspLabDriver>(), Has.Length.EqualTo(1));
            Assert.That(All<PhysicalGraspExecutor>(), Has.Length.EqualTo(1));
            Assert.That(All<PhysicalGraspLabDriver>(), Has.Length.EqualTo(1));
            Assert.That(All<ElenaSkinContactSampler>(), Has.Length.EqualTo(2));
            Assert.That(GameObject.Find("FirstPersonHands_ProductionPrefab"), Is.Not.Null);

            ContactGraspLabDriver contact = All<ContactGraspLabDriver>().Single();
            PhysicalGraspExecutor executor = All<PhysicalGraspExecutor>().Single();
            PhysicalGraspLabDriver physical = All<PhysicalGraspLabDriver>().Single();
            Assert.That(contact.additionalPreviewCommandSink, Is.SameAs(executor));
            Assert.That(contact.autoRun, Is.False);
            Assert.That(contact.repositionTargetsForReplay, Is.False);
            Assert.That(contact.configureReplayHandPlacement, Is.False);
            Assert.That(physical.contactDriver, Is.SameAs(contact));
            Assert.That(physical.executor, Is.SameAs(executor));
        }

        [Test]
        public void Scene_HasThreeReusableDynamicTargetsAndNoSerializedJoint()
        {
            var driver = All<PhysicalGraspLabDriver>().Single();
            GraspGeometryTarget[] targets = driver.targets
                .OrderBy(value => value.objectId).ToArray();
            PhysicalGraspBody[] bodies = driver.physicalBodies
                .OrderBy(value => value.objectId).ToArray();
            Assert.That(targets, Has.Length.EqualTo(3));
            Assert.That(bodies, Has.Length.EqualTo(3));
            CollectionAssert.AreEqual(new[] { 101, 202, 303 }, bodies.Select(value=>value.objectId));
            // The in-hand die and pen live outside the replay registry. Both can be gazed at.
            var geometry=All<GraspGeometryTarget>();
            var allBodies=All<PhysicalGraspBody>();
            CollectionAssert.AreEquivalent(new[] {11,12,101,202,303},geometry.Select(g=>g.objectId));
            CollectionAssert.AreEquivalent(new[] {11,12,101,202,303},allBodies.Select(b=>b.objectId));
            Assert.That(geometry.Single(g=>g.targetId=="inhand_die").objectId, Is.EqualTo(11));
            Assert.That(geometry.Single(g=>g.targetId=="inhand_pen").objectId, Is.EqualTo(12));
            foreach(var target in geometry)
                Assert.That(target.GetComponent<PhysicalGraspBody>().objectId, Is.EqualTo(target.objectId));
            var table=GameObject.Find("StaticTable").GetComponent<Collider>();
            // Inactive Collider.bounds is empty at the world origin, inside the
            // table. Check the actual colliders including the pen's convex mesh.
            var parked = allBodies.Except(bodies).ToArray();
            Assert.True(parked.All(x => !x.gameObject.activeSelf));
            try
            {
                foreach (var extra in parked) extra.gameObject.SetActive(true);
                Physics.SyncTransforms();
                foreach (var extra in parked)
                    foreach (var part in extra.colliders)
                    {
                        Assert.Greater(part.bounds.size.sqrMagnitude, 0f);
                        Assert.False(part.bounds.Intersects(table.bounds), extra.name+" spawned inside table");
                        foreach (var body in allBodies.Except(new[]{extra}))
                            Assert.False(body.colliders.Any(c=>part.bounds.Intersects(c.bounds)),
                                extra.name+" overlaps body "+body.objectId);
                    }
                CollectionAssert.AreEqual(new[] { 101, 202, 303 },
                    targets.Select(value => value.objectId));
                CollectionAssert.AreEquivalent(new[]
                {
                    GraspGeometryTarget.SurfaceShape.Sphere,
                    GraspGeometryTarget.SurfaceShape.Box,
                    GraspGeometryTarget.SurfaceShape.Cylinder,
                }, targets.Select(value => value.shape));
                Assert.That(All<Joint>(), Is.Empty,
                    "a Joint may exist only after an authorized runtime Attach");

                GameObject hands = GameObject.Find("FirstPersonHands_ProductionPrefab");
                Assert.That(hands, Is.Not.Null);
                foreach (PhysicalGraspBody body in allBodies)
                {
                    Assert.That(body.TryValidate(out PhysicalGraspRefusal refusal,
                        out string reason), Is.True, refusal + ":" + reason);
                    Assert.That(body.body, Is.Not.Null);
                    Assert.That(body.body.isKinematic, Is.False);
                    Assert.That(body.body.useGravity, Is.True);
                    Assert.That(body.transform.IsChildOf(hands.transform), Is.False);
                    Assert.That(body.GetComponentsInChildren<Collider>(true)
                        .Any(value => !value.isTrigger), Is.True);
                }
            }
            finally
            {
                foreach (var extra in parked) extra.gameObject.SetActive(false);
            }

        }

        [Test]
        public void Scene_HasGoalsTableDropCatcherAndExplicitReplayLabels()
        {
            PhysicalGraspLabDriver driver = All<PhysicalGraspLabDriver>().Single();
            Assert.That(driver.goalZones, Has.Length.EqualTo(3));
            Assert.That(driver.goalZones.All(value => value != null &&
                value.objectId > 0 && value.goalZone != null && value.goalZone.isTrigger),
                Is.True);
            Assert.That(GameObject.Find("StaticTable"), Is.Not.Null);
            Assert.That(GameObject.Find("DropCatcher"), Is.Not.Null);
            Assert.That(GameObject.Find("CONTRACT_REPLAY_NotDeviceOrHumanMeasurement"),
                Is.Not.Null);
            Assert.That(PhysicalGraspLabDriver.SourceType, Is.EqualTo("REPLAY"));
            Assert.That(PhysicalGraspLabDriver.PhysicsSource,
                Is.EqualTo("UNITY_SIMULATION"));
        }

        T[] All<T>() where T : Component => _scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
    }
}
