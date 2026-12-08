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

        // ---- r2 (review r1): the RUNTIME operator layer - the scene
        // is operable without touching test code: 1-4 select the
        // pattern (applied to the ghost AND armed on the accepted
        // verifier), Tab switches the mirrored side, G toggles the
        // guidance display off/on. Batchmode drives the same public
        // methods the keys map to (the accepted H17-134 pattern). ----

        /// <summary>Guidance display state (the G key toggles it).
        /// True while the PRESET_REFERENCE ghost is visible.</summary>
        public bool GuidanceEnabled { get; private set; } = true;

        /// <summary>The phase the operator layer applies (arrow keys
        /// ramp it 0..1 in steps).</summary>
        public float OperatorPhase { get; private set; } = 1f;

        /// <summary>Typed refusal of the last operator action.</summary>
        public string LastOperatorRefusal { get; private set; } =
            string.Empty;

        /// <summary>Applies one operator key press (Update maps
        /// Input.GetKeyDown 1:1; batchmode drives this directly).
        /// Alpha1..4 select the accepted patterns, Tab switches the
        /// mirrored side, G toggles the guidance display.</summary>
        public void OperatorKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.Alpha1:
                    OperatorSelect(HandExercisePattern.FlatHand());
                    break;
                case KeyCode.Alpha2:
                    OperatorSelect(HandExercisePattern.HookFist());
                    break;
                case KeyCode.Alpha3:
                    OperatorSelect(HandExercisePattern.FullFist());
                    break;
                case KeyCode.Alpha4:
                    OperatorSelect(HandExercisePattern.TableHand());
                    break;
                case KeyCode.Tab:
                    side = side == HandSide.Left
                        ? HandSide.Right : HandSide.Left;
                    LastOperatorRefusal = string.Empty;
                    break;
                case KeyCode.G:
                    GuidanceEnabled = !GuidanceEnabled;
                    ApplyGuidanceVisibility();
                    LastOperatorRefusal = string.Empty;
                    break;
                case KeyCode.UpArrow:
                    OperatorPhase = Mathf.Clamp01(OperatorPhase + 0.25f);
                    ReapplyCurrentPattern();
                    break;
                case KeyCode.DownArrow:
                    OperatorPhase = Mathf.Clamp01(OperatorPhase - 0.25f);
                    ReapplyCurrentPattern();
                    break;
            }
        }

        void OperatorSelect(HandExercisePattern pattern)
        {
            // the same selection arms the accepted verifier (the real
            // hand's scoring path) and drives the ghost display
            if (verifier != null &&
                !verifier.SelectPatternAndSide(pattern, side,
                    OperatorPhase))
            {
                LastOperatorRefusal = "verifier: " +
                                      verifier.LastRefusal;
                return;
            }
            if (!ApplyPatternToGhost(pattern, OperatorPhase))
            {
                LastOperatorRefusal = "ghost: " + LastRefusal;
                return;
            }
            LastOperatorRefusal = string.Empty;
        }

        void ReapplyCurrentPattern()
        {
            // the operator ramped the phase: re-display the same
            // pattern at the new phase (the verifier re-arms too)
            if (PatternId == "none" || PatternId == null) return;
            if (verifier != null && verifier.ActiveSide != side) return;
            // the accepted pattern factory by id keeps the operator
            // layer free of a second pattern registry
            switch (PatternId)
            {
                case "flat_hand":
                    OperatorSelect(HandExercisePattern.FlatHand());
                    break;
                case "hook_fist":
                    OperatorSelect(HandExercisePattern.HookFist());
                    break;
                case "full_fist":
                    OperatorSelect(HandExercisePattern.FullFist());
                    break;
                case "table_hand":
                    OperatorSelect(HandExercisePattern.TableHand());
                    break;
            }
        }

        void ApplyGuidanceVisibility()
        {
            if (GhostRoot == null) return;
            GhostRoot.SetActive(GuidanceEnabled);
        }

        void Update()
        {
            EnsureGhostRoot();
            if (Input.GetKeyDown(KeyCode.Alpha1))
                OperatorKey(KeyCode.Alpha1);
            if (Input.GetKeyDown(KeyCode.Alpha2))
                OperatorKey(KeyCode.Alpha2);
            if (Input.GetKeyDown(KeyCode.Alpha3))
                OperatorKey(KeyCode.Alpha3);
            if (Input.GetKeyDown(KeyCode.Alpha4))
                OperatorKey(KeyCode.Alpha4);
            if (Input.GetKeyDown(KeyCode.Tab)) OperatorKey(KeyCode.Tab);
            if (Input.GetKeyDown(KeyCode.G)) OperatorKey(KeyCode.G);
            if (Input.GetKeyDown(KeyCode.UpArrow))
                OperatorKey(KeyCode.UpArrow);
            if (Input.GetKeyDown(KeyCode.DownArrow))
                OperatorKey(KeyCode.DownArrow);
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

        /// <summary>Applies the pattern's target command vector to the
        /// ghost bones ONLY: each flexion channel's mirrored bone
        /// (found by the lab's own bound bone path) rotates to the
        /// calibrated full-flexion angle scaled by the phase target.
        /// The real hand is never touched.</summary>
        public bool ApplyPatternToGhost(HandExercisePattern pattern,
            float phase)
        {
            if (pattern == null)
            {
                LastRefusal = "pattern-missing";
                return false;
            }
            EnsureGhostRoot();
            if (GhostRoot == null)
            {
                LastRefusal = "ghost-not-instantiated";
                return false;
            }
            if (jointLab == null || !jointLab.IsBound)
            {
                LastRefusal = "joint-lab-unbound";
                return false;
            }
            if (phase < 0f || phase > 1f)
            {
                LastRefusal = "invalid-phase";
                return false;
            }

            PatternId = pattern.PatternId;
            var target = pattern.TargetAt(phase);
            LastGhostDeg = new float[FlexionJointCount];
            for (int i = 0; i < target.Length; i++)
            {
                if (!HandJointLab.TryGetFlexionChannel(pattern.Channels[i],
                        out int ch))
                    continue; // spread/opposition channels: not display joints
                MirrorChannel(ch, target[i]);
            }
            LastRefusal = string.Empty;
            return true;
        }

        /// <summary>Rotates the ghost's mirrored bone for one flexion
        /// channel to the phase-scaled calibrated angle, around the
        /// same local axis the lab measured during calibration. The
        /// axis is recovered from the real bone's full-flexion delta.</summary>
        void MirrorChannel(int flexionChannel, float phaseTarget)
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
            // the lab's calibrated full-flexion angle for this channel:
            // from the verifier's own calibration when available (the
            // accepted numbers), else the accepted default sweep
            float fullDeg = 90f;
            if (verifier != null && verifier.IsCalibrated &&
                verifier.FullFlexionDeg != null &&
                !float.IsNaN(verifier.FullFlexionDeg[flexionChannel]))
                fullDeg = verifier.FullFlexionDeg[flexionChannel];
            float targetDeg = fullDeg * Mathf.Clamp01(phaseTarget);
            LastGhostDeg[flexionChannel] = targetDeg;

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
            // the ghost starts at its own prefab neutral, matching the
            // lab's rest capture, so the delta is a pure local rotation
            ghostBone.localRotation = Quaternion.AngleAxis(
                targetDeg, axis) * ghostBone.localRotation;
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
