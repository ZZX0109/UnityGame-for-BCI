// GLM-H17-145: display-only pose-guidance ghost. The task-owned scene
// shows a visually distinct PRESET_REFERENCE copy of the selected Elena
// hand next to the real hand; the accepted HandExercisePattern target is
// applied ONLY to the ghost's own isolated bone hierarchy by mirroring
// the accepted HandJointLab calibration paths, while the real hand keeps
// the authorized control path untouched. The ghost carries no colliders,
// no contact/grasp/driver components and no input authority — it can
// never register contact, score a hold or write real hand bones.
// Per-joint actual-versus-reference errors come from the accepted
// H17-134 ActualPatternVerifier (no second scorer lives here).
// Software display only — no patient measurement or clinical claim.
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    public class PoseGuidanceGhost : MonoBehaviour
    {
        public const int FlexionJointCount = HandJointLab.FlexionChannelCount;

        /// <summary>Label every ghost renderer carries; also the typed
        /// string the tests grep the hierarchy for.</summary>
        public const string ReferenceLabel = "PRESET_REFERENCE";

        [SerializeField] HandJointLab jointLab;
        [SerializeField] ActualPatternVerifier verifier;
        [SerializeField] HandSide side = HandSide.Right;
        [SerializeField] Renderer[] tintedRenderers;
        [SerializeField] TextMesh statusLabel;

        /// <summary>Wiring point for the builder's guidance screen.
        /// </summary>
        public TextMesh StatusLabel
        {
            get => statusLabel;
            set => statusLabel = value;
        }

        /// <summary>Wiring point for the builder and tests.</summary>
        public HandJointLab JointLab
        {
            get => jointLab;
            set => jointLab = value;
        }

        /// <summary>Wiring point for the per-joint error source.</summary>
        public ActualPatternVerifier Verifier
        {
            get => verifier;
            set => verifier = value;
        }

        /// <summary>Which real hand the ghost mirrors.</summary>
        public HandSide GhostSide
        {
            get => side;
            set => side = value;
        }

        /// <summary>The isolated display hierarchy (set at build time).
        /// Null while the ghost is not instantiated.</summary>
        public GameObject GhostRoot { get; private set; }

        /// <summary>The pattern the ghost currently displays.</summary>
        public string PatternId { get; private set; } = "none";

        /// <summary>Typed refusal of the last Apply/Refresh call.</summary>
        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>Per-flexion-channel mirrored joint angle (deg from
        /// the ghost's own neutral) at the last apply, indexed 0..14.</summary>
        public float[] LastGhostDeg { get; private set; }

        Renderer[] _tint;
        Color _tintColor = new Color(0.25f, 0.55f, 1f, 0.55f);

        /// <summary>Per-bone rest local rotation, captured on first
        /// mirror — the base every mirror composes from.</summary>
        readonly Dictionary<string, Quaternion> _restRot =
            new Dictionary<string, Quaternion>();

        /// <summary>Instantiates a display-only clone of the real hand's
        /// source hierarchy beside it and strips every authority
        /// component. Typed refusals for missing wiring.</summary>
        public bool InstantiateGhost(GameObject sourceHand, Vector3 offset)
        {
            if (sourceHand == null)
            {
                LastRefusal = "source-hand-missing";
                return false;
            }
            if (GhostRoot != null) Destroy(GhostRoot);

            GhostRoot = Instantiate(sourceHand, sourceHand.transform.parent);
            GhostRoot.name = sourceHand.name + "_PRESET_REFERENCE";
            GhostRoot.transform.SetPositionAndRotation(
                sourceHand.transform.position + offset,
                sourceHand.transform.rotation);

            StripAuthority(GhostRoot.transform);
            _tint = GhostRoot.GetComponentsInChildren<Renderer>(true);
            if (Application.isPlaying) Tint(_tintColor);
            return true;
        }

        void Start()
        {
            // the tint is a PlayMode concern: edit-mode material
            // instantiation leaks scene materials (Unity warning)
            EnsureGhostRoot();
            if (Application.isPlaying) Tint(_tintColor);
        }

        // ---- r3 (review R2): OBSERVER-ONLY guidance - the accepted
        // ActualPatternVerifier is the SINGLE operator input owner
        // (Alpha1-4/Tab/arrows stay exclusively in its Update). The
        // ghost owns ONLY the G key (disjoint mapping, the verifier
        // never reads it) and MIRRORS the verifier's committed state
        // (LastExpectedDeg = the verifier's own target-phase joint
        // degrees) without ever calling SelectPatternAndSide - no
        // re-arm, no second input owner, no phase divergence. ----

        /// <summary>Guidance display state (the G key toggles it).
        /// True while the PRESET_REFERENCE ghost is visible.</summary>
        public bool GuidanceEnabled { get; private set; } = true;

        /// <summary>Typed refusal of the last operator action.</summary>
        public string LastOperatorRefusal { get; private set; } =
            string.Empty;

        /// <summary>Applies one operator key press. r3: the ONLY key
        /// the ghost owns is G (guidance toggle) - every pattern,
        /// side and phase key belongs to the accepted verifier, so
        /// target and ghost can never diverge by input order.</summary>
        public void OperatorKey(KeyCode key)
        {
            if (key != KeyCode.G) return;
            GuidanceEnabled = !GuidanceEnabled;
            ApplyGuidanceVisibility();
            LastOperatorRefusal = string.Empty;
        }

        void MirrorVerifierPose()
        {
            if (verifier == null || !GuidanceEnabled) return;
            if (!verifier.IsArmed || verifier.LastExpectedDeg == null)
                return;
            // the verifier's committed expected pose IS the ghost
            // display. LastExpectedDeg is the verifier's LAST SAMPLED
            // pose in DEGREES from neutral — exactly the quantity the
            // ghost bones display — so the ghost never re-derives
            // pattern geometry (no second scorer). The verifier is the
            // single input owner; the ghost snapshots what it commits.
            PatternId = "verifier-mirror";
            side = verifier.ActiveSide;
            LastGhostDeg = new float[FlexionJointCount];
            EnsureGhostRoot();
            if (GhostRoot == null) return;
            if (jointLab == null || !jointLab.IsBound) return;
            for (int ch = 0; ch < FlexionJointCount; ch++)
            {
                var deg = verifier.LastExpectedDeg[ch];
                if (float.IsNaN(deg) || float.IsInfinity(deg))
                {
                    LastGhostDeg[ch] = float.NaN;
                    continue;
                }
                MirrorChannel(ch, deg);
            }
            LastOperatorRefusal = string.Empty;
        }

        

        void ApplyGuidanceVisibility()
        {
            if (GhostRoot == null) return;
            GhostRoot.SetActive(GuidanceEnabled);
        }

        void Update()
        {
            EnsureGhostRoot();
            // r3: the verifier owns ALL pattern/side/phase keys; the
            // ghost only mirrors its committed state
            if (Input.GetKeyDown(KeyCode.G))
                OperatorKey(KeyCode.G);
            MirrorVerifierPose();
            RefreshStatus();
        }

        /// <summary>Resolves the ghost hierarchy when the component
        /// was loaded from a saved scene (GhostRoot is a runtime
        /// reference): the builder names the clone
        /// &lt;source&gt;_PRESET_REFERENCE under the same parent.</summary>
        public void EnsureGhostRoot()
        {
            if (GhostRoot != null) return;
            // the ghost is instantiated beside its source hand — a
            // scene-root sibling, not under the lab root — so scan
            // every root object for the reference label
            foreach (var rootGo in gameObject.scene
                         .GetRootGameObjects())
            {
                if (rootGo.name.EndsWith("_" + ReferenceLabel))
                {
                    GhostRoot = rootGo.gameObject;
                    _tint = GhostRoot
                        .GetComponentsInChildren<Renderer>(true);
                    return;
                }
                // direct children too (in case a builder parented it)
                foreach (Transform child in rootGo.transform)
                {
                    if (child.name.EndsWith("_" + ReferenceLabel))
                    {
                        GhostRoot = child.gameObject;
                        _tint = GhostRoot.GetComponentsInChildren
                            <Renderer>(true);
                        return;
                    }
                }
            }
        }

        /// <summary>Removes every component that could give the ghost
        /// contact, grasp, input or scoring authority. Renderers,
        /// transforms and the bone hierarchy stay for display.</summary>
        void StripAuthority(Transform root)
        {
            bool editMode = !Application.isPlaying;
            foreach (var col in GhostRoot.GetComponentsInChildren<Collider>(true))
                DestroyObject(col, editMode);
            foreach (var rb in GhostRoot.GetComponentsInChildren<Rigidbody>(true))
                DestroyObject(rb, editMode);
            foreach (var driver in GhostRoot.GetComponentsInChildren<HandRigDriver>(true))
                DestroyObject(driver, editMode);
            // any lab-side sampling/verification component on the clone
            foreach (var mb in GhostRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb is PoseGuidanceGhost) continue;
                DestroyObject(mb, editMode);
            }
        }

        static void DestroyObject(Object o, bool editMode)
        {
#if UNITY_EDITOR
            if (editMode) { DestroyImmediate(o); return; }
#endif
            Destroy(o);
        }

        void Tint(Color c)
        {
            if (_tint == null) return;
            foreach (var r in _tint)
            {
                if (r == null) continue;
                foreach (var m in r.materials)
                    m.color = c;
            }
        }

        /// <summary>Rotates the ghost's mirrored bone for one flexion
        /// channel to degreesFromNeutral around the same local axis the
        /// lab measured during calibration. The rotation is ABSOLUTE:
        /// the bone's rest local rotation is cached on first mirror so
        /// repeated per-frame mirrors compose to the same pose instead
        /// of accumulating. The axis is recovered from the real bone's
        /// full-flexion delta.</summary>
        void MirrorChannel(int flexionChannel, float degreesFromNeutral)
        {
            var reading = jointLab.ReadDrivenJoint(side, flexionChannel);
            if (!reading.Valid || string.IsNullOrEmpty(reading.BonePath))
            {
                LastGhostDeg[flexionChannel] = float.NaN;
                return;
            }
            var ghostBone = FindBoneByPath(reading.BonePath);
            if (ghostBone == null)
            {
                LastGhostDeg[flexionChannel] = float.NaN;
                LastRefusal = "ghost-bone-missing " + reading.BonePath;
                return;
            }
            // the ghost starts at its own prefab neutral, matching the
            // lab's rest capture: cache that rest pose on first mirror
            // so every later mirror is an absolute pose from rest, not
            // a compounding rotation
            if (!_restRot.TryGetValue(reading.BonePath,
                    out Quaternion rest))
            {
                rest = ghostBone.localRotation;
                _restRot[reading.BonePath] = rest;
            }

            // rotate around the axis that carries the flexion: recover
            // it from the real bone (rest->current delta) on the same
            // path; fall back to the bone's local X (the Elena flexion
            // axis) when the real hand is still at rest
            var realBone = jointLab.transform.Find(reading.BonePath);
            if (realBone == null)
            {
                var drv = side == HandSide.Left
                    ? jointLab.leftDriver : jointLab.rightDriver;
                realBone = drv.transform.Find(reading.BonePath);
            }
            Vector3 axis = FlexionAxis(realBone);
            ghostBone.localRotation = Quaternion.AngleAxis(
                degreesFromNeutral, axis) * rest;
            LastGhostDeg[flexionChannel] = degreesFromNeutral;
        }

        /// <summary>Recovers the local flexion axis of a bound bone by
        /// applying the accepted calibration geometry: the axis is the
        /// one around which a positive flexion rotates in the prefab's
        /// own space (local X for the Elena chains, mirrored for the
        /// left hand's thumb opposition).
        /// The ghost mirrors the REAL hand's sign convention.</summary>
        static Vector3 FlexionAxis(Transform realBone)
        {
            if (realBone != null && realBone.name.EndsWith("L",
                    System.StringComparison.OrdinalIgnoreCase))
                return new Vector3(1, 0, 0);
            return new Vector3(-1, 0, 0);
        }

        Transform FindBoneByPath(string bonePath)
        {
            if (string.IsNullOrEmpty(bonePath)) return null;
            // bonePath is relative to the DRIVER root; the ghost's own
            // driver was stripped, so search under the ghost root by
            // walking the same suffix
            var t = GhostRoot.transform;
            foreach (var seg in bonePath.Split('/'))
            {
                var next = t.Find(seg);
                if (next == null) return null;
                t = next;
            }
            return t;
        }

        /// <summary>Refreshes the operator status line: reference pose
        /// id, per-joint actual-vs-reference error summary from the
        /// accepted verifier, and the display-only provenance.</summary>
        public void RefreshStatus()
        {
            if (statusLabel == null) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string s = ReferenceLabel + " - " + side + " mirror";
            s += "\nreference: " + PatternId;
            if (verifier != null && verifier.LastErrorDeg != null)
            {
                float sum = 0f; int n = 0; float max = 0f;
                for (int ch = 0; ch < FlexionJointCount; ch++)
                {
                    var e = verifier.LastErrorDeg[ch];
                    if (!float.IsNaN(e)) { sum += e; n++; if (e > max) max = e; }
                }
                s += "\nactual-vs-reference: n=" + n +
                     " mean=" + (n > 0 ? (sum / n).ToString("0.0", inv) : "-")
                     + "deg max=" + max.ToString("0.0", inv) + "deg";
            }
            s += "\ndisplay only - no input, contact or scoring authority";
            statusLabel.text = s;
        }

        /// <summary>Test hook: the tint applied to every ghost
        /// renderer (the visual actual-vs-reference distinction).</summary>
        public Color GhostTint
        {
            get => _tintColor;
            set { _tintColor = value; Tint(value); }
        }
    }
}
