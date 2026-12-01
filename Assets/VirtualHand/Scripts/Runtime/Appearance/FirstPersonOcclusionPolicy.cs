using System;

namespace Neuralife.VirtualHand.Appearance
{
    /// <summary>
    /// GLM-H01-022: first-person occlusion policy — a deterministic, pure-C#
    /// visibility decision engine for the first-person hand/wrist/sleeve/head
    /// and torso renderers. It evaluates a declarative visibility matrix from
    /// (camera mode, body pose, hand side, body part) and emits typed
    /// decisions with refusal reasons; it never deletes geometry and never
    /// touches a renderer itself — callers (tests, prefab builders, runtime
    /// hooks) apply the decisions.
    /// </summary>
    public static class FirstPersonOcclusionPolicy
    {
        /// <summary>Camera perspective the visibility is evaluated for.</summary>
        public enum CameraMode
        {
            /// <summary>Third-person: the whole body is visible, nothing is occluded.</summary>
            ThirdPerson = 0,

            /// <summary>First-person: head geometry is hidden, hands/wrist/sleeve/torso follow the matrix.</summary>
            FirstPerson = 1,

            /// <summary>Headless/batch evaluation mode (server, tests): behaves like first person.</summary>
            Headless = 2
        }

        /// <summary>Body parts the policy can decide about.</summary>
        public enum BodyPart
        {
            Head = 0,
            Torso = 1,
            LeftHand = 2,
            LeftWrist = 3,
            LeftSleeve = 4,
            RightHand = 5,
            RightWrist = 6,
            RightSleeve = 7
        }

        /// <summary>Body pose the avatar is in (drives the seated/standing sleeve rule).</summary>
        public enum BodyPose
        {
            Standing = 0,
            Seated = 1
        }

        /// <summary>Typed visibility decision with the reason that produced it.</summary>
        public readonly struct VisibilityDecision : IEquatable<VisibilityDecision>
        {
            /// <summary>True when the part should be VISIBLE (renderers enabled).</summary>
            public bool Visible { get; }

            /// <summary>The policy rule that produced this decision.</summary>
            public string Reason { get; }

            /// <summary>False when the input was outside the declared matrix (fail-closed: part hidden, reason says why).</summary>
            public bool InputRecognized { get; }

            internal VisibilityDecision(bool visible, string reason, bool inputRecognized)
            {
                Visible = visible;
                Reason = reason;
                InputRecognized = inputRecognized;
            }

            public bool Equals(VisibilityDecision other) =>
                Visible == other.Visible && Reason == other.Reason && InputRecognized == other.InputRecognized;
            public override bool Equals(object obj) => obj is VisibilityDecision o && Equals(o);
            public override int GetHashCode() => (Visible ? 1 : 0) * 31 ^ (Reason?.GetHashCode() ?? 0);
            public override string ToString() => $"{(Visible ? "visible" : "hidden")} ({Reason})";
        }

        /// <summary>True when <paramref name="cameraMode"/> is a declared matrix input.</summary>
        public static bool IsDefined(CameraMode cameraMode) => Enum.IsDefined(typeof(CameraMode), cameraMode);

        /// <summary>True when <paramref name="pose"/> is a declared matrix input.</summary>
        public static bool IsDefined(BodyPose pose) => Enum.IsDefined(typeof(BodyPose), pose);

        /// <summary>True when <paramref name="part"/> is a declared matrix input.</summary>
        public static bool IsDefined(BodyPart part) => Enum.IsDefined(typeof(BodyPart), part);

        /// <summary>
        /// Evaluate the visibility of one body part. Pure function of the
        /// declared inputs — the same inputs always produce the same decision.
        /// </summary>
        public static VisibilityDecision EvaluateVisibility(
            CameraMode cameraMode, BodyPose pose, bool isLeft, BodyPart part)
        {
            if (!Enum.IsDefined(typeof(CameraMode), cameraMode))
                return new VisibilityDecision(false, "unrecognized-camera-mode", false);
            if (!Enum.IsDefined(typeof(BodyPose), pose))
                return new VisibilityDecision(false, "unrecognized-body-pose", false);
            if (!Enum.IsDefined(typeof(BodyPart), part))
                return new VisibilityDecision(false, "unrecognized-body-part", false);

            // third person: nothing is occluded, every declared part is visible
            if (cameraMode == CameraMode.ThirdPerson)
                return new VisibilityDecision(true, "third-person-full-body", true);

            // ---- first person / headless share the same matrix ----

            // the head is ALWAYS hidden in first person: the camera lives there
            if (part == BodyPart.Head)
                return new VisibilityDecision(false, "first-person-head-occluded", true);

            // NOTE: the declared matrix is side-symmetric today — hands,
            // wrists, sleeves and the torso follow the same rule for left
            // and right; `isLeft` is kept in the signature so the matrix
            // stays exhaustive and side rules can be pinned per-side later.

            // hands and wrists are visible for BOTH poses (they hold the controllers)
            if (part == BodyPart.LeftHand || part == BodyPart.RightHand)
                return new VisibilityDecision(true, "first-person-hand-visible", true);
            if (part == BodyPart.LeftWrist || part == BodyPart.RightWrist)
                return new VisibilityDecision(true, "first-person-wrist-visible", true);

            // sleeves: visible while standing (the arms hang outside the
            // camera frustum), occluded while seated (the arms rest on the
            // lap where the near-clip and the torso overlap them)
            if (part == BodyPart.LeftSleeve || part == BodyPart.RightSleeve)
                return new VisibilityDecision(pose == BodyPose.Standing, "first-person-sleeve-seated-occluded", true);

            // torso: visible in both poses
            if (part == BodyPart.Torso)
                return new VisibilityDecision(true, "first-person-torso-visible", true);

            // unreachable: the BodyPart switch above is exhaustive
            return new VisibilityDecision(false, "unrecognized-body-part", false);
        }

        /// <summary>
        /// rework helper: apply one decision to a renderer-set-like callback
        /// WITHOUT deleting geometry — the caller receives the decision and
        /// applies it (typically by toggling renderer enabled states).
        /// Returns the decision for chaining; nothing is applied when the
        /// input was unrecognized (fail closed, caller logs).
        /// </summary>
        public static VisibilityDecision ApplyCameraMode(
            CameraMode cameraMode, BodyPose pose, bool isLeft, BodyPart part,
            Action<bool> applyVisible)
        {
            var d = EvaluateVisibility(cameraMode, pose, isLeft, part);
            if (d.InputRecognized)
                applyVisible?.Invoke(d.Visible);
            return d;
        }
    }
}
