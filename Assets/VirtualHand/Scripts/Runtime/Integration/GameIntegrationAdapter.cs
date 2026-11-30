using UnityEngine;
using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Game-facing bridge for the full-body system.  A host game adds this
    /// component next to <see cref="VirtualHandHost"/> (or standalone) and
    /// wires the body controllers once.  The adapter:
    ///  - maps recognised hand gestures to whole-body poses (pointing, grasping, ...),
    ///  - forwards locomotion input to the lower-body walk cycle,
    ///  - exposes first-person visibility and appearance toggles used by the
    ///    realistic/blue mode switch in the games.
    /// It deliberately knows nothing about box pushing or traffic rules; the
    /// per-game <see cref="IGameHandActionAdapter"/> implementations keep that logic.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Game Integration Adapter")]
    [DisallowMultipleComponent]
    public sealed class GameIntegrationAdapter : MonoBehaviour, IGameHandActionAdapter
    {
        [Header("Body wiring (auto-found on children when empty)")]
        public FullBodyPoseController poseController;
        public LowerBodyPoseController locomotion;
        public FirstPersonVisibility visibility;
        public FullBodyAppearanceController appearance;

        [Tooltip("Gesture→pose bridge active switch. When false only passthrough of frames happens.")]
        public bool gesturePosesEnabled = true;

        public string GameName => "FullBody";

        /// <summary>Latest raw frames, for per-game adapters that want them.</summary>
        public HandTrackingFrame LastLeftFrame => _lastLeft;
        public HandTrackingFrame LastRightFrame => _lastRight;

        HandTrackingFrame _lastLeft, _lastRight;

        // ------------------------------------------------------------------
        // GLM-H07-013 rework 4: the production filter pipeline over the H03
        // seam. Frames arriving at OnHandUpdate (the producer->consumer
        // boundary of the accepted H03 frame contract) are routed through a
        // PER-HAND TrackingStabilityFilter via HandTrackingFrame.FilterInto
        // before they are stored/exposed. Downstream consumers read the
        // FILTERED poses and the typed measured/FILTERED-validity pairs; the
        // raw frames stay available through LastRawLeft/RightFrame for
        // provenance, and a per-frame measured flag is exposed per side.
        // ------------------------------------------------------------------
        TrackingStabilityFilter _leftFilter, _rightFilter;
        HandTrackingFrame _rawLeft, _rawRight;
        Pose[] _filteredLeftPoses, _filteredRightPoses;
        bool[] _filteredLeftValidity, _filteredRightValidity;
        bool _leftMeasured, _rightMeasured;

        // GLM-H07-013 rework 7: the declared joint-array shape of the latest
        // fresh filtered output per side (26 = public payload indexed id-1,
        // 27 = legacy slot table with the Invalid sentinel at slot 0, 0 =
        // nothing fresh). The filtered arrays cross into any 27-slot legacy
        // enumeration ONLY through the checked JointLayoutBridge, routed by
        // this declared shape — never by array-length guesswork.
        int _leftShape, _rightShape;
        string _leftProvenance, _rightProvenance;
        int _leftEpoch, _rightEpoch;
        // rework 9: the adapter remembers the declared reason it already
        // applied a reset for — a source CONTINUING to declare the same
        // reason resets nothing; only a CHANGE does.
        string _leftLastSwitchReason = "", _rightLastSwitchReason = "";

        // rework 8: the DECLARED typed payload (source-declared official IDs)
        // carried through the filter — the drive path converts it via the
        // layout bridge without ever reconstructing IDs from position. Null
        // for frames built without declared IDs (display-only).
        PublicJointSample[] _filteredLeftTyped, _filteredRightTyped;

        /// <summary>Declared joint-array shape (26/27) of the latest fresh filtered output for the side; 0 when nothing fresh.</summary>
        public int GetFilteredShape(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftShape : _rightShape;

        /// <summary>Input-source provenance of the latest fresh filtered output for the side; null when nothing fresh.</summary>
        public string GetFilteredProvenance(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftProvenance : _rightProvenance;

        /// <summary>Number of per-source/epoch filter resets recorded for the side (non-empty sourceSwitchReason frames).</summary>
        public int GetFilterEpoch(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _leftEpoch : _rightEpoch;

        /// <summary>
        /// rework 10: the host notifies the adapter DIRECTLY at a declared
        /// source-epoch boundary — the boundary frame itself is consumed
        /// jointless (no dt), so a reason carried only on later frames cannot
        /// be distinguished from a continuation of the same text. This call
        /// resets the side's filter NOW and clears the remembered reason, so
        /// an A/B/A same-text sequence resets each time.
        /// </summary>
        public void NotifySourceEpochChange(SeatedHandSide side, string reason)
        {
            TrackingStabilityFilter freshFilter = new TrackingStabilityFilter(
                side == SeatedHandSide.Left
                    ? (_filteredLeftPoses?.Length ?? _jointCountFor(side))
                    : (_filteredRightPoses?.Length ?? _jointCountFor(side)));
            if (side == SeatedHandSide.Left)
            {
                _leftFilter = freshFilter;
                _leftLastSwitchReason = "";
            }
            else
            {
                _rightFilter = freshFilter;
                _rightLastSwitchReason = "";
            }

            int epoch = side == SeatedHandSide.Left ? ++_leftEpoch : ++_rightEpoch;
            if (epoch == 1 || epoch % 32 == 0)
                Debug.Log($"[GameIntegrationAdapter] {side} filter epoch {epoch} reset (host-notified): {reason}");
        }

        int _jointCountFor(SeatedHandSide side)
        {
            var p = side == SeatedHandSide.Left ? _filteredLeftPoses : _filteredRightPoses;
            return p?.Length ?? 26;
        }

        /// <summary>
        /// rework 8: the filtered DECLARED typed payload for the side — the
        /// source-declared official IDs, per-sample validity and provenance,
        /// with each sample's value replaced by its FILTERED pose. Null when
        /// the frame declared no payload (display-only, never rig-driven).
        /// </summary>
        public PublicJointSample[] GetFilteredTypedPayload(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _filteredLeftTyped : _filteredRightTyped;

        /// <summary>Latest RAW (unfiltered) left-hand frame, provenance-preserving.</summary>
        public HandTrackingFrame LastRawLeftFrame => _rawLeft;
        /// <summary>Latest RAW (unfiltered) right-hand frame, provenance-preserving.</summary>
        public HandTrackingFrame LastRawRightFrame => _rawRight;

        /// <summary>Whether the latest left frame produced fresh measured output (false during loss).</summary>
        public bool LeftMeasured => _leftMeasured;
        /// <summary>Whether the latest right frame produced fresh measured output (false during loss).</summary>
        public bool RightMeasured => _rightMeasured;

        /// <summary>
        /// FILTERED validity for the side (joints whose filtered pose may be
        /// consumed as fresh measurement this frame). Zero fresh labels
        /// during a loss episode — loss is never relabelled as measured.
        /// </summary>
        public bool[] GetFilteredValidity(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _filteredLeftValidity : _filteredRightValidity;

        /// <summary>FILTERED joint poses for the side (held poses during loss).</summary>
        public Pose[] GetFilteredPoses(SeatedHandSide side)
            => side == SeatedHandSide.Left ? _filteredLeftPoses : _filteredRightPoses;

        /// <summary>Run the production pipeline with the filter engaged (default true).</summary>
        [Tooltip("When false, frames bypass the stability filter entirely (bypass mode).")]
        public bool FilterPipelineEnabled = true;

        void ApplyFilterPipeline(ref HandTrackingFrame frame, SeatedHandSide side)
        {
            bool measured = false;
            // freshness rule (rework 5): a null joint array, a bypassed
            // pipeline, or any refusal must CLEAR the filtered validity —
            // the previous frame's per-joint labels must never survive into
            // a frame that produced no fresh filtered output
            var destPoses = side == SeatedHandSide.Left ? _filteredLeftPoses : _filteredRightPoses;
            var destValidity = side == SeatedHandSide.Left ? _filteredLeftValidity : _filteredRightValidity;
            if (destValidity != null)
                for (int i = 0; i < destValidity.Length; i++) destValidity[i] = false;

            if (frame.jointPoses != null && FilterPipelineEnabled)
            {
                var filter = side == SeatedHandSide.Left ? _leftFilter : _rightFilter;
                if (filter == null)
                {
                    filter = new TrackingStabilityFilter(frame.jointPoses.Length);
                    if (side == SeatedHandSide.Left) _leftFilter = filter;
                    else _rightFilter = filter;
                }
                else
                {
                    // rework 7/9/10: per-source/epoch reset — the smoothing
                    // history of the previous source must never be applied
                    // to the next source's data. The reset fires once per
                    // DECLARED reason CHANGE; an empty-reason frame clears
                    // the memory (the source stopped declaring), so an
                    // A/B/A sequence with the same reason text resets each
                    // time. Logged in a bounded way (first + every 32nd).
                    string reason = frame.sourceSwitchReason;
                    string last = side == SeatedHandSide.Left ? _leftLastSwitchReason : _rightLastSwitchReason;
                    bool declaredChange;
                    if (string.IsNullOrEmpty(reason))
                    {
                        if (side == SeatedHandSide.Left) _leftLastSwitchReason = "";
                        else _rightLastSwitchReason = "";
                        declaredChange = false;
                    }
                    else
                    {
                        declaredChange = reason != last;
                    }
                    if (declaredChange)
                    {
                        filter = new TrackingStabilityFilter(frame.jointPoses.Length);
                        if (side == SeatedHandSide.Left)
                        {
                            _leftFilter = filter;
                            _leftLastSwitchReason = reason;
                        }
                        else
                        {
                            _rightFilter = filter;
                            _rightLastSwitchReason = reason;
                        }

                        int epoch = side == SeatedHandSide.Left ? ++_leftEpoch : ++_rightEpoch;
                        if (epoch == 1 || epoch % 32 == 0)
                            Debug.Log($"[GameIntegrationAdapter] {side} filter epoch {epoch} reset: {reason}");
                    }
                }

                if (destPoses == null || destPoses.Length < frame.jointPoses.Length)
                {
                    destPoses = new Pose[frame.jointPoses.Length];
                    destValidity = new bool[frame.jointPoses.Length];
                    if (side == SeatedHandSide.Left)
                    {
                        _filteredLeftPoses = destPoses;
                        _filteredLeftValidity = destValidity;
                    }
                    else
                    {
                        _filteredRightPoses = destPoses;
                        _filteredRightValidity = destValidity;
                    }
                }

                measured = frame.FilterInto(filter, destPoses, destValidity);
            }

            // rework 8: shape/provenance are declared only by FRESH measured
            // output; a null/loss/bypassed frame declares nothing (0/null) —
            // no stale declaration may outlive its own arrays.
            int shape = measured ? frame.jointPoses.Length : 0;
            string provenance = measured ? frame.inputSource : null;

            // rework 9: the drive payload is the DECLARED IDs with the
            // FILTERED values projected onto them — never the raw payload
            // verbatim. Sample i keeps the official ID and provenance the
            // source declared, while Value/Valid come from the FILTERED
            // pose/validity at the same frame index; a declared slot with no
            // filtered value (null declaration slot) is dropped to null and
            // the layout bridge refuses the incomplete payload fail-closed.
            PublicJointSample[] typed = null;
            if (measured && frame.declaredTypedPayload != null)
            {
                typed = new PublicJointSample[frame.declaredTypedPayload.Length];
                for (int i = 0; i < typed.Length; i++)
                {
                    var d = frame.declaredTypedPayload[i];
                    if (d == null) continue;   // undeclared slot: stays null, bridge refuses
                    bool valid = destValidity != null && i < destValidity.Length && destValidity[i];
                    typed[i] = new PublicJointSample(d.Id,
                        destPoses != null && i < destPoses.Length ? destPoses[i] : d.Value,
                        valid, d.Provenance);
                }
            }

            if (side == SeatedHandSide.Left)
            {
                _leftMeasured = measured;
                _leftShape = shape;
                _leftProvenance = provenance;
                _filteredLeftTyped = typed;
            }
            else
            {
                _rightMeasured = measured;
                _rightShape = shape;
                _rightProvenance = provenance;
                _filteredRightTyped = typed;
            }
        }

        void Awake() => Wire();

        // Idempotent: only searches for a field that is still empty, so components
        // added after Awake (e.g. built by the prefab builder at runtime) are picked up.
        void Wire()
        {
            if (!poseController) poseController = GetComponentInChildren<FullBodyPoseController>(true);
            if (!locomotion) locomotion = GetComponentInChildren<LowerBodyPoseController>(true);
            if (!visibility) visibility = GetComponentInChildren<FirstPersonVisibility>(true);
            if (!appearance) appearance = GetComponentInChildren<FullBodyAppearanceController>(true);
        }

        /// <summary>Entry point for the host's adapter slot when no per-game adapter exists.</summary>
        public void OnHandUpdate(
            HandTrackingFrame leftFrame,
            HandTrackingFrame rightFrame,
            HandGestureEvent leftGesture,
            HandGestureEvent rightGesture)
        {
            Wire();

            // GLM-H07-013 rework 4: every inbound frame is raw-provenance
            // recorded, then routed through the per-hand stability filter
            // before it becomes visible to consumers. dt comes from the
            // frames' own timestamps (caller-set lastDt contract); when the
            // producer did not set it, the frame's own lastDt is used and the
            // filter validates it.
            _rawLeft = leftFrame;
            _rawRight = rightFrame;
            ApplyFilterPipeline(ref leftFrame, SeatedHandSide.Left);
            ApplyFilterPipeline(ref rightFrame, SeatedHandSide.Right);
            _lastLeft = leftFrame;
            _lastRight = rightFrame;

            if (!gesturePosesEnabled || !poseController)
                return;

            MapGesture(leftGesture, SeatedHandSide.Left);
            MapGesture(rightGesture, SeatedHandSide.Right);
        }

        void MapGesture(HandGestureEvent gesture, SeatedHandSide side)
        {
            switch (gesture.type)
            {
                case HandGestureType.Point:
                    poseController.ApplyPose(side == SeatedHandSide.Left ? "LeftArmForward" : "RightArmForward");
                    break;
                case HandGestureType.Open:
                case HandGestureType.Release:
                    poseController.ApplyPose("HandsOnLap");
                    break;
                // Fist / Pinch / Grasp edges keep the current arm pose so the
                // in-game interaction (pushing, hailing) is not visually
                // interrupted; the games drive those poses themselves.
            }
        }

        // ---- host-facing body API -------------------------------------------------

        /// <summary>Seat or stand the avatar. Idle pose is applied on transition.</summary>
        public void SetSeated(bool seated)
        {
            Wire();
            if (poseController)
            {
                string idlePose = seated ? "NaturalSeated" : "Standing";
                poseController.Seated = seated;
                // The Seated setter already cross-applies the mode idle pose; only
                // solve again when the current pose is not already the target idle.
                if (poseController.CurrentPoseName != idlePose)
                    poseController.ApplyPose(idlePose);
            }
        }

        /// <summary>Feed per-frame planar velocity (m/s) and yaw rate (deg/s).</summary>
        public void FeedLocomotion(Vector2 planarVelocity, float yawDeltaPerSecond)
        {
            Wire();
            if (locomotion) locomotion.SetLocomotionInput(planarVelocity, yawDeltaPerSecond);
        }

        /// <summary>First-person mode hides the head renderer only; never the body logic.</summary>
        public void SetFirstPerson(bool firstPerson)
        {
            Wire();
            if (visibility) visibility.SetFirstPerson(firstPerson);
        }

        /// <summary>Realistic ↔ blue-transparent appearance, no motion/collision side effects.</summary>
        public void SetAppearanceMode(FullBodyAppearanceMode mode)
        {
            Wire();
            if (appearance) appearance.SetMode(mode);
        }

        /// <summary>Hide or show the whole avatar and restore neutral pose on hide.</summary>
        public void SetBodyEnabled(bool enabled)
        {
            Wire();
            if (!enabled && poseController) poseController.ResetToNeutral();
            if (locomotion) locomotion.enabled = enabled;
            if (poseController) poseController.enabled = enabled;
            if (visibility) visibility.SetFirstPerson(enabled && visibility.FirstPersonActive);
        }
    }
}
