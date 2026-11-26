using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Body
{
    /// <summary>
    /// Mirrors one already-driven Elena hand onto the avatar's own (native) phalanges.
    ///
    /// Why directions instead of quaternions: the Elena hand instances are mirrored
    /// GLB prefabs whose root carries a negative X scale (ElenaHand_L root scale
    /// -0.10439009 / 0.10439009 / 0.10439009), so copying an Elena bone rotation onto a
    /// native body bone would flip the pose. Instead every driven bone is rebuilt from
    /// three measured quantities:
    ///
    ///   openDirectionInWrist  the Elena phalanx direction while the hand is in its
    ///                         authored Open pose, expressed in the BODY WRIST bone's
    ///                         local frame (a rig constant: the Elena hand root has a
    ///                         fixed local transform under that wrist);
    ///   restInWrist           the native phalanx rotation relative to that same wrist
    ///                         bone, captured before anything is written;
    ///   currentDirection      the Elena phalanx direction right now, again expressed in
    ///                         the wrist's local frame.
    ///
    /// The per-segment delta is <c>FromToRotation(open, current)</c> in wrist space, so the
    /// tracked wrist rotation and the whole arm chain cancel out; the native bone is then
    /// written as <c>wrist.rotation * delta * restInWrist</c>. World rotations are written
    /// for every segment (not local ones), so a distal phalanx already carries its
    /// proximal joints' accumulated bend, and writing parent before child never disturbs a
    /// value that was just measured.
    ///
    /// Only rotation is ever written: localPosition, localScale and the whole parent chain
    /// stay untouched, and <see cref="Release"/> puts every captured local rotation back.
    /// </summary>
    public sealed class NativeFingerFollow
    {
        /// <summary>Native phalanges driven per hand: 5 fingers × 3 segments.</summary>
        public const int BoneCount = 15;

        /// <summary>Native FBX suffix for the left arm (bone names measured in the source FBX).</summary>
        public const string LeftNativeSuffix = "_l";

        /// <summary>Native FBX suffix for the right arm.</summary>
        public const string RightNativeSuffix = "_r";

        /// <summary>
        /// Finger stems in the native FBX naming (thumb, index, middle, ring, pinky).
        /// "pinky" — not "little" — is the native body's spelling; the Elena landmarks and
        /// the XR joint names use the same stem through
        /// <see cref="ElenaNativeRigProfile.MatchesBone"/>.
        /// </summary>
        static readonly string[] FingerStems = { "thumb", "index", "middle", "ring", "pinky" };

        /// <summary>Native phalanx suffixes, proximal to distal.</summary>
        static readonly string[] SegmentSuffixes = { "_01", "_02", "_03" };

        Transform _wristBone;
        readonly Transform[] _nativeBones = new Transform[BoneCount];
        readonly Transform[] _sourceStart = new Transform[BoneCount];
        readonly Transform[] _sourceEnd = new Transform[BoneCount];
        readonly Quaternion[] _restInWrist = new Quaternion[BoneCount];
        readonly Vector3[] _openDirectionInWrist = new Vector3[BoneCount];
        readonly Quaternion[] _originalLocalRotation = new Quaternion[BoneCount];
        int _boundBoneCount;

        /// <summary>Native phalanges resolved and captured (15 when the rig is complete).</summary>
        public int BoundBoneCount => _boundBoneCount;

        /// <summary>True when all 15 native phalanges were resolved and captured.</summary>
        public bool IsBound => _boundBoneCount == BoneCount && _wristBone != null;

        /// <summary>True once the Open reference directions were sampled.</summary>
        public bool HasOpenReference { get; private set; }

        /// <summary>Native phalanges written by the last <see cref="Sync"/> (may trail BoundBoneCount).</summary>
        public int DrivenBoneCount { get; private set; }

        /// <summary>Human-readable reason for the last bind/capture result.</summary>
        public string LastIssue { get; private set; } = string.Empty;

        /// <summary>
        /// Records a caller-supplied diagnostic. Used when the blocking condition belongs to
        /// the driver (no sampled Open profile) rather than to this binding, so the owning
        /// component can report one consistent reason.
        /// </summary>
        public void Note(string issue)
        {
            LastIssue = issue ?? string.Empty;
        }

        /// <summary>Native FBX bone name of one phalanx, e.g. ("index", "_02", left) → "index_02_l".</summary>
        public static string NativeBoneName(string stem, string segment, bool left)
        {
            return stem + segment + (left ? LeftNativeSuffix : RightNativeSuffix);
        }

        /// <summary>Elena landmark name of one phalanx, e.g. ("index", "_02") → "index_02".</summary>
        public static string SourceLandmarkName(string stem, string segment)
        {
            return stem + segment;
        }

        /// <summary>Elena fingertip landmark of one finger, e.g. ("index") → "index_03.R_end".</summary>
        public static string SourceTipName(string stem)
        {
            return stem + "_03.R_end";
        }

        /// <summary>Bind order (finger-major, proximal to distal) for the given phalanx index.</summary>
        public static string NativeBoneNameAt(int index, bool left)
        {
            return NativeBoneName(FingerStems[index / 3], SegmentSuffixes[index % 3], left);
        }

        /// <summary>
        /// Resolves the 15 native phalanges from <paramref name="skeletonBones"/> (the Body
        /// renderer's bone array / the 53-bone FBX skeleton) and the Elena landmark
        /// transforms from <paramref name="elenaHandRoot"/>, then captures each native
        /// phalanx's rest rotation relative to <paramref name="wristBone"/> and its current
        /// local rotation for <see cref="Release"/>.
        ///
        /// All-or-nothing on the native side: a rig missing any of the 15 phalanges reports
        /// false and leaves every bone untouched, because a half-driven hand would bend a
        /// finger into the mesh. Missing ELENA landmarks are recorded and only cost their own
        /// segment at <see cref="Sync"/> time (a fingertip landmark that is not in the rig
        /// must not disable the other 14 phalanges).
        /// </summary>
        public bool TryBind(Transform wristBone, Transform[] skeletonBones, bool left,
                            Transform elenaHandRoot, out string error)
        {
            Release();
            _wristBone = wristBone;
            _boundBoneCount = 0;
            HasOpenReference = false;
            DrivenBoneCount = 0;

            if (wristBone == null)
            {
                error = "no body wrist bone";
                LastIssue = error;
                return false;
            }
            if (elenaHandRoot == null)
            {
                error = "no Elena hand root";
                LastIssue = error;
                return false;
            }

            var missing = new System.Collections.Generic.List<string>();
            for (int i = 0; i < BoneCount; i++)
            {
                string nativeName = NativeBoneNameAt(i, left);
                Transform native = FindByExactName(skeletonBones, nativeName);
                if (native == null)
                {
                    missing.Add(nativeName);
                    continue;
                }
                _nativeBones[i] = native;
            }

            if (missing.Count > 0)
            {
                error = "missing native phalanx bone(s): " + string.Join(", ", missing);
                LastIssue = error;
                ClearBinding();
                return false;
            }

            var missingLandmarks = new System.Collections.Generic.List<string>();
            for (int finger = 0; finger < FingerStems.Length; finger++)
            {
                string stem = FingerStems[finger];
                var landmark = new Transform[4];
                for (int segment = 0; segment < 3; segment++)
                    landmark[segment] = FindLandmark(elenaHandRoot, SourceLandmarkName(stem, SegmentSuffixes[segment]));
                landmark[3] = FindLandmark(elenaHandRoot, SourceTipName(stem));

                for (int segment = 0; segment < 3; segment++)
                {
                    int index = finger * 3 + segment;
                    if (landmark[segment] == null)
                    {
                        missingLandmarks.Add(SourceLandmarkName(stem, SegmentSuffixes[segment]));
                        continue;
                    }
                    _sourceStart[index] = landmark[segment];
                    _sourceEnd[index] = landmark[segment + 1];
                    if (_sourceEnd[index] == null)
                        missingLandmarks.Add(segment == 2 ? SourceTipName(stem) : SourceLandmarkName(stem, SegmentSuffixes[segment + 1]));
                }
            }

            // A fingertip landmark that is absent from the rig blinds exactly one phalanx;
            // every other segment is still usable, so this is reported, not fatal.
            error = missingLandmarks.Count == 0
                ? string.Empty
                : "missing Elena segment landmark(s): " + string.Join(", ", missingLandmarks);

            for (int i = 0; i < BoneCount; i++)
            {
                _originalLocalRotation[i] = _nativeBones[i].localRotation;
                _restInWrist[i] = Quaternion.Inverse(wristBone.rotation) * _nativeBones[i].rotation;
                if (!IsFinite(_restInWrist[i]))
                {
                    error = "non-finite rest rotation for " + _nativeBones[i].name;
                    LastIssue = error;
                    ClearBinding();
                    return false;
                }
            }

            _boundBoneCount = BoneCount;
            LastIssue = error;
            return true;
        }

        /// <summary>
        /// Samples the Elena Open reference directions. The caller must already have put
        /// the Elena hand into its authored Open pose (see
        /// <see cref="ContinuousBlueBody"/>, which drives the Open controls and restores the
        /// live pose in a finally block) — sampling whatever the wearer's hand is doing
        /// would bake a fist in as "open".
        /// </summary>
        public bool TryCaptureOpenReference(out string error)
        {
            if (!IsBound)
            {
                error = "not bound";
                LastIssue = error;
                HasOpenReference = false;
                return false;
            }

            Quaternion inverseWrist = Quaternion.Inverse(_wristBone.rotation);
            if (!IsFinite(inverseWrist))
            {
                error = "non-finite wrist rotation";
                LastIssue = error;
                HasOpenReference = false;
                return false;
            }

            int captured = 0;
            for (int i = 0; i < BoneCount; i++)
            {
                if (!TryMeasureDirection(i, inverseWrist, out Vector3 direction))
                {
                    _openDirectionInWrist[i] = Vector3.zero;
                    continue;
                }
                _openDirectionInWrist[i] = direction;
                captured++;
            }

            HasOpenReference = captured > 0;
            error = captured == BoneCount
                ? string.Empty
                : $"only {captured}/{BoneCount} Open reference directions could be sampled";
            LastIssue = error;
            return HasOpenReference;
        }

        /// <summary>
        /// Writes every bound native phalanx, parent before child, from the Elena geometry
        /// measured this call. Segments without a usable direction (missing landmark,
        /// degenerate or non-finite measurement, or an exact 180° reversal where
        /// FromToRotation has no unique answer) keep their previous rotation instead of
        /// receiving a guess.
        /// </summary>
        public void Sync()
        {
            DrivenBoneCount = 0;
            if (!IsBound || !HasOpenReference)
                return;

            Quaternion wristRotation = _wristBone.rotation;
            if (!IsFinite(wristRotation))
                return;
            Quaternion inverseWrist = Quaternion.Inverse(wristRotation);
            if (!IsFinite(inverseWrist))
                return;

            for (int i = 0; i < BoneCount; i++)
            {
                Vector3 openDirection = _openDirectionInWrist[i];
                if (openDirection.sqrMagnitude < 1e-8f)
                    continue;
                if (!TryMeasureDirection(i, inverseWrist, out Vector3 currentDirection))
                    continue;
                // Antiparallel directions have no unique minimal rotation; a phalanx cannot
                // reach 180° of bend, so this only ever guards against corrupted input.
                if (Vector3.Dot(openDirection, currentDirection) < -0.99999f)
                    continue;

                Quaternion delta = Quaternion.FromToRotation(openDirection, currentDirection);
                Quaternion target = wristRotation * delta * _restInWrist[i];
                if (!IsFinite(target))
                    continue;

                _nativeBones[i].rotation = target.normalized;
                DrivenBoneCount++;
            }
        }

        /// <summary>
        /// Restores every captured native local rotation and drops the binding. Safe to call
        /// repeatedly; called both by the owning component on deactivation and before a
        /// rebind.
        /// </summary>
        public void Release()
        {
            for (int i = 0; i < BoneCount; i++)
                if (_nativeBones[i] != null)
                    _nativeBones[i].localRotation = _originalLocalRotation[i];

            DrivenBoneCount = 0;
            HasOpenReference = false;
            ClearBinding();
        }

        /// <summary>True when the phalanx at <paramref name="index"/> has a usable Open reference.</summary>
        public bool HasSegmentReference(int index)
        {
            return index >= 0 && index < BoneCount &&
                   _openDirectionInWrist[index].sqrMagnitude > 1e-8f;
        }

        /// <summary>Exposes one bound native phalanx (diagnostics/tests).</summary>
        public bool TryGetBoundBone(int index, out Transform nativeBone)
        {
            nativeBone = index >= 0 && index < BoneCount ? _nativeBones[index] : null;
            return nativeBone != null;
        }

        /// <summary>Exposes the sampled Open direction of one segment, in wrist-local space.</summary>
        public bool TryGetOpenDirectionInWrist(int index, out Vector3 direction)
        {
            direction = index >= 0 && index < BoneCount ? _openDirectionInWrist[index] : Vector3.zero;
            return direction.sqrMagnitude > 1e-8f;
        }

        /// <summary>Exposes the captured rest rotation of one native phalanx relative to the wrist.</summary>
        public bool TryGetRestRotationInWrist(int index, out Quaternion rotation)
        {
            rotation = index >= 0 && index < BoneCount ? _restInWrist[index] : Quaternion.identity;
            return index >= 0 && index < BoneCount && IsFinite(rotation);
        }

        void ClearBinding()
        {
            _wristBone = null;
            _boundBoneCount = 0;
            for (int i = 0; i < BoneCount; i++)
            {
                _nativeBones[i] = null;
                _sourceStart[i] = null;
                _sourceEnd[i] = null;
                _openDirectionInWrist[i] = Vector3.zero;
                _restInWrist[i] = Quaternion.identity;
                _originalLocalRotation[i] = Quaternion.identity;
            }
        }

        bool TryMeasureDirection(int index, Quaternion inverseWrist, out Vector3 directionInWrist)
        {
            directionInWrist = Vector3.zero;
            Transform start = _sourceStart[index];
            Transform end = _sourceEnd[index];
            if (start == null || end == null)
                return false;

            Vector3 direction = end.position - start.position;
            if (!IsFinite(direction) || direction.sqrMagnitude < 1e-12f)
                return false;

            Vector3 local = inverseWrist * direction.normalized;
            if (!IsFinite(local) || local.sqrMagnitude < 1e-8f)
                return false;

            directionInWrist = local.normalized;
            return true;
        }

        static Transform FindByExactName(Transform[] candidates, string name)
        {
            if (candidates == null || string.IsNullOrEmpty(name))
                return null;
            foreach (Transform candidate in candidates)
                if (candidate != null && string.Equals(candidate.name, name, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            return null;
        }

        /// <summary>
        /// Resolves an Elena landmark by semantic segment name. Exact names first (the rig
        /// currently ships "index_01.R_017" style names with a glTFast node id suffix), then
        /// <see cref="ElenaNativeRigProfile.MatchesBone"/>, which accepts both the bare
        /// segment and the "&lt;segment&gt;.R_&lt;digits&gt;" form.
        /// </summary>
        static Transform FindLandmark(Transform root, string segment)
        {
            if (root == null || string.IsNullOrEmpty(segment))
                return null;

            var candidates = root.GetComponentsInChildren<Transform>(true);
            foreach (Transform candidate in candidates)
                if (string.Equals(candidate.name, segment, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            foreach (Transform candidate in candidates)
                if (ElenaNativeRigProfile.MatchesBone(candidate.name, segment))
                    return candidate;
            return null;
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z) &&
            !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);

        static bool IsFinite(Quaternion value) =>
            !float.IsNaN(value.x) && !float.IsNaN(value.y) &&
            !float.IsNaN(value.z) && !float.IsNaN(value.w) &&
            !float.IsInfinity(value.x) && !float.IsInfinity(value.y) &&
            !float.IsInfinity(value.z) && !float.IsInfinity(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 1e-10f;
    }
}
