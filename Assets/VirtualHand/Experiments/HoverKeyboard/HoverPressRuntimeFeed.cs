// GLM-H13-102 r4 (review v12): the PRODUCTION runtime feed for the saved
// bilateral hover-press lab. The review found QueueRuntimeFrame and
// NotifyCalibrationChanged had no callers outside gate/tests and the saved
// scene had no hands, no live authorized frame source and no
// depth/direction/source/text UI. This component is the composition root
// the scene builder wires:
//   - it synthesizes BILATERAL ten-tip MANUAL frames from two visible
//     operator-driven probe anchors and queues them every Update through
//     HoverPressFrameGate.QueueRuntimeFrame (the gate's own Update drains
//     them through the same preflight path the tests drive);
//   - it watches the ACCEPTED H13-101 SpatialKeyboardCalibrationLab
//     Profile.Revision and forwards every change to
//     HoverPressFrameGate.NotifyCalibrationChanged, so a board pose or
//     personal-scale change resets trajectories and the accepted ingress
//     cancels live holds through its own masked-frame path;
//   - it renders the live depth, direction, source label, calibration
//     revision, committed text and the typed suppression counters on its
//     own screen TextMesh (the software-output banner included).
// It never touches the accepted ingress/bridge internals: frames carry
// inputSource "MANUAL" explicitly and the accepted bridge stays the sole
// text ledger.
using UnityEngine;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.SpatialKeyboardCalibration;

namespace Neuralife.VirtualHand.Experiments
{
    public class HoverPressRuntimeFeed : MonoBehaviour
    {
        [Tooltip("The task-owned preflight gate this feed queues frames " +
                 "into (the gate drains them through its preflight).")]
        public HoverPressFrameGate gate;

        [Tooltip("The accepted H13-101 calibration lab this lab scene " +
                 "uses as the board pose / personal-scale owner.")]
        public SpatialKeyboardCalibrationLab calibrationLab;

        [Tooltip("The accepted H12-022 bridge (the sole text ledger); " +
                 "its Text is mirrored on the probe status screen.")]
        public DexterousInputLabBridge bridge;

        [Tooltip("The LEFT-hand probe anchor (five visible tip markers " +
                 "as children).")]
        public Transform probeLeft;

        [Tooltip("The RIGHT-hand probe anchor (five visible tip markers " +
                 "as children).")]
        public Transform probeRight;

        [Tooltip("The live outcome screen TextMesh (depth / direction / " +
                 "source / revision / text / counters).")]
        public TextMesh probeStatusScreen;

        [Tooltip("Board-plane movement speed for the arrow keys (m/s).")]
        public float moveSpeed = 0.15f;

        [Tooltip("Vertical speed for PageUp/PageDown and the Space dive " +
                 "(m/s).")]
        public float verticalSpeed = 0.05f;

        /// <summary>The hand the operator is currently driving.</summary>
        public SeatedHandSide ActiveHand = SeatedHandSide.Right;

        /// <summary>Live depth of the active hand's index tip (metres,
        /// board-local signed; positive INTO the plane).</summary>
        public float ActiveDepthM { get; private set; }

        /// <summary>Live direction label for the active index tip:
        /// diving / rising / hovering.</summary>
        public string Direction { get; private set; } = "hovering";

        float _lastActiveDepth;
        long _lastRevision;
        bool _revisionSeen;
        double _lastStamp;

        /// <summary>The stamp of the most recently queued frame (test
        /// diagnostics).</summary>
        public double LastQueuedStamp => _lastStamp;
        public static readonly float[] TipSpreadX =
            { -0.024f, -0.012f, 0f, 0.012f, 0.024f };

        // r4: per-tip lift along the anchor's up axis — the index rides
        // LOWEST (the pointing finger), the other tips stay 12-20 mm
        // higher, so an anchor dive enters the band through the index
        // alone (a flat five-tip dive would multi-commit a real row).
        public static readonly float[] TipLiftY =
            { 0.02f, 0f, 0.012f, 0.016f, 0.02f };

        /// <summary>The world position the feed publishes for one tip of
        /// an anchor (the single source both the frames and the
        /// diagnostics read).</summary>
        public static Vector3 TipWorld(Transform anchor, int kind) =>
            anchor.position + anchor.right * TipSpreadX[kind] +
            anchor.up * TipLiftY[kind];


        /// <summary>Strictly increasing source stamp for queued frames
        /// (wall time; a same-frame second call advances by 1 ms so the
        /// gate's monotonic-stamp contract can never rewind).</summary>
        double NextStamp()
        {
            double now = Time.unscaledTimeAsDouble;
            if (now <= _lastStamp) now = _lastStamp + 0.001;
            _lastStamp = now;
            return now;
        }

        void Start()
        {
            // Publish the serialized board pose as the initial
            // calibration so the lab's canonical mapping and the board
            // transform agree from the first frame (Revision >= 1).
            if (calibrationLab != null &&
                calibrationLab.Profile.Revision == 0 &&
                calibrationLab.calibratedBoard != null)
            {
                calibrationLab.SetBoardPose(
                    calibrationLab.calibratedBoard.position,
                    calibrationLab.calibratedBoard.rotation);
            }
        }

        void Update()
        {
            DriveOperatorKeys();
            SynthesizeAndQueue();
            RefreshProbeScreen();
        }

        /// <summary>The production tick: builds BOTH hands' frames and
        /// queues them for the gate's Update drain. The saved scene runs
        /// this every Update; tests call it directly for determinism.</summary>
        public void SynthesizeAndQueue()
        {
            if (gate == null) return;
            SyncCalibrationRevision();
            QueueHand(SeatedHandSide.Left, probeLeft);
            QueueHand(SeatedHandSide.Right, probeRight);
            UpdateActiveDiagnostics();
        }

        void QueueHand(SeatedHandSide side, Transform anchor)
        {
            if (anchor == null) return;
            var frame = new HandTrackingFrame
            {
                timestamp = NextStamp(),
                side = side,
                trackingOriginId = "hover-press-lab",
                inputSource = "MANUAL", // explicit provenance, never DEVICE
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
            };
            for (int kind = 0; kind < 5; kind++)
            {
                int slot = FingertipFrameIngress.DistalJointSlot(
                    (FingertipIdentity.Kind)kind);
                frame.jointPoses[slot] = new Pose(
                    TipWorld(anchor, kind), Quaternion.identity);
                frame.jointValidity[slot] = true;
            }
            gate.QueueRuntimeFrame(frame);
        }

        /// <summary>Forwards every H13-101 calibration revision change to
        /// the gate (the production caller for NotifyCalibrationChanged:
        /// a board pose / personal-scale change resets the trajectories
        /// and the accepted ingress cancels holds through its own path).</summary>
        public void SyncCalibrationRevision()
        {
            if (calibrationLab == null || gate == null) return;
            long rev = calibrationLab.Profile.Revision;
            if (!_revisionSeen)
            {
                _revisionSeen = true;
                _lastRevision = rev;
                return;
            }
            if (rev != _lastRevision)
            {
                _lastRevision = rev;
                gate.NotifyCalibrationChanged();
            }
        }

        void UpdateActiveDiagnostics()
        {
            var anchor = ActiveHand == SeatedHandSide.Left
                ? probeLeft : probeRight;
            if (anchor == null || gate == null || gate.board == null) return;
            float depth = gate.DepthOf(TipWorld(anchor, 1)); // the index
            ActiveDepthM = depth;
            if (depth > _lastActiveDepth + 1e-5f) Direction = "diving";
            else if (depth < _lastActiveDepth - 1e-5f) Direction = "rising";
            else Direction = "hovering";
            _lastActiveDepth = depth;
        }

        /// <summary>The operator layer: Tab switches the active hand, the
        /// arrow keys move the active anchor over the board plane, the
        /// PageUp/PageDown keys raise/lower it, holding Space dives it
        /// into the plane (the hover press).</summary>
        void DriveOperatorKeys()
        {
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                ActiveHand = ActiveHand == SeatedHandSide.Left
                    ? SeatedHandSide.Right : SeatedHandSide.Left;
            }
            var anchor = ActiveHand == SeatedHandSide.Left
                ? probeLeft : probeRight;
            if (anchor == null || gate == null || gate.board == null) return;
            var board = gate.board;
            float dt = Time.unscaledDeltaTime;
            if (Input.GetKey(KeyCode.UpArrow))
                anchor.position += board.forward * moveSpeed * dt;
            if (Input.GetKey(KeyCode.DownArrow))
                anchor.position -= board.forward * moveSpeed * dt;
            if (Input.GetKey(KeyCode.RightArrow))
                anchor.position += board.right * moveSpeed * dt;
            if (Input.GetKey(KeyCode.LeftArrow))
                anchor.position -= board.right * moveSpeed * dt;
            if (Input.GetKey(KeyCode.PageUp))
                anchor.position += board.up * verticalSpeed * dt;
            if (Input.GetKey(KeyCode.PageDown) ||
                Input.GetKey(KeyCode.Space))
                anchor.position -= board.up * verticalSpeed * dt;
        }

        void RefreshProbeScreen()
        {
            if (probeStatusScreen == null) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = "HOVER PRESS LAB - bilateral live feed";
            s += "\nactive hand=" + ActiveHand +
                 " depth=" + ActiveDepthM.ToString("F4", inv) + "m" +
                 " direction=" + Direction;
            s += "\nsource=MANUAL calibRev=" +
                 (calibrationLab != null
                     ? calibrationLab.Profile.Revision.ToString(inv)
                     : "0");
            s += "\ntext=" + (bridge != null ? bridge.Text : "");
            if (gate != null)
            {
                s += "\nsuppressed: firstBelow=" + gate.SuppressedFirstBelow +
                     " teleport=" + gate.SuppressedTeleport +
                     " deepThrough=" + gate.SuppressedDeepThrough +
                     " stale=" + gate.SuppressedStale;
            }
            s += "\nTab=hand arrows=move PgUp/PgDn=height Space=dive";
            s += "\nsoftware output only - no human input measured";
            probeStatusScreen.text = s;
        }
    }
}
