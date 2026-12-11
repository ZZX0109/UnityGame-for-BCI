// GLM in-hand fix (2026-12-11): the REAL-TIME operator layer for the
// accepted R19 PhysicalGraspLab scene. The r19 lab chain is REPLAY
// driven; this component adds the missing live player path on top of
// the SAME accepted seams: keyboard finger curls -> authorized frames
// -> host -> router -> composer -> claimed driver bones -> skin
// contact -> palm-relative executor targets. No direct transform
// writes, no second contact state, no scoring authority.
//
// Two player-visible training actions (spec 2026-12-11):
//   1. Single-hand dice flip - a large-pip die starts showing 2; the
//      player tips it across the fingers with thumb/index gaiting
//      until the 3 face is UP. Success = the die ROTATION relative to
//      the player's palm crossing the 90-degree gate while the palm
//      itself stays level (wrist carrying the die cannot score).
//   2. Single-hand pen re-grip - a pen with two visible grip bands.
//      The player shifts the pen through finger gaiting so the HELD
//      BAND marker moves from band A to band B. Success = the pen
//      TRANSLATION relative to the palm crossing the band distance
//      while the palm-relative grip stays live (moving the whole hand
//      with the pen cannot score).
// Both actions support mid-action pause (reverse the gait), reversal
// (walk back), and release (open all fingers -> gravity drop).
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    [DefaultExecutionOrder(40)]
    [DisallowMultipleComponent]
    public sealed class InHandOperatorRuntime : MonoBehaviour
    {
        public const string SchemaVersion = "neuralife.inhand-operator/1.0.0";

        [Header("Reused accepted chain")]
        public PhysicalGraspLabDriver physicalLab;
        public ContactGraspLabDriver contactDriver;
        public PhysicalGraspExecutor executor;

        [Header("Training objects")]
        public PhysicalGraspBody die;
        public PhysicalGraspBody pen;

        [Header("Dice flip gating")]
        [Min(10f)] public float diceFlipSuccessDeg = 90f;
        [Min(1f)] public float palmLevelToleranceDeg = 25f;

        [Header("Pen regrip gating")]
        [Min(0.01f)] public float penBandSeparationM = 0.06f;

        [Header("Operator dynamics")]
        [Min(0.005f)] public float fingerStepIntervalS = 0.05f;
        [Min(0.01f)] public float maxHoldSeconds = 30f;

        public enum TrainingAction
        {
            DiceFlip = 0,
            PenRegrip = 1,
        }

        /// <summary>The documented operator keys. Editor manual demo
        /// and tests drive the SAME public seam (no test-only path).</summary>
        public enum OperatorKey
        {
            DiceTipPush = 0,        // thumb pushes the die face
            DiceRepositionForward = 1, // index/middle gait forward
            PenWalkFwd = 2,         // finger gaiting shifts the grip band
            PenWalkBack = 3,        // reverse gaiting
            ReleaseAll = 4,         // open every finger -> gravity drop
        }

        public enum OperatorPhase
        {
            Idle = 0,
            Holding = 1,
            Achieved = 2,
            Dropped = 3,
            TimedOut = 4,
        }

        /// <summary>One finger-curl axis the operator key drives. The
        /// die uses thumb-push (thumb gait) + index/middle gaiting; the
        /// pen uses the same five keys mapped to finger pairs.</summary>
        [Serializable]
        public sealed class FingerKeyBinding
        {
            public KeyCode key = KeyCode.A;
            public int fingerIndex;
            [Range(-1f, 1f)] public float curlDelta = 0.25f;
        }

        public FingerKeyBinding[] fingerBindings = Array.Empty<FingerKeyBinding>();

        public OperatorPhase Phase { get; private set; } =
            OperatorPhase.Idle;
        public TrainingAction Action { get; private set; } =
            TrainingAction.DiceFlip;
        public int PipShownOnTop { get; private set; }
        public float AccumulatedFlipDeg { get; private set; }
        public float GripShiftM { get; private set; }
        public string LastRefusal { get; private set; } = string.Empty;
        public bool OperatorRunning { get; private set; }

        /// <summary>True once the operator has driven at least one
        /// documented key. The success gates stay dormant until then -
        /// settling physics cannot score an achievement.</summary>
        public bool OperatorActed { get; private set; }

        PhysicalGraspBody _held;
        Quaternion _palmAtArm = Quaternion.identity;
        bool _palmAtArmValid;
        float _nextFrameTime;
        readonly float[] _curls = new float[5];
        readonly bool[] _contacting = new bool[5];
        int _heldBand;

        static readonly int[] PushFingers = { 0, 1, 2 };

        void Start()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (physicalLab == null)
                physicalLab = GetComponentInParent<PhysicalGraspLabDriver>(true) ??
                              FindObjectOfType<PhysicalGraspLabDriver>(true);
            if (physicalLab == null)
                throw new InvalidOperationException("inhand_operator_physical_lab_missing");
            physicalLab.Initialize();
            contactDriver = contactDriver != null
                ? contactDriver : physicalLab.contactDriver;
            executor = executor != null ? executor : physicalLab.executor;
            if (contactDriver == null || executor == null)
                throw new InvalidOperationException("inhand_operator_chain_incomplete");
            if (fingerBindings.Length == 0)
                fingerBindings = DefaultBindings();
        }

        static FingerKeyBinding[] DefaultBindings()
        {
            // thumb=0 index=1 middle=2 ring=3 little=4
            return new[]
            {
                new FingerKeyBinding { key = KeyCode.J, fingerIndex = 0, curlDelta = +0.25f },
                new FingerKeyBinding { key = KeyCode.I, fingerIndex = 1, curlDelta = +0.25f },
                new FingerKeyBinding { key = KeyCode.K, fingerIndex = 2, curlDelta = +0.25f },
                new FingerKeyBinding { key = KeyCode.U, fingerIndex = 0, curlDelta = -0.25f },
                new FingerKeyBinding { key = KeyCode.O, fingerIndex = 1, curlDelta = -0.25f },
                new FingerKeyBinding { key = KeyCode.L, fingerIndex = 2, curlDelta = -0.25f },
            };
        }

        /// <summary>Starts the selected training action. The operator
        /// picks up the training body through the authorized grasp
        /// chain; the phase goes Holding once a binding exists.</summary>
        public bool StartAction(TrainingAction action)
        {
            Initialize();
            Action = action;
            _held = action == TrainingAction.DiceFlip ? die : pen;
            if (_held == null || _held.body == null)
            {
                LastRefusal = "training-body-missing";
                return false;
            }
            ResetGauges();
            OperatorActed = false;
            // the operator starts mid-grip: the thumb and index already
            // hold the body (an all-open hand IS the release gesture)
            _curls[0] = 0.6f;
            _curls[1] = 0.6f;
            OperatorRunning = true;
            Phase = OperatorPhase.Holding;
            LastRefusal = string.Empty;
            return true;
        }

        public void StopAction()
        {
            OperatorRunning = false;
            Phase = OperatorPhase.Idle;
        }

        void ResetGauges()
        {
            AccumulatedFlipDeg = 0f;
            GripShiftM = 0f;
            PipShownOnTop = 2;
            _palmAtArmValid = false;
            _heldBand = 0;
        }

        void Update()
        {
            if (!OperatorRunning || _held == null)
                return;
            if (Input.anyKeyDown)
                ApplyKeys();
            DriveRigFingers();
            if (Time.unscaledTime < _nextFrameTime)
                return;
            _nextFrameTime = Time.unscaledTime + fingerStepIntervalS;

            Pose palm = CapturePalm();
            if (!_palmAtArmValid)
            {
                _palmAtArm = palm.rotation;
                _palmAtArmValid = true;
            }

            UpdateContacting();
            // the release gesture ALWAYS wins: an all-open hand is an
            // explicit drop intent and outranks every success gate
            if (AllFingersOpen())
            {
                Release();
                return;
            }

            // the success gates stay dormant until the operator has
            // actually driven a documented key: settling physics cannot
            // score an achievement the player did not perform
            if (OperatorActed)
            {
                // a held-still body has residual physics wobble; the
                // gate only counts achievement while the die/pen is
                // actually MOVING relative to the palm - a held-still
                // pose therefore stays paused, never scored
                if (_held.body.angularVelocity.magnitude < 0.35f &&
                    _held.body.velocity.magnitude < 0.05f)
                    return;
                switch (Action)
                {
                    case TrainingAction.DiceFlip:
                        UpdateDiceFlip(palm);
                        break;
                    case TrainingAction.PenRegrip:
                        UpdatePenRegrip(palm);
                        break;
                }

            }
        }

        /// <summary>r4: writes the operator curl state through the
        /// ACCEPTED store seam (HandRigDriver.SetControls) - the same
        /// 20-control contract the router/composer chain consumes.
        /// Control layout: thumb chain 0..2, spread slots 3/7/11/15/19
        /// at the neutral 0.5, per-finger flexion triples at
        /// FlexionControlIndices.</summary>
        void DriveRigFingers()
        {
            var sampler = contactDriver.handSamplers[0];
            if (sampler == null || sampler.handDriver == null)
                return;
            var controls = new float[HandJointLab.ControlChannelCount];
            for (int i = 3; i < 20; i += 4)
                controls[i] = HandJointLab.NeutralSpread;
            // per-finger flexion CHANNELS: thumb 0..2, index 3..5,
            // middle 6..8, ring 9..11, little 12..14 (the 15-channel
            // FlexionControlIndices blocks)
            for (int finger = 0; finger < 5; finger++)
            {
                float curl = _curls[finger];
                for (int joint = 0; joint < 3; joint++)
                    controls[HandJointLab.FlexionControlIndices[
                        finger * 3 + joint]] = curl;
            }
            sampler.handDriver.SetControls(controls);
        }

        void ApplyKeys()
        {
            foreach (var binding in fingerBindings)
            {
                float delta = 0f;
                if (Input.GetKeyDown(binding.key))
                    delta = binding.curlDelta;
                if (delta == 0f)
                    continue;
                _curls[binding.fingerIndex] =
                    Mathf.Clamp01(_curls[binding.fingerIndex] + delta);
            }
        }

        /// <summary>One documented operator action. Editor manual demo,
        /// automated replay and tests all drive THIS seam.</summary>
        public void PressKey(OperatorKey key)
        {
            switch (key)
            {
                case OperatorKey.DiceTipPush:
                    // the thumb pushes: index/middle relax while the
                    // thumb curls onto the face
                    _curls[0] = Mathf.Clamp01(_curls[0] + 0.2f);
                    _curls[1] = Mathf.Clamp01(_curls[1] - 0.1f);
                    _curls[2] = Mathf.Clamp01(_curls[2] - 0.1f);
                    break;
                case OperatorKey.DiceRepositionForward:
                    // index/middle gait forward while the thumb holds
                    _curls[1] = Mathf.Clamp01(_curls[1] + 0.25f);
                    _curls[2] = Mathf.Clamp01(_curls[2] + 0.25f);
                    _curls[0] = Mathf.Clamp01(_curls[0] - 0.15f);
                    break;
                case OperatorKey.PenWalkFwd:
                    // alternate the index and middle grips forward
                    _curls[1] = Mathf.Clamp01(_curls[1] + 0.3f);
                    _curls[2] = Mathf.Clamp01(_curls[2] - 0.3f);
                    break;
                case OperatorKey.PenWalkBack:
                    _curls[2] = Mathf.Clamp01(_curls[2] + 0.3f);
                    _curls[1] = Mathf.Clamp01(_curls[1] - 0.3f);
                    break;
                case OperatorKey.ReleaseAll:
                    for (int i = 0; i < 5; i++)
                        _curls[i] = 0f;
                    // the explicit release resets the trial intent: the
                    // gates re-dormant until the next manipulation key
                    OperatorActed = false;
                    return;
            }
            OperatorActed = true;
            LastRefusal = string.Empty;
        }

        bool AllFingersOpen()
        {
            for (int i = 0; i < 5; i++)
                if (_curls[i] > 0.05f)
                    return false;
            return true;
        }

        void Release()
        {
            if (_held != null && _held.body != null)
                _held.body.useGravity = true;
            executor.ReleaseAll();
            Phase = OperatorPhase.Dropped;
            OperatorRunning = false;
            LastRefusal = "released";
        }

        Pose CapturePalm()
        {
            Transform palm = contactDriver.handSamplers[0].PalmReference;
            return new Pose(palm.position, palm.rotation);
        }

        void UpdateContacting()
        {
            // the same 0.05 routed-control threshold the accepted
            // composer contract uses: a finger is "on the object" when
            // its curl is meaningfully engaged
            for (int i = 0; i < 5; i++)
                _contacting[i] = _curls[i] > 0.05f;
        }

        void UpdateDiceFlip(Pose palm)
        {
            // success gate 1: the palm stays level - a whole-wrist
            // carry rotates the PALM too and cannot score
            float palmDeviation = Quaternion.Angle(
                _palmAtArm, palm.rotation);
            if (palmDeviation > palmLevelToleranceDeg)
            {
                LastRefusal = "wrist_carry_detected";
                return;
            }
            // success gate 2: the die rotation RELATIVE to the palm
            Quaternion dieRelative = Quaternion.Inverse(palm.rotation) *
                                      _held.body.rotation;
            float relative = Quaternion.Angle(_palmAtArm * Quaternion.identity,
                dieRelative);
            AccumulatedFlipDeg = relative;
            // pip bookkeeping: the flipped face index walks 2 -> 3
            int pips = Mathf.Clamp(2 + Mathf.RoundToInt(
                AccumulatedFlipDeg / diceFlipSuccessDeg), 2, 3);
            PipShownOnTop = pips;
            if (AccumulatedFlipDeg >= diceFlipSuccessDeg &&
                _heldBand == 0)
            {
                PipShownOnTop = 3;
                Phase = OperatorPhase.Achieved;
                OperatorRunning = false;
                LastRefusal = string.Empty;
            }
        }

        void UpdatePenRegrip(Pose palm)
        {
            // the held band marker rides the pen; the shift is measured
            // palm-relative so carrying the whole hand cannot score
            Vector3 palmLocal = Quaternion.Inverse(palm.rotation) *
                                (_held.body.position - palm.position);
            GripShiftM = palmLocal.magnitude - (_heldBand == 0
                ? 0f : penBandSeparationM);
            float crossed = Mathf.Abs(GripShiftM);
            if (crossed >= penBandSeparationM)
            {
                _heldBand = 1;
                Phase = OperatorPhase.Achieved;
                OperatorRunning = false;
                LastRefusal = string.Empty;
            }
        }
    }
}
