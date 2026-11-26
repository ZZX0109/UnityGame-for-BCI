using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Blue-only continuous body: swaps the delivered Body skin mesh for the mesh that
    /// still carries the avatar's own hands, hides the two Elena hand meshes, and drives
    /// the avatar's native phalanges from the Elena geometry that StreetTrackedHands
    /// already poses.
    ///
    /// Why this exists: Blue mode hides every garment, so the avatar is skin only. The
    /// delivered Body SMR is a partition of the source FBX body without the hand triangles
    /// (the original builder replaced everything below the wrist with Elena), which leaves
    /// an open forearm cross-section at the cuff. With the hands restored to the Body mesh
    /// the silhouette is one continuous body: no sleeve, no cuff, no cut edge.
    ///
    /// Ownership rules (kept strict so nothing can leak between components):
    ///  - this component is the ONLY writer of the Body renderer's sharedMesh;
    ///  - this component is the ONLY writer of the Elena hand renderers'
    ///    forceRenderingOff (the appearance controller reports them as hidden but never
    ///    writes them — see FullBodyAppearanceController's continuous-body branch);
    ///  - the native phalanges' localRotation is captured on activation and restored
    ///    exactly on deactivation, including the calibration detour that samples the
    ///    Elena Open pose.
    ///
    /// Realistic mode is never touched: with the component inactive the avatar renders the
    /// delivered Elena hands and garments exactly as before.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Body/Continuous Blue Body")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(ExecutionOrder)]
    public sealed class ContinuousBlueBody : MonoBehaviour
    {
        /// <summary>
        /// LateUpdate ordering. StreetTrackedHands writes the wrist from its Update()
        /// (controller/rest fallback) and, for optical input, from the XR Hands
        /// <c>updatedHands</c> dynamic callback; both run before LateUpdate, so this value
        /// only has to be positive to put the finger sync strictly after them.
        /// </summary>
        public const int ExecutionOrder = 200;

        /// <summary>Resources-relative name of the generated mesh asset.</summary>
        public const string MeshResourcePath = "ContinuousBlueBody";

        /// <summary>Resources-relative name of the generated metadata asset.</summary>
        public const string ProfileResourcePath = "ContinuousBlueBodyProfile";

        /// <summary>Native body wrist bone names (measured in the source FBX skeleton).</summary>
        public const string LeftWristBoneName = "hand_l";
        public const string RightWristBoneName = "hand_r";

        [Header("Targets (resolved from this hierarchy when empty)")]
        [Tooltip("Body skin renderer whose mesh is swapped in Blue. Resolved to the renderer named 'Body' otherwise.")]
        public SkinnedMeshRenderer bodyRenderer;

        [Tooltip("Elena hand rigs to hide in Blue. Both children of this hierarchy are used when empty.")]
        public HandRigDriver[] handDrivers = new HandRigDriver[0];

        [Header("Resources")]
        [Tooltip("Resources-relative mesh name; only used when the profile asset is absent.")]
        public string meshResourcePath = MeshResourcePath;
        [Tooltip("Resources-relative metadata name produced by ContinuousBlueBodyBuilder.")]
        public string profileResourcePath = ProfileResourcePath;

        [Header("Native finger follow")]
        [Tooltip("Mirror the driven Elena fingers onto the avatar's own 15 phalanges per hand.")]
        public bool driveNativeFingers = true;

        /// <summary>True while the continuous mesh is applied and the Elena hands are hidden.</summary>
        public bool IsActive { get; private set; }

        /// <summary>True when <see cref="Prepare"/> validated resource and skeleton for this rig.</summary>
        public bool IsPrepared { get; private set; }

        /// <summary>Reason the last preparation or activation did not succeed; empty on success.</summary>
        public string LastFailure { get; private set; } = string.Empty;

        /// <summary>Native phalanges written by the last finger sync (max 30 = 15 per hand).</summary>
        public int DrivenFingerCount { get; private set; }

        /// <summary>The Body renderer this component manages, or null when none was found.</summary>
        public SkinnedMeshRenderer BodyRenderer => _bodyRenderer;

        /// <summary>Elena hand renderers this component owns in Blue (empty until preparation succeeds).</summary>
        public Renderer[] HandRenderers => _handRenderers.ToArray();

        readonly List<Renderer> _handRenderers = new List<Renderer>();
        readonly NativeFingerFollow _leftFollow = new NativeFingerFollow();
        readonly NativeFingerFollow _rightFollow = new NativeFingerFollow();

        HandRigDriver _leftDriver;
        HandRigDriver _rightDriver;
        SkinnedMeshRenderer _bodyRenderer;
        ContinuousBlueBodyProfile _profile;
        Mesh _mesh;
        Mesh _originalMesh;
        Transform[] _bodyBones;
        bool[] _handForceRenderingOff;
        string _lastLoggedState;

        void LateUpdate()
        {
            if (IsActive)
                SyncFingers();
        }

        void OnDisable()
        {
            // A disabled or destroyed component must not leave the avatar on the Blue mesh
            // with hidden hands: restore exactly what was captured.
            if (IsActive)
                Deactivate();
        }

        void OnDestroy()
        {
            if (IsActive)
                Deactivate();
        }

        /// <summary>
        /// Validates the generated resource against this rig's Body renderer without
        /// changing anything: vertex count, bindpose count and hash, submesh count against
        /// the material slot count, and the bone count/order of the live skeleton. Safe to
        /// call repeatedly; the result is what <see cref="TrySetActive"/> relies on.
        /// </summary>
        public bool Prepare()
        {
            IsPrepared = false;
            LastFailure = string.Empty;

            _bodyRenderer = ResolveBodyRenderer();
            if (_bodyRenderer == null)
                return Fail("no-body-renderer", "no renderer named 'Body' (or mesh '*_Body') exists in this hierarchy", false);

            Mesh bodyMesh = _bodyRenderer.sharedMesh;
            if (bodyMesh == null)
                return Fail("body-mesh-missing", "the Body renderer has no mesh", true);

            if (_profile == null)
                _profile = Resources.Load<ContinuousBlueBodyProfile>(profileResourcePath);
            Mesh mesh = _profile != null ? _profile.mesh : null;
            if (mesh == null)
                mesh = Resources.Load<Mesh>(meshResourcePath);
            if (mesh == null)
                return Fail("resource-missing",
                    $"no '{profileResourcePath}' or '{meshResourcePath}' asset under a Resources folder " +
                    "(run Neuralife.VirtualHand.Editor.ContinuousBlueBodyBuilder.Build)", true);

            _mesh = mesh;
            if (mesh.subMeshCount == 0)
                return Fail("empty-mesh", "the continuous body mesh has no submeshes", true);
            if (mesh.vertexCount != bodyMesh.vertexCount)
                return Fail("vertex-count-mismatch",
                    $"continuous body {mesh.vertexCount} vertices vs live Body mesh {bodyMesh.vertexCount}", true);
            if (mesh.bindposes.Length != bodyMesh.bindposes.Length)
                return Fail("bindpose-count-mismatch",
                    $"continuous body {mesh.bindposes.Length} bindposes vs live Body mesh {bodyMesh.bindposes.Length}", true);
            if (ContinuousBlueBodyProfile.HashBindposes(mesh.bindposes) !=
                ContinuousBlueBodyProfile.HashBindposes(bodyMesh.bindposes))
                return Fail("bindpose-hash-mismatch",
                    "the continuous body was built from a different bind pose than the live Body mesh", true);

            // Unity maps submesh i to materials[i]: the asset's content slots must line up
            // with the renderer's material slots one for one. The generator keeps the source
            // FBX slot layout, so it may carry trailing EMPTY submeshes; anything non-empty
            // beyond the renderer's material slots would be invisible and is refused.
            int materialSlots = _bodyRenderer.sharedMaterials.Length;
            int contentSlots = _profile != null && _profile.materialSlotCount > 0
                ? _profile.materialSlotCount
                : Mathf.Min(mesh.subMeshCount, materialSlots);
            if (contentSlots != materialSlots)
                return Fail("slot-count-mismatch",
                    $"the asset was built for {contentSlots} material slots but the Body renderer has {materialSlots}", true);
            if (mesh.subMeshCount < contentSlots)
                return Fail("slot-count-mismatch",
                    $"continuous body {mesh.subMeshCount} submeshes vs {contentSlots} material slots", true);
            if (mesh.subMeshCount > contentSlots)
            {
                if (!mesh.isReadable)
                {
                    LogOnce("padding-unverified:" + mesh.subMeshCount,
                        $"the continuous body declares {mesh.subMeshCount} submeshes for {contentSlots} material slots; " +
                        "the trailing slots cannot be read back on this platform, so their emptiness rests on the build report", true);
                }
                else
                {
                    for (int slot = contentSlots; slot < mesh.subMeshCount; slot++)
                    {
                        int[] indices = mesh.GetTriangles(slot);
                        if (indices != null && indices.Length != 0)
                            return Fail("non-empty-extra-slot",
                                $"submesh {slot} carries {indices.Length} indices but the Body renderer has no " +
                                $"material for it (only {contentSlots} slots)", true);
                    }
                }
            }

            _bodyBones = _bodyRenderer.bones;
            if (_profile != null && _profile.HasCompatibilityContract)
            {
                if (_profile.boneNames.Length != (_bodyBones != null ? _bodyBones.Length : 0))
                    return Fail("bone-count-mismatch",
                        $"profile {_profile.boneNames.Length} bones vs live skeleton {(_bodyBones != null ? _bodyBones.Length : 0)}", true);
                for (int i = 0; i < _profile.boneNames.Length; i++)
                {
                    string live = _bodyBones[i] != null ? _bodyBones[i].name : "(missing)";
                    if (!string.Equals(live, _profile.boneNames[i], StringComparison.Ordinal))
                        return Fail("bone-order-mismatch",
                            $"bone {i} is '{live}' but the asset was built against '{_profile.boneNames[i]}'", true);
                }
            }

            ResolveHandRigs();
            IsPrepared = true;
            LogOnce("ok:" + mesh.name + ":" + _handRenderers.Count,
                $"prepared: mesh '{mesh.name}' ({mesh.vertexCount} vertices, {mesh.subMeshCount} submeshes / " +
                $"{contentSlots} material slots, {mesh.bindposes.Length} bindposes) validated against Body " +
                $"'{bodyMesh.name}'; {_handRenderers.Count} Elena hand renderer(s) owned", false);
            return true;
        }

        /// <summary>
        /// Activates or deactivates the continuous Blue body.
        ///
        /// <c>true</c> returns false — without hiding anything — when there is no Body
        /// renderer to swap or when the generated resource is missing or built against a
        /// different skeleton; callers then keep whatever fallback classification they had.
        /// <c>false</c> always reports true: deactivation restores the captured mesh,
        /// visibility and native finger rotations exactly.
        /// </summary>
        public bool TrySetActive(bool active)
        {
            if (!active)
            {
                Deactivate();
                return true;
            }

            if (IsActive)
                return true;                       // idempotent: the first snapshot is kept

            if (!IsPrepared && !Prepare())
                return false;

            // Validation is complete: from here the application cannot half-fail.
            _originalMesh = _bodyRenderer.sharedMesh;
            CaptureHandVisibility();
            if (driveNativeFingers)
                BindFingerFollow();
            else
            {
                _leftFollow.Release();
                _rightFollow.Release();
            }

            _bodyRenderer.sharedMesh = _mesh;
            HideHandRenderers();
            IsActive = true;
            SyncFingers();
            LogOnce("active:" + _mesh.name,
                $"active: Body mesh '{(_originalMesh != null ? _originalMesh.name : "(none)")}' -> '{_mesh.name}'; " +
                $"{_handRenderers.Count} Elena hand renderer(s) hidden; native phalanges driven {DrivenFingerCount}/30",
                false);
            return true;
        }

        /// <summary>
        /// One finger-sync pass. Public so tests and diagnostics can run it explicitly
        /// instead of waiting for LateUpdate.
        /// </summary>
        public void SyncFingers()
        {
            if (!IsActive)
            {
                DrivenFingerCount = 0;
                return;
            }

            _leftFollow.Sync();
            _rightFollow.Sync();
            DrivenFingerCount = _leftFollow.DrivenBoneCount + _rightFollow.DrivenBoneCount;
        }

        /// <summary>True when <paramref name="renderer"/> is one of the Elena hand renderers this component hides.</summary>
        public bool OwnsRenderer(Renderer renderer)
        {
            if (renderer == null)
                return false;
            for (int i = 0; i < _handRenderers.Count; i++)
                if (_handRenderers[i] == renderer)
                    return true;
            return false;
        }

        void Deactivate()
        {
            _leftFollow.Release();
            _rightFollow.Release();
            DrivenFingerCount = 0;

            if (IsActive && _bodyRenderer != null && _originalMesh != null)
            {
                _bodyRenderer.sharedMesh = _originalMesh;
                LogOnce("inactive:" + _originalMesh.name,
                    $"inactive: Body mesh restored to '{_originalMesh.name}'", false);
            }

            RestoreHandVisibility();
            _originalMesh = null;
            IsActive = false;
        }

        SkinnedMeshRenderer ResolveBodyRenderer()
        {
            if (bodyRenderer != null)
                return bodyRenderer;

            SkinnedMeshRenderer byMeshName = null;
            foreach (SkinnedMeshRenderer candidate in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (candidate == null || candidate.sharedMesh == null)
                    continue;
                // The full-body builder writes the split skin renderer as "Body" under
                // BodyRoot/Visuals with mesh "<source>_Body".
                if (string.Equals(candidate.gameObject.name, "Body", StringComparison.Ordinal))
                    return candidate;
                if (byMeshName == null &&
                    candidate.sharedMesh.name.EndsWith("_Body", StringComparison.Ordinal))
                    byMeshName = candidate;
            }
            return byMeshName;
        }

        void ResolveHandRigs()
        {
            _handRenderers.Clear();
            _leftDriver = null;
            _rightDriver = null;

            var drivers = new List<HandRigDriver>();
            if (handDrivers != null)
                foreach (HandRigDriver driver in handDrivers)
                    if (driver != null)
                        drivers.Add(driver);
            if (drivers.Count == 0)
                drivers.AddRange(GetComponentsInChildren<HandRigDriver>(true));

            foreach (HandRigDriver driver in drivers)
            {
                if (driver == null)
                    continue;
                if (driver.IsMirrored)
                {
                    if (_leftDriver == null) _leftDriver = driver;
                }
                else if (_rightDriver == null) _rightDriver = driver;

                foreach (Renderer renderer in driver.GetComponentsInChildren<Renderer>(true))
                    if (renderer != null && !_handRenderers.Contains(renderer))
                        _handRenderers.Add(renderer);
            }
        }

        void CaptureHandVisibility()
        {
            _handForceRenderingOff = new bool[_handRenderers.Count];
            for (int i = 0; i < _handRenderers.Count; i++)
                _handForceRenderingOff[i] = _handRenderers[i].forceRenderingOff;
        }

        void HideHandRenderers()
        {
            // forceRenderingOff, not enabled/SetActive: the Elena drivers, their bone
            // hierarchy and StreetTrackedHands' wrist/palm writes keep running, and the
            // avatar's own restored hand geometry is what the wearer sees.
            for (int i = 0; i < _handRenderers.Count; i++)
                if (_handRenderers[i] != null)
                    _handRenderers[i].forceRenderingOff = true;
        }

        void RestoreHandVisibility()
        {
            if (_handForceRenderingOff == null)
                return;
            for (int i = 0; i < _handRenderers.Count && i < _handForceRenderingOff.Length; i++)
                if (_handRenderers[i] != null)
                    _handRenderers[i].forceRenderingOff = _handForceRenderingOff[i];
            _handForceRenderingOff = null;
        }

        void BindFingerFollow()
        {
            if (_bodyBones == null)
                _bodyBones = _bodyRenderer != null ? _bodyRenderer.bones : null;

            BindSide(true, _leftDriver, _leftFollow);
            BindSide(false, _rightDriver, _rightFollow);
        }

        void BindSide(bool left, HandRigDriver driver, NativeFingerFollow follow)
        {
            if (driver == null)
            {
                follow.Release();
                LogOnce("nofollow:" + left, $"{SideLabel(left)} native finger follow skipped: no Elena hand driver", true);
                return;
            }

            Transform wrist = FindBoneByName(_bodyBones, left ? LeftWristBoneName : RightWristBoneName);
            if (wrist == null)
            {
                follow.Release();
                LogOnce("nofollow:" + left,
                    $"{SideLabel(left)} native finger follow skipped: body wrist bone " +
                    $"'{(left ? LeftWristBoneName : RightWristBoneName)}' not in the Body skeleton", true);
                return;
            }

            if (!follow.TryBind(wrist, _bodyBones, left, driver.transform, out string bindError))
            {
                LogOnce("bindfail:" + left, $"{SideLabel(left)} native finger follow unavailable: {bindError}", true);
                return;
            }

            if (!CaptureOpenReference(left, driver, follow) && !string.IsNullOrEmpty(follow.LastIssue))
                LogOnce("openfail:" + left, $"{SideLabel(left)} {follow.LastIssue}", true);
        }

        /// <summary>
        /// Samples the Open reference directions from the driver's authored Open controls,
        /// never from the wearer's current hand shape: a wearer who happens to be making a
        /// fist when Blue is first activated would otherwise bake that fist in as "open".
        /// The live controls and every bone localRotation under the hand are restored in a
        /// finally block, mirroring StreetTrackedHands' authored-flexion calibration.
        /// </summary>
        static bool CaptureOpenReference(bool left, HandRigDriver driver, NativeFingerFollow follow)
        {
            if (!driver.HasProfile)
                driver.CacheBones();

            float[] openControls = PoseLibrary.OpenPose(driver);
            if (openControls == null || openControls.Length != 20 || driver.ProfileOpen == null)
            {
                follow.Release();
                follow.Note("the Elena driver has no sampled Open profile; native finger follow skipped");
                return false;
            }

            Transform[] bones = driver.GetComponentsInChildren<Transform>(true);
            var savedRotations = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                savedRotations[i] = bones[i].localRotation;
            float[] savedControls = (float[])driver.LastControls.Clone();

            bool captured;
            try
            {
                driver.SetControls(openControls);
                captured = follow.TryCaptureOpenReference(out string captureError);
                if (!captured)
                    follow.Note(captureError);
            }
            finally
            {
                // Restore the live pose exactly: controls first, then every bone, so the
                // driver's next Apply() starts from the same state as before this detour.
                driver.SetControls(savedControls);
                for (int i = 0; i < bones.Length; i++)
                    bones[i].localRotation = savedRotations[i];
            }

            return captured;
        }

        static Transform FindBoneByName(Transform[] bones, string name)
        {
            if (bones == null || string.IsNullOrEmpty(name))
                return null;
            foreach (Transform bone in bones)
                if (bone != null && string.Equals(bone.name, name, StringComparison.OrdinalIgnoreCase))
                    return bone;
            return null;
        }

        static string SideLabel(bool left) => left ? "Left" : "Right";

        bool Fail(string code, string detail, bool warn)
        {
            LastFailure = code + ": " + detail;
            IsPrepared = false;
            LogOnce("fail:" + code, $"{code} — {detail}", warn);
            return false;
        }

        /// <summary>
        /// One line per distinct state, so a per-frame caller (the appearance controller may
        /// re-evaluate Blue) cannot spam the log while the underlying condition is unchanged.
        /// </summary>
        void LogOnce(string key, string message, bool warn)
        {
            if (string.Equals(_lastLoggedState, key, StringComparison.Ordinal))
                return;
            _lastLoggedState = key;

            const string prefix = "[ContinuousBlueBody] ";
            if (warn)
                Debug.LogWarning(prefix + message, this);
            else
                Debug.Log(prefix + message, this);
        }
    }
}
