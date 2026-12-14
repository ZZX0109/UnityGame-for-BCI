// GLM bilateral task suite driver (H18-106 follow-on work order):
// in-scene menu for the five bimanual ADL tasks over the accepted
// PhysicalGraspLab manual desk. Hand input comes in as a world target
// position + grip bool per side (editor test rig or PICO controller
// route); the suite decides grabbing and scoring from the actual
// manipulation. A player may pause, adjust and retry at any time.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    /// <summary>Scene-level menu + hand-follow driver for the five
    /// bilateral tasks. Requires the accepted PhysicalGraspLabDriver
    /// (manual desk) in the same scene.</summary>
    [DefaultExecutionOrder(20)]
    public sealed class BilateralTaskMenu : MonoBehaviour
    {
        public PhysicalGraspLabDriver lab;

        [Tooltip("The same practice table the manual desk uses; the " +
                 "task props are laid out on its bounds.")]
        public Collider deskTable;

        [Header("Input (editor test rig or PICO controller)")]
        [Tooltip("World target for the left hand.")]
        public Transform leftHandTarget;
        [Tooltip("World target for the right hand.")]
        public Transform rightHandTarget;
        [Tooltip("Grip input: true = grab/hold, false = release.")]
        public bool leftGrip;
        public bool rightGrip;

        BilateralTaskSuite _suite;
        internal BilateralTaskSuite ActiveSuite => _suite;
        bool _manualStarted;
        bool _leftGripLatch;
        bool _rightGripLatch;
        readonly Dictionary<SeatedHandSide, BilateralProp> _held =
            new Dictionary<SeatedHandSide, BilateralProp>();
        GUIStyle _style;
        Rect _menuRect = new Rect(12f, 12f, 480f, 220f);

        public BilateralTaskId Selected =>
            _suite != null ? _suite.ActiveTask : BilateralTaskId.PourMilk;

        void Awake()
        {
            _menuRect.x = Mathf.Max(12f, Screen.width - _menuRect.width - 12f);
            if (lab == null)
                lab = GetComponent<PhysicalGraspLabDriver>();
        }

        void OnGUI()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { wordWrap = true };
            }
            _menuRect = GUILayout.Window(0x6211, _menuRect, DrawMenu,
                "Bilateral ADL suite (manual desk)");
        }

        void DrawMenu(int windowId)
        {
            if (!_manualStarted)
            {
                if (GUILayout.Button("Start manual desk"))
                    StartSuite();
                GUILayout.Label(_suite == null
                    ? "Start the manual desk to enable the bilateral tasks."
                    : "Bind deskTable + hand targets in the inspector.",
                    _style);
                GUI.DragWindow();
                return;
            }

            GUILayout.Label("Task (switch any time; the active task resets):");
            GUILayout.BeginHorizontal();
            foreach (BilateralTaskId id in Enum.GetValues(
                         typeof(BilateralTaskId)))
                if (GUILayout.Button(id.ToString()))
                    _suite.SelectTask(id);
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUILayout.Label(_suite.StatusLine, _style);
            GUILayout.Label("Left grip: " + _leftGripLatch +
                            "   Right grip: " + _rightGripLatch, _style);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset task"))
                _suite.ResetTask();
            if (GUILayout.Button("Stop manual desk"))
                StopSuite();
            GUILayout.EndHorizontal();
            GUI.DragWindow();
        }

        void StartSuite()
        {
            if (!lab.StartManualMode())
            {
                Debug.LogWarning("[BilateralSuite] manual desk did not " +
                                 "start — check manualArmsPrefab / " +
                                 "practiceTable / contact driver");
                return;
            }
            if (deskTable == null)
            {
                Debug.LogWarning("[BilateralSuite] bind deskTable in the " +
                                 "inspector; props need the table bounds");
                _manualStarted = true; // desk runs, tasks stay unpropped
                return;
            }
            var bounds = deskTable.bounds;
            _suite = new BilateralTaskSuite(
                () => bounds.center, () => bounds.size,
                message => Debug.Log("[BilateralSuite] " + message));
            _suite.BuildAll();
            _suite.SelectTask(BilateralTaskId.PourMilk);
            _manualStarted = true;
        }

        void StopSuite()
        {
            if (_suite != null)
            {
                _suite.DestroyAll();
                _suite = null;
            }
            if (lab.ManualMode)
                lab.UsePresetMode();
            _manualStarted = false;
            _held.Clear();
            _leftGripLatch = _rightGripLatch = false;
        }

        void Update()
        {
            if (!_manualStarted || _suite == null) return;
            if (leftHandTarget == null || rightHandTarget == null) return;

            TickHand(SeatedHandSide.Left, leftHandTarget,
                ref _leftGripLatch, leftGrip);
            TickHand(SeatedHandSide.Right, rightHandTarget,
                ref _rightGripLatch, rightGrip);
            _suite.TickTask();
        }

        void TickHand(SeatedHandSide side, Transform target,
            ref bool latch, bool grip)
        {
            if (grip && !latch)
            {
                // rising edge: grab whatever is under the hand
                if (_suite.TryGrab(side, target.position, out var prop))
                    _held[side] = prop;
                latch = true;
            }
            else if (!grip && latch)
            {
                // falling edge: release
                _suite.Release(side);
                _held.Remove(side);
                latch = false;
            }
            if (_held.TryGetValue(side, out var held) && held.Held)
                _suite.Follow(side, target.position, target.rotation);
            else
                _held.Remove(side);
        }
    }
}
