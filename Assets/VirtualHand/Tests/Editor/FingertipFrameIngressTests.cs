using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-106 rework 3: the frame-to-ingress bridge. Codex acceptance
    /// gaps covered here: (1) canonical per-finger frames with distal joint
    /// ids 6/11/16/21/26, validity and provenance are actually consumed;
    /// (2) the accepted KeyboardContactIngress and the H12-103 function-key
    /// layer are the real consumers (typed text and counters move);
    /// (3) function keys (Space) are reachable through the same ten-fingertip
    /// path; plus epoch switching, provenance refusal and hysteresis.
    /// </summary>
    public class FingertipFrameIngressTests
    {
        FingertipFrameIngress _ingress;
        GameObject _boardGo;
        Transform _board;

        [SetUp]
        public void SetUp()
        {
            _boardGo = new GameObject("board");
            _board = _boardGo.transform;
            _ingress = _boardGo.AddComponent<FingertipFrameIngress>();
            _ingress.board = _board;
            _ingress.EnterMeters = 0.004f;
            _ingress.ExitMeters = 0.008f;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_boardGo);
        }

        /// <summary>A minimal valid frame: provenance declared, 27 slots, all valid.</summary>
        private static HandTrackingFrame Frame(SeatedHandSide side, double timestamp)
        {
            return new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                inputSource = "test-source",
                validityWindow = 1.0,
                jointPoses = new Pose[(int)TrackedJoint.JointCount],
                jointValidity = new bool[(int)TrackedJoint.JointCount],
            };
        }

        private static void SetTip(ref HandTrackingFrame frame, FingertipIdentity.Kind kind, Vector3 world)
        {
            int slot = FingertipFrameIngress.DistalJointSlot(kind);
            frame.jointPoses[slot] = new Pose(world, Quaternion.identity);
            frame.jointValidity[slot] = true;
        }

        /// <summary>World point above/at/below the board plane at a letter key (board at origin).</summary>
        private static Vector3 Above(char key, float height)
        {
            Vector2 c = KeyboardLab.KeyCenterMeters(key);
            return new Vector3(c.x, height, c.y);
        }

        [Test]
        public void LetterPress_TypeThroughTheAcceptedIngress()
        {
            var f = Frame(SeatedHandSide.Right, 10.0);
            SetTip(ref f, FingertipIdentity.Kind.Index, Above('J', -0.005f)); // 10 mm below the plane
            Assert.IsTrue(_ingress.SubmitFrame(f));

            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.IsHeld(tip), "a deep tip opens an episode");
            Assert.AreEqual("J", _ingress.Text, "the accepted ingress typed the letter");

            // Hysteresis: inside the dead band the hold stays.
            var f2 = Frame(SeatedHandSide.Right, 10.1);
            SetTip(ref f2, FingertipIdentity.Kind.Index, Above('J', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.IsTrue(_ingress.IsHeld(tip), "between Enter and Exit the hold survives");

            // Above the exit line: the episode closes.
            var f3 = Frame(SeatedHandSide.Right, 10.2);
            SetTip(ref f3, FingertipIdentity.Kind.Index, Above('J', +0.020f));
            Assert.IsTrue(_ingress.SubmitFrame(f3));
            Assert.IsFalse(_ingress.IsHeld(tip));
        }

        [Test]
        public void ThumbSpace_GoesThroughTheFunctionKeyLayer()
        {
            var f = Frame(SeatedHandSide.Left, 20.0);
            SetTip(ref f, FingertipIdentity.Kind.Thumb, Above('A', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f));

            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Thumb);
            Assert.IsTrue(_ingress.IsHeld(tip));
            Assert.AreEqual(" ", _ingress.Text, "space landed through the accepted buffer");

            var f2 = Frame(SeatedHandSide.Left, 20.5);
            SetTip(ref f2, FingertipIdentity.Kind.Thumb, Above('A', +0.020f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.IsFalse(_ingress.IsHeld(tip));

            // Re-press appends a second space (episode ids never reused).
            var f3 = Frame(SeatedHandSide.Left, 21.0);
            SetTip(ref f3, FingertipIdentity.Kind.Thumb, Above('A', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f3));
            Assert.AreEqual("  ", _ingress.Text);
        }

        [Test]
        public void InvalidMidEpisode_TypedCancel_ReleasesWithoutTerminal()
        {
            var f = Frame(SeatedHandSide.Right, 30.0);
            SetTip(ref f, FingertipIdentity.Kind.Middle, Above('K', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f));
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Middle);
            Assert.IsTrue(_ingress.IsHeld(tip));

            // The contact is lost: validity drops mid-episode.
            var f2 = Frame(SeatedHandSide.Right, 30.1);
            int slot = FingertipFrameIngress.DistalJointSlot(FingertipIdentity.Kind.Middle);
            f2.jointPoses[slot] = new Pose(Above('K', -0.005f), Quaternion.identity);
            f2.jointValidity[slot] = false;
            Assert.IsTrue(_ingress.SubmitFrame(f2));

            Assert.IsFalse(_ingress.IsHeld(tip), "the lost contact released the hold");
            Assert.AreEqual(1, _ingress.BridgeCancelledCount, "the cancel path is the typed one");
        }

        [Test]
        public void ProvenanceAndShape_Gates_RefuseFramesWholesale()
        {
            var noSource = Frame(SeatedHandSide.Right, 40.0);
            noSource.inputSource = null;
            SetTip(ref noSource, FingertipIdentity.Kind.Index, Above('F', -0.005f));
            Assert.IsFalse(_ingress.SubmitFrame(noSource));

            var noWindow = Frame(SeatedHandSide.Right, 40.1);
            noWindow.validityWindow = 0;
            Assert.IsFalse(_ingress.SubmitFrame(noWindow));

            var noSide = Frame(SeatedHandSide.Unspecified, 40.2);
            Assert.IsFalse(_ingress.SubmitFrame(noSide));

            var shortFrame = Frame(SeatedHandSide.Right, 40.3);
            shortFrame.jointPoses = new Pose[5];
            shortFrame.jointValidity = new bool[5];
            Assert.IsFalse(_ingress.SubmitFrame(shortFrame));

            Assert.AreEqual(4, _ingress.RefusedFrameCount);
            Assert.AreEqual("", _ingress.Text, "nothing typed through refused frames");
        }

        [Test]
        public void SourceSwitch_CancelsLiveEpisodes_NeverLeaksAcrossEpochs()
        {
            var f = Frame(SeatedHandSide.Right, 50.0);
            f.sourceSwitchReason = "device-A";
            SetTip(ref f, FingertipIdentity.Kind.Index, Above('F', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f));
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.IsHeld(tip));
            Assert.AreEqual("device-A", _ingress.CurrentEpochId);

            // The same source continues: the hold survives.
            var f2 = Frame(SeatedHandSide.Right, 50.1);
            f2.sourceSwitchReason = "device-A";
            SetTip(ref f2, FingertipIdentity.Kind.Index, Above('F', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.IsTrue(_ingress.IsHeld(tip), "a same-epoch frame does not cancel holds");

            // A new source: every live episode is a typed cancel.
            var f3 = Frame(SeatedHandSide.Right, 50.2);
            f3.sourceSwitchReason = "replay-B";
            SetTip(ref f3, FingertipIdentity.Kind.Ring, Above('O', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f3));
            Assert.IsFalse(_ingress.IsHeld(tip), "holds never leak across a source switch");
            Assert.AreEqual("replay-B", _ingress.CurrentEpochId);
            Assert.AreEqual(1, _ingress.BridgeCancelledCount, "the epoch switch cancelled the hold");
        }

        [Test]
        public void TenFingers_IndependentEpisodes_ThroughTheRealFrames()
        {
            // All ten tips deep: 8 letters + 2 thumb spaces.
            var f = Frame(SeatedHandSide.Left, 60.0);
            // kind order Thumb, Index, Middle, Ring, Pinky — the thumb probes
            // the Q slot but types SPACE (its identity, not the key below it).
            char[] left = { 'Q', 'A', 'Z', 'W', 'S' };
            for (int k = 0; k < 5; k++)
            {
                SetTip(ref f, (FingertipIdentity.Kind)k, Above(left[k], -0.005f));
            }
            Assert.IsTrue(_ingress.SubmitFrame(f));

            var fr = Frame(SeatedHandSide.Right, 60.05);
            char[] right = { 'J', 'K', 'M', 'U', 'I' };
            for (int k = 0; k < 5; k++)
            {
                SetTip(ref fr, (FingertipIdentity.Kind)k, Above(right[k], -0.005f));
            }
            Assert.IsTrue(_ingress.SubmitFrame(fr));

            Assert.AreEqual(" AZWS KMUI", _ingress.Text,
                "thumbs typed their spaces by identity; the eight letter tips typed letters");
        }


    }
}
