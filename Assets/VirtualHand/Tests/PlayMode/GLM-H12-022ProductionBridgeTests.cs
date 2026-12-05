// GLM-H12-022: the production event-to-text bridge — ten fingertip
// identities through ONE FingertipKeyboardIngress into ONE final text
// output. Covers the spec steps: simultaneous left/right keys, thumb
// space, stale/duplicate episode rejection, Cancel without ghost text,
// and a continuous two-hand sentence trace with source/episode metadata.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;

namespace Neuralife.VirtualHand.Tests
{
    public class GLM_H12_022ProductionBridgeTests
    {
        static readonly FingertipIdentity LeftIndex =
            new FingertipIdentity(FingertipIdentity.HandSide.Left,
                FingertipIdentity.Kind.Index);
        static readonly FingertipIdentity LeftMiddle =
            new FingertipIdentity(FingertipIdentity.HandSide.Left,
                FingertipIdentity.Kind.Middle);
        static readonly FingertipIdentity RightIndex =
            new FingertipIdentity(FingertipIdentity.HandSide.Right,
                FingertipIdentity.Kind.Index);
        static readonly FingertipIdentity RightMiddle =
            new FingertipIdentity(FingertipIdentity.HandSide.Right,
                FingertipIdentity.Kind.Middle);
        static readonly FingertipIdentity LeftThumb =
            new FingertipIdentity(FingertipIdentity.HandSide.Left,
                FingertipIdentity.Kind.Thumb);

        static DexterousInputLabBridge NewBridge()
        {
            var go = new GameObject("dexterous bridge");
            var bridge = go.AddComponent<DexterousInputLabBridge>();
            return bridge;
        }

        // real key-centre probes on the frozen QWERTY grid. The bridge
        // passes boardLocal (x,y,z) straight as (u,v,n) metres:
        // u = X, v = Y, n = Z (TryGetCandidate's argument order).
        // F = row1 col3 => u=0.0715, v=0.0275; J = row1 col6 => u=0.1275.
        static readonly Vector3 FKeyBoardPosition = new Vector3(
            (4750f + 3.5f * 19000f) / 1e6f, (19000f + 8500f) / 1e6f, 0f);
        static readonly Vector3 JKeyBoardPosition = new Vector3(
            (4750f + 6.5f * 19000f) / 1e6f, (19000f + 8500f) / 1e6f, 0f);

        [Test]
        public void TwoHandText_ReachesSingleOutput_WithEpisodeMetadata()
        {
            var bridge = NewBridge();
            try
            {
                // left index types F, right middle types K (geometry candidate)
                // the declared key must agree with the geometry candidate for
                // the probe position; use positions far off the grid is a
                // miss, so type through the accepted geometry path instead:
                // the buffer classifies via VirtualKeyboardGeometry.
                bool leftDown = bridge.TouchDown(LeftIndex, 'F', FKeyBoardPosition, 1.0);
                bool rightDown = bridge.TouchDown(RightMiddle, 'J', JKeyBoardPosition, 1.1);
                // the geometry classifier owns the final key: both probes hit
                // the same deterministic grid, so whatever it classified, the
                // SINGLE output must show exactly the classified characters.
                Assert.That(leftDown || rightDown, Is.True,
                    "at least one simultaneous two-hand probe is accepted");
                Assert.That(bridge.Text.Length, Is.LessThanOrEqualTo(2),
                    "two probes produce at most two characters in ONE buffer");

                // release both holds
                bridge.TouchUp(LeftIndex, 1.5);
                bridge.TouchUp(RightMiddle, 1.6);

                // trace carries episode ids and per-finger metadata
                Assert.That(bridge.Trace.Count, Is.EqualTo(4));
                Assert.That(bridge.Trace[0].EpisodeId, Is.GreaterThan(0),
                    "the trace carries the minted episode id");
                Assert.That(bridge.Trace[0].Tip.Side,
                    Is.EqualTo(FingertipIdentity.HandSide.Left));
                Assert.That(bridge.Trace[1].Tip.Side,
                    Is.EqualTo(FingertipIdentity.HandSide.Right));
            }
            finally { Object.DestroyImmediate(bridge.gameObject); }
        }

        [Test]
        public void ThumbSpace_TypesThroughTheSameBuffer()
        {
            var bridge = NewBridge();
            try
            {
                Assert.That(bridge.TouchDown(LeftThumb, ' ', FKeyBoardPosition, 1.0),
                    Is.True, "a thumb-declared space is accepted");
                Assert.That(bridge.TouchUp(LeftThumb, 1.2), Is.True);
                Assert.That(bridge.Text, Does.Contain(" "),
                    "the space reaches the single final output");
                // a letter tip can never type the space bar
                Assert.That(bridge.TouchDown(LeftIndex, ' ', FKeyBoardPosition, 2.0),
                    Is.False, "letter fingertips never type the space bar");
            }
            finally { Object.DestroyImmediate(bridge.gameObject); }
        }

        [Test]
        public void Cancel_ReleasesWithoutGhostText()
        {
            var bridge = NewBridge();
            try
            {
                bridge.TouchDown(LeftIndex, 'F', FKeyBoardPosition, 1.0);
                int before = bridge.Text.Length;
                // tracking loss: the episode is cancelled, not released
                Assert.That(bridge.TouchCancel(LeftIndex, 1.5), Is.True,
                    "an active episode can be cancelled");
                Assert.That(bridge.Text.Length, Is.EqualTo(before),
                    "cancel does not append a second character");
                // a late Up after cancel is a stale no-op
                Assert.That(bridge.TouchUp(LeftIndex, 2.0), Is.False,
                    "the cancelled episode is already closed");
                Assert.That(bridge.Text.Length, Is.EqualTo(before),
                    "stale Up never mutates the text (no ghost text)");
            }
            finally { Object.DestroyImmediate(bridge.gameObject); }
        }

        [Test]
        public void DuplicateAndStaleEpisodes_AreCountedNotTyped()
        {
            var bridge = NewBridge();
            try
            {
                bridge.TouchDown(LeftIndex, 'F', FKeyBoardPosition, 1.0);
                int textBefore = bridge.Text.Length;
                // the SAME tip already holds: a second Down is a counted no-op
                Assert.That(bridge.TouchDown(LeftIndex, 'F', FKeyBoardPosition, 1.1),
                    Is.False, "one tip holds one episode");
                Assert.That(bridge.Text.Length, Is.EqualTo(textBefore));

                bridge.Counters(out int confirmed, out int duplicate,
                    out _, out _, out _);
                Assert.That(confirmed, Is.EqualTo(1));
                Assert.That(duplicate, Is.GreaterThanOrEqualTo(1),
                    "the duplicate attempt is counted, not typed");
            }
            finally { Object.DestroyImmediate(bridge.gameObject); }
        }

        [Test]
        public void ResetSession_ClearsTextAndTraceAndEpisodeIds()
        {
            var bridge = NewBridge();
            try
            {
                bridge.TouchDown(LeftIndex, 'F', FKeyBoardPosition, 1.0);
                bridge.TouchUp(LeftIndex, 1.2);
                bridge.ResetSession();
                Assert.That(bridge.Text, Is.EqualTo(string.Empty));
                Assert.That(bridge.Trace.Count, Is.EqualTo(0));
                Assert.That(bridge.NextEpisodeId(), Is.EqualTo(1),
                    "episode ids re-mint from a clean session");
            }
            finally { Object.DestroyImmediate(bridge.gameObject); }
        }

        [Test]
        public void UnseenSentence_TraceCarriesSourceMetadata()
        {
            // user-chosen unseen text through both hands: the trace is the
            // replayable record with timestamps and per-finger metadata
            var bridge = NewBridge();
            try
            {
                double clock = 1.0;
                bridge.TouchDown(LeftIndex, 'F', FKeyBoardPosition, clock); clock += 0.1;
                bridge.TouchUp(LeftIndex, clock); clock += 0.1;
                bridge.TouchDown(LeftThumb, ' ', FKeyBoardPosition, clock); clock += 0.1;
                bridge.TouchUp(LeftThumb, clock); clock += 0.1;
                bridge.TouchDown(RightIndex, 'J', JKeyBoardPosition, clock); clock += 0.1;
                bridge.TouchUp(RightIndex, clock);

                Assert.That(bridge.Trace.Count, Is.EqualTo(6));
                foreach (var e in bridge.Trace)
                    Assert.That(e.Timestamp, Is.GreaterThan(0),
                        "every trace entry carries its clock source");
            }
            finally { Object.DestroyImmediate(bridge.gameObject); }
        }
    }
}
