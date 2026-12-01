using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Appearance;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// First-person visibility switch for the avatar and the SINGLE state
    /// ledger for every renderer it owns (GLM-H01-022 rework 2). The pure
    /// decision matrix lives in <c>FirstPersonOcclusionPolicy</c>; this
    /// component captures each renderer's pre-takeover enabled state exactly
    /// once, writes the merged partition decisions into real
    /// <c>renderer.enabled</c> states and restores exactly the captured
    /// states when first person is left, the component is disabled or
    /// destroyed. Renderers claimed by two partitions with conflicting
    /// decisions are merged occlusion-wins (hidden beats visible) with one
    /// typed log line, so a shared mesh can never re-show the head. No
    /// geometry is ever deleted; bones, animation, physics and transforms
    /// stay exactly as they are.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Body/First Person Visibility")]
    [DisallowMultipleComponent]
    public sealed class FirstPersonVisibility : MonoBehaviour
    {
        [Tooltip("Camera driven while first person is active. Unset falls back to Camera.main.")]
        public Camera FirstPersonCamera;

        [Tooltip("Head renderers hidden while first person is active (the body stays visible).")]
        public SkinnedMeshRenderer[] HiddenRenderers = new SkinnedMeshRenderer[0];

        [Tooltip("Extra renderers hidden while first person is active (helmets, hats, ...).")]
        public Renderer[] AdditionalHidden = new Renderer[0];

        [Tooltip("Torso renderers: visible in first person in every pose. Authored asset binds the Body partition here.")]
        public Renderer[] TorsoRenderers = new Renderer[0];

        [Tooltip("Sleeve renderers following the seated/standing rule. The authored asset has no sleeve partition; leave empty unless a partition exists.")]
        public Renderer[] SleeveRenderers = new Renderer[0];

        readonly List<Renderer> snapshotRenderers = new List<Renderer>();
        readonly List<bool> snapshotEnabledStates = new List<bool>();

        /// <summary>True when a first-person request arrived while the component was disabled (applied once on enable).</summary>
        bool _pendingFirstPerson;

        /// <summary>True while first-person mode is active.</summary>
        public bool FirstPersonActive { get; private set; }

        /// <summary>Camera mode currently applied (fail-closed entries are refused, so this is always a recognized mode once anything was written).</summary>
        public FirstPersonOcclusionPolicy.CameraMode CurrentCameraMode { get; private set; }
            = FirstPersonOcclusionPolicy.CameraMode.ThirdPerson;

        /// <summary>Body pose currently applied (drives the sleeve rule).</summary>
        public FirstPersonOcclusionPolicy.BodyPose CurrentBodyPose { get; private set; }
            = FirstPersonOcclusionPolicy.BodyPose.Standing;

        /// <summary>
        /// The camera that drives first person: <see cref="FirstPersonCamera"/> when assigned,
        /// otherwise <c>Camera.main</c>.  May be null (for example in edit mode) and never throws.
        /// </summary>
        public Camera ResolvedFirstPersonCamera
        {
            get { return FirstPersonCamera != null ? FirstPersonCamera : Camera.main; }
        }

        /// <summary>Turns first-person mode on or off and applies it to the assigned renderers.</summary>
        public void SetFirstPerson(bool firstPerson)
        {
            ApplyMode(
                firstPerson
                    ? FirstPersonOcclusionPolicy.CameraMode.FirstPerson
                    : FirstPersonOcclusionPolicy.CameraMode.ThirdPerson,
                CurrentBodyPose);
        }

        /// <summary>
        /// Updates the body pose (seated/standing). While first person is
        /// active the new pose is applied immediately; otherwise it is
        /// recorded and used by the next first-person activation.
        /// </summary>
        public void SetBodyPose(FirstPersonOcclusionPolicy.BodyPose pose)
        {
            if (!FirstPersonOcclusionPolicy.IsDefined(pose))
            {
                Debug.LogWarning($"[FirstPersonVisibility] unrecognized body pose '{pose}'; refused (fail closed), state unchanged.", this);
                return;
            }
            CurrentBodyPose = pose;
            // rework 3 (r13): disabled components record the pose request but
            // never write renderers; OnEnable applies the pending request.
            if (FirstPersonActive && isActiveAndEnabled)
                ApplyMergedDecisions();
        }

        /// <summary>
        /// Applies one policy mode/pose pair through the single ledger.
        /// Third person restores every managed renderer to its pre-takeover
        /// state; first person captures once and applies the merged
        /// partition decisions. Unrecognized inputs write nothing.
        /// </summary>
        public void ApplyMode(FirstPersonOcclusionPolicy.CameraMode cameraMode,
            FirstPersonOcclusionPolicy.BodyPose pose)
        {
            if (!FirstPersonOcclusionPolicy.IsDefined(cameraMode))
            {
                Debug.LogWarning($"[FirstPersonVisibility] unrecognized camera mode '{cameraMode}'; refused (fail closed), state unchanged.", this);
                return;
            }
            if (!FirstPersonOcclusionPolicy.IsDefined(pose))
            {
                Debug.LogWarning($"[FirstPersonVisibility] unrecognized body pose '{pose}'; refused (fail closed), state unchanged.", this);
                return;
            }

            CurrentCameraMode = cameraMode;
            CurrentBodyPose = pose;

            // rework 3 (r13): a DISABLED component must not write
            // renderer.enabled — the request is recorded above and applied by
            // OnEnable exactly once, after the pristine snapshot is captured.
            if (!isActiveAndEnabled)
            {
                if (cameraMode != FirstPersonOcclusionPolicy.CameraMode.ThirdPerson)
                    _pendingFirstPerson = true;   // applied on the next enable
                return;
            }

            if (cameraMode == FirstPersonOcclusionPolicy.CameraMode.ThirdPerson)
            {
                if (FirstPersonActive)
                {
                    RestoreSnapshot();
                    FirstPersonActive = false;
                }
                return;
            }

            if (!FirstPersonActive)
            {
                // Capture only on the off -> on transition so a repeated request never
                // snapshots the already hidden states.
                CaptureSnapshot();
                FirstPersonActive = true;
            }
            ApplyMergedDecisions();
        }

        void OnEnable()
        {
            // Safety net: first person is still requested, so resume it. The
            // previous snapshot was released by OnDisable, and the renderers
            // currently show their original states again — captured HERE, once,
            // BEFORE any write happens (r13: a first-person request made while
            // the component was disabled wrote nothing, so this capture is
            // pristine even then). The pending request is then applied exactly
            // once. Third-person requests need no write either: the renderers
            // already show their pristine states.
            if (FirstPersonActive || _pendingFirstPerson)
            {
                CaptureSnapshot();
                FirstPersonActive = true;
                _pendingFirstPerson = false;
                ApplyMergedDecisions();
            }
        }

        void OnDisable()
        {
            // Safety net: never leave the avatar headless because this component or its
            // host was disabled while first person was active.
            if (FirstPersonActive)
                RestoreSnapshot();
        }

        void OnDestroy()
        {
            if (FirstPersonActive)
                RestoreSnapshot();
        }

        /// <summary>
        /// Merges the partition decisions into ONE final state per renderer
        /// and writes it. A renderer claimed by partitions with conflicting
        /// decisions is resolved occlusion-wins (hidden beats visible) with
        /// a single typed log line — a shared mesh can never re-show the
        /// head in first person.
        /// </summary>
        void ApplyMergedDecisions()
        {
            var final = new Dictionary<Renderer, bool>();
            Accumulate(final, HeadTargets(), FirstPersonOcclusionPolicy.BodyPart.Head, CurrentBodyPose);
            Accumulate(final, TorsoRenderers, FirstPersonOcclusionPolicy.BodyPart.Torso, CurrentBodyPose);
            Accumulate(final, SleeveRenderers, FirstPersonOcclusionPolicy.BodyPart.LeftSleeve, CurrentBodyPose);

            foreach (var kv in final)
            {
                if (kv.Key)
                    kv.Key.enabled = kv.Value;
            }
        }

        /// <summary>The renderers governed by the head rule (always occluded in first person).</summary>
        IEnumerable<Renderer> HeadTargets()
        {
            if (HiddenRenderers != null)
                foreach (var r in HiddenRenderers)
                    if (r) yield return r;
            if (AdditionalHidden != null)
                foreach (var r in AdditionalHidden)
                    if (r) yield return r;
        }

        static void Accumulate(Dictionary<Renderer, bool> final,
            System.Collections.Generic.IEnumerable<Renderer> renderers,
            FirstPersonOcclusionPolicy.BodyPart part, FirstPersonOcclusionPolicy.BodyPose pose)
        {
            if (renderers == null)
                return;
            var decision = FirstPersonOcclusionPolicy.EvaluateVisibility(
                FirstPersonOcclusionPolicy.CameraMode.FirstPerson, pose, true, part);
            foreach (var renderer in renderers)
            {
                if (!renderer)
                    continue;
                if (final.TryGetValue(renderer, out bool existing))
                {
                    if (existing != decision.Visible)
                    {
                        // deterministic resolution: occlusion wins (hidden
                        // beats visible) so a second claim can never re-show
                        // the head in first person
                        final[renderer] = existing & decision.Visible;
                        Debug.LogWarning(
                            $"[FirstPersonVisibility] conflicting binding: '{renderer.name}' claimed by " +
                            $"{part} and another partition with a different decision; occlusion wins (hidden).", renderer);
                    }
                }
                else
                {
                    final[renderer] = decision.Visible;
                }
            }
        }

        void CaptureSnapshot()
        {
            snapshotRenderers.Clear();
            snapshotEnabledStates.Clear();
            CaptureFrom(HiddenRenderers);
            CaptureFrom(AdditionalHidden);
            CaptureFrom(TorsoRenderers);
            CaptureFrom(SleeveRenderers);
        }

        void CaptureFrom(Renderer[] renderers)
        {
            if (renderers == null)
                return;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;
                snapshotRenderers.Add(renderer);
                snapshotEnabledStates.Add(renderer.enabled);
            }
        }

        void CaptureFrom(SkinnedMeshRenderer[] renderers)
        {
            if (renderers == null)
                return;
            for (int i = 0; i < renderers.Length; i++)
            {
                SkinnedMeshRenderer renderer = renderers[i];
                if (renderer == null)
                    continue;
                snapshotRenderers.Add(renderer);
                snapshotEnabledStates.Add(renderer.enabled);
            }
        }

        void RestoreSnapshot()
        {
            for (int i = 0; i < snapshotRenderers.Count; i++)
            {
                Renderer renderer = snapshotRenderers[i];
                if (renderer != null)
                    renderer.enabled = snapshotEnabledStates[i];
            }
            snapshotRenderers.Clear();
            snapshotEnabledStates.Clear();
        }
    }
}
