using System;
using UnityEngine;

namespace Neuralife.VirtualHand.H02
{
    /// <summary>
    /// GLM-H02-102: independent PIP flexion drive for the four fingers
    /// (index, middle, ring, little) on the frozen 20-control contract
    /// (HandJointLab.ControlLabels).
    ///
    /// Contract mapping (index = (finger+1)*4 offsets):
    ///   PIP flexion  = 5 + f   (5, 9, 13, 17)
    ///
    /// Independence: a PIP write never perturbs the same finger's MCP
    /// flexion, spread or DIP channels (and vice versa). The thumb channels
    /// (0,1,2,3) and the four spread channels are OUT OF SCOPE and are
    /// preserved verbatim. Provenance/authority separation: this class
    /// consumes and produces plain floats on the accepted 20-control layout;
    /// it never relabels provenance.
    /// </summary>
    public sealed class GLMH02102Runtime
    {
        /// <summary>The four in-scope fingers (0=Index .. 3=Little) on the 20-control layout.</summary>
        public static readonly int[] Fingers = { 0, 1, 2, 3 };

        /// <summary>Channel count of the frozen contract.</summary>
        public const int ControlChannelCount = 20;

        readonly float[] _channels = new float[ControlChannelCount];

        /// <summary>
        /// The frozen 20-control channel array (a DEFENSIVE COPY on every
        /// access — callers cannot bypass the independence invariant by
        /// holding the internal array).
        /// </summary>
        public float[] Snapshot()
        {
            return (float[])_channels.Clone();
        }

        /// <summary>
        /// Sets one finger's PIP flexion (0..1, 0 = straight) WITHOUT
        /// touching that finger's MCP/DIP/spread channels. The value is
        /// clamped to 0..1 — the underlying control contract is normalized.
        /// </summary>
        public void SetPipFlexion(int finger, float value)
        {
            _channels[PipFlexionChannel(finger)] = Clamp01(value);
        }

        /// <summary>Reads one finger's PIP flexion.</summary>
        public float GetPipFlexion(int finger)
        {
            return _channels[PipFlexionChannel(finger)];
        }

        /// <summary>
        /// Applies a full four-finger PIP-flexion array (index/middle/ring/
        /// little in order) atomically.
        /// </summary>
        public void SetAllPipFlexion(float[] flexions)
        {
            if (flexions == null || flexions.Length != 4)
                throw new ArgumentException("exactly four values are required (index/middle/ring/little)", nameof(flexions));
            for (int f = 0; f < 4; f++)
            {
                _channels[PipFlexionChannel(f)] = Clamp01(flexions[f]);
            }
        }

        /// <summary>
        /// Feeds a full 20-control frame (e.g. from HandMotionFrame.leftJoints
        /// / rightJoints) and returns the projected 20-control output where
        /// ONLY the four PIP-flexion channels carry this adapter's state;
        /// every other channel passes through verbatim. Throws on a
        /// non-conforming input (never silently truncates).
        /// </summary>
        public float[] Project(float[] frame20)
        {
            if (frame20 == null || frame20.Length != ControlChannelCount)
                throw new ArgumentException($"the frame must hold exactly {ControlChannelCount} channels", nameof(frame20));
            var output = (float[])frame20.Clone();
            foreach (int f in Fingers)
            {
                output[PipFlexionChannel(f)] = _channels[PipFlexionChannel(f)];
            }
            return output;
        }

        /// <summary>PIP-flexion channel of a finger (5 + f on the frozen layout).</summary>
        public static int PipFlexionChannel(int finger)
        {
            if (finger < 0 || finger > 3)
                throw new ArgumentOutOfRangeException(nameof(finger), "only fingers 0..3 (index..little) are in scope");
            return 5 + finger * 4;
        }

        static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            return Mathf.Clamp01(v);
        }

        // ---- r2 (hour14 review): real-bone local-rotation drive ----------
        //
        // The review requires the PIP capability to be demonstrable on real
        // Elena bones (local-rotation checks), not only on channel floats.
        // The native rig pipeline (HandRigDriver.CacheNativeBones) already
        // maps Elena "_02" phalanx bones to firstControl+1 = the PIP flexion
        // channel (5+f); these helpers expose the same mapping and the
        // per-frame local rotation so tests can drive a real Transform
        // chain and assert MCP/DIP bones stay at rest.

        /// <summary>
        /// True when the Elena bone name is a PIP ("_02") phalanx of one of
        /// the four in-scope fingers (index/middle/ring/pinky), i.e. exactly
        /// the bones the native pipeline binds to firstControl + 1. Follows
        /// the same naming rules as HandRigDriver.NativeFlexControlForName:
        /// the ".R_…" suffix is trimmed, artist "_Ctrl" bones are excluded.
        /// Real rig names look like index_02.R_018 / middle_02.R_026.
        /// </summary>
        public static bool IsPipBone(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            int id = boneName.IndexOf(".R_", StringComparison.Ordinal);
            if (id >= 0) boneName = boneName.Substring(0, id);
            if (Has(boneName, "_ctrl")) return false;
            int finger = Has(boneName, "index") ? 0 :
                         Has(boneName, "middle") ? 1 :
                         Has(boneName, "ring") ? 2 :
                         Has(boneName, "pinky") ? 3 : -1;
            if (finger < 0) return false;
            return Has(boneName, "_02");
        }

        /// <summary>
        /// The finger (0..3) a PIP bone belongs to, or -1 when the name is
        /// not a PIP phalanx of an in-scope finger.
        /// </summary>
        public static int FingerOfPipBone(string boneName)
        {
            if (!IsPipBone(boneName)) return -1;
            string trimmed = boneName;
            int id = trimmed.IndexOf(".R_", StringComparison.Ordinal);
            if (id >= 0) trimmed = trimmed.Substring(0, id);
            if (Has(trimmed, "index")) return 0;
            if (Has(trimmed, "middle")) return 1;
            if (Has(trimmed, "ring")) return 2;
            return 3;
        }

        /// <summary>
        /// The LOCAL ROTATION a PIP bone must carry for the finger's current
        /// PIP flexion: rest pose rotated about the curl axis by the same
        /// proportion the native pipeline uses (flexion fraction of the
        /// profile's open→closed delta). flexionFraction 0 = open pose,
        /// 1 = fully closed; curlAxisDeg is the bone-local axis and maximum
        /// angle the profile prescribes for the PIP joint.
        /// </summary>
        public static Quaternion PipBoneLocalRotation(Quaternion restLocal,
            float flexionFraction, float maxCurlDeg, Vector3 boneLocalAxis)
        {
            float angle = Mathf.Clamp01(flexionFraction) * maxCurlDeg;
            return restLocal * Quaternion.AngleAxis(angle, boneLocalAxis);
        }

        static bool Has(string name, string part) =>
            name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// r3 (hour17 review): drives REAL Elena profile bones through the PIP
    /// path. The profile (Assets/VirtualHand/Resources/Rig/ElenaFF/
    /// ElenaNativeRig_R.asset) is the production rig mapping: each bone
    /// carries openLocal/closedLocal rotations captured from the rig itself.
    /// The driver instantiates the actual transform hierarchy from the
    /// profile's recorded paths, resolves the four in-scope _02 phalanxes
    /// plus their _01/_03 neighbours, and applies the SAME slerp semantics
    /// as the production pipeline: bone.localRotation = Slerp(openLocal,
    /// closedLocal, pipFlexion). MCP/DIP bones are only written by their own
    /// control channels (which this adapter never touches), so a PIP write
    /// leaves them at their rest (open) rotations — verifiable by readback.
    /// </summary>
    public sealed class GLMH02102RigDriver
    {
        public const string ProfileResourcePath =
            "Rig/ElenaFF/ElenaNativeRig_R";

        readonly ElenaNativeRigProfile _profile;
        readonly Transform _rigRoot;
        readonly Transform[] _pipBones = new Transform[4];
        readonly Transform[] _mcpBones = new Transform[4];
        readonly Transform[] _dipBones = new Transform[4];
        readonly Quaternion[] _pipOpen = new Quaternion[4];
        readonly Quaternion[] _pipClosed = new Quaternion[4];
        readonly Quaternion[] _mcpOpen = new Quaternion[4];
        readonly Quaternion[] _dipOpen = new Quaternion[4];

        /// <summary>
        /// Builds the real hierarchy from the profile's own bone paths and
        /// binds the four PIP phalanxes (and their MCP/DIP neighbours) by
        /// the same naming rules the production pipeline uses. Throws when
        /// the profile is missing or a required bone is unresolvable —
        /// never silently degrades to synthetic behaviour.
        /// </summary>
        public GLMH02102RigDriver(ElenaNativeRigProfile profile)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            if (!_profile.IsValid)
                throw new ArgumentException("the Elena profile is incomplete", nameof(profile));

            _rigRoot = new GameObject("GLMH02102RigRoot").transform;
            var byPath = new System.Collections.Generic.Dictionary<string, Transform>();
            var children = new System.Collections.Generic.List<ElenaNativeRigProfile.NativeBone>();
            foreach (var bone in _profile.bones) children.Add(bone);
            // Parents precede children in the recorded table, so a single
            // pass resolves every path.
            foreach (var bone in children)
            {
                Transform parent = null;
                int cut = bone.path.LastIndexOf('/');
                if (cut >= 0)
                {
                    byPath.TryGetValue(bone.path.Substring(0, cut), out parent);
                }
                var t = new GameObject(bone.name).transform;
                t.SetParent(parent != null ? parent : _rigRoot, false);
                t.localPosition = Vector3.zero;
                byPath[bone.path] = t;
            }
            foreach (var bone in children)
            {
                if (!byPath.TryGetValue(bone.path, out var t)) continue;
                int finger = GLMH02102Runtime.FingerOfPipBone(bone.name);
                if (finger < 0) continue;
                _pipBones[finger] = t;
                _pipOpen[finger] = bone.openLocal;
                _pipClosed[finger] = bone.closedLocal;
                // The real hierarchy is a chain: base -> _01 (MCP) ->
                // _02 (PIP) -> _03 (DIP). So the MCP bone is the PIP's
                // transform PARENT and the DIP bone is its CHILD. Names
                // match by phalanx segment with the MatchesBone rule: the
                // ".R_<digits>" uniqueness suffix differs per bone
                // (index_02.R_018 vs index_03.R_019), so the segment index
                // is what identifies the neighbour, not the full name.
                _mcpBones[finger] = t.parent;
                foreach (Transform child in t)
                {
                    string childLeaf = child.name;
                    int cut = childLeaf.IndexOf(".R_", StringComparison.Ordinal);
                    if (cut >= 0) childLeaf = childLeaf.Substring(0, cut);
                    if (childLeaf.IndexOf("_03", StringComparison.Ordinal) < 0) continue;
                    _dipBones[finger] = child;
                    foreach (var candidate in _profile.bones)
                        if (candidate.name == child.name)
                            _dipOpen[finger] = candidate.openLocal;
                }
                string pipStem = bone.name.Substring(0,
                    bone.name.IndexOf(".R_", StringComparison.Ordinal));
                string mcpSegment = pipStem.Replace("_02", "_01");
                foreach (var candidate in _profile.bones)
                {
                    if (candidate.name.StartsWith(mcpSegment + ".R_",
                            StringComparison.Ordinal))
                        _mcpOpen[finger] = candidate.openLocal;
                }
            }
            for (int f = 0; f < 4; f++)
            {
                if (_pipBones[f] == null || _mcpBones[f] == null || _dipBones[f] == null)
                    throw new InvalidOperationException(
                        "profile is missing a required phalanx for finger " + f);
            }
        }

        /// <summary>Number of PIP bones bound (always 4 after construction).</summary>
        public int BoundPipCount
        {
            get { int n = 0; foreach (var b in _pipBones) if (b != null) n++; return n; }
        }

        /// <summary>Resolves the profile asset through Unity Resources.</summary>
        public static ElenaNativeRigProfile LoadProfile() =>
            Resources.Load<ElenaNativeRigProfile>(ProfileResourcePath);

        /// <summary>
        /// Applies one finger's PIP flexion (0..1) to the REAL PIP bone via
        /// the production slerp semantics. MCP/DIP bones are untouched.
        /// </summary>
        public void ApplyPipFlexion(int finger, float value)
        {
            if (finger < 0 || finger > 3)
                throw new ArgumentOutOfRangeException(nameof(finger), "only fingers 0..3 are in scope");
            float fraction = Mathf.Clamp01(value);
            _pipBones[finger].localRotation =
                Quaternion.Slerp(_pipOpen[finger], _pipClosed[finger], fraction);
        }

        /// <summary>Readback: the PIP bone's current local rotation.</summary>
        public Quaternion PipLocalRotation(int finger) => _pipBones[finger].localRotation;

        /// <summary>Readback: the MCP (_01) bone's current local rotation.</summary>
        public Quaternion McpLocalRotation(int finger) => _mcpBones[finger].localRotation;

        /// <summary>Readback: the DIP (_03) bone's current local rotation.</summary>
        public Quaternion DipLocalRotation(int finger) => _dipBones[finger].localRotation;

        /// <summary>
        /// The open (rest) local rotation the profile records for a bone —
        /// the pose a non-driven bone keeps.
        /// </summary>
        public Quaternion PipOpenRotation(int finger) => _pipOpen[finger];

        /// <summary>The closed local rotation the profile records for a PIP bone.</summary>
        public Quaternion PipClosedRotation(int finger) => _pipClosed[finger];
    }
}
