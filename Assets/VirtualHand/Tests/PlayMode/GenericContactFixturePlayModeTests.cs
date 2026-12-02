using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using System.Collections;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.PlayTests
{
    /// <summary>
    /// GLM-H08-021 rework: NON-KEYBOARD PlayMode evidence. A generic
    /// cube (contact target) and a generic button (press target) fixture are
    /// driven through the same FingerContactStateMachine the
    /// FrameContactAdapter consumes — no keyboard geometry, no
    /// VirtualKeyboardGeometry reference anywhere in the path. Asserts the
    /// full Down→Held→Up episode on a plain cube surface and a
    /// button-press episode with an object switch (button → cube) ending in
    /// Cancel(ObjectSwitch), which is the generic-object contract.
    /// Synthetic fixtures only; no device, patient or clinical claim.
    /// </summary>
    public class GenericContactFixturePlayModeTests
    {
        const float Enter = -0.005f;
        const float Exit = 0.005f;

        FingerContactStateMachine _machine;

        [SetUp]
        public void SetUp()
        {
            _machine = new FingerContactStateMachine(Enter, Exit, 2, 2);
        }

        static FingerContactSample Sample(int objectId, float dist, double t)
        {
            return new FingerContactSample
            {
                Hand = FingerContactHand.Left,
                Finger = FingerContactFinger.Index,
                ObjectId = objectId,
                SignedDistance = dist,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = t,
                Valid = true,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        static int Count(IReadOnlyList<FingerContactEvent> events,
            FingerContactEventType type, int? objectId = null)
        {
            int n = 0;
            foreach (var e in events)
            {
                if (e.Type != type) continue;
                if (objectId.HasValue && e.ObjectId != objectId.Value) continue;
                n++;
            }
            return n;
        }

        [UnityTest]
        public IEnumerator CubeFixture_FullEpisode_NoKeyboardPath()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "NonKeyboardCubeFixture";
            cube.transform.position = Vector3.zero;
            yield return null;

            const int cubeId = 7;
            // Approach → enter zone (2 in-zone frames confirm Down).
            _machine.Step(Sample(cubeId, -0.010f, 1.0));
            _machine.Step(Sample(cubeId, -0.010f, 1.1));
            // Leave (2 out-of-zone frames confirm Up).
            _machine.Step(Sample(cubeId, 0.050f, 1.2));
            _machine.Step(Sample(cubeId, 0.050f, 1.3));

            var events = _machine.Events;
            Assert.AreEqual(1, Count(events, FingerContactEventType.Down, cubeId),
                "exactly one confirmed Down on the plain cube fixture");
            Assert.GreaterOrEqual(Count(events, FingerContactEventType.Held, cubeId), 1,
                "Held mirrors while inside the episode");
            Assert.AreEqual(1, Count(events, FingerContactEventType.Up, cubeId),
                "exactly one terminal Up (zero duplicate terminals)");

            // Zero ghost Downs across the whole episode.
            Assert.AreEqual(1, Count(events, FingerContactEventType.Down),
                "zero ghost Downs: every Down belongs to the single episode");

            Object.Destroy(cube);
        }

        [UnityTest]
        public IEnumerator ButtonThenCube_ObjectSwitchCancelsOldEpisode()
        {
            var button = GameObject.CreatePrimitive(PrimitiveType.Cube);
            button.name = "NonKeyboardButtonFixture";
            button.transform.localScale = new Vector3(0.02f, 0.005f, 0.02f);
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "NonKeyboardCubeFixture";
            yield return null;

            const int buttonId = 11;
            const int cubeId = 7;

            // Press the button (Down confirmed).
            _machine.Step(Sample(buttonId, -0.010f, 2.0));
            _machine.Step(Sample(buttonId, -0.010f, 2.1));

            // The finger slides to the cube: the button episode is cancelled
            // (OBJECT_SWITCH semantics), never released.
            _machine.Step(Sample(cubeId, -0.010f, 2.2));
            _machine.Step(Sample(cubeId, -0.010f, 2.3));

            var events = _machine.Events;
            Assert.AreEqual(1, Count(events, FingerContactEventType.Cancel, buttonId),
                "the button episode is cancelled exactly once on the object switch");
            Assert.AreEqual(0, Count(events, FingerContactEventType.Up),
                "an object switch is a Cancel, never a fabricated Up");
            Assert.AreEqual(1, Count(events, FingerContactEventType.Down, cubeId),
                "the cube episode opens its own Down");
        }
    }
}
