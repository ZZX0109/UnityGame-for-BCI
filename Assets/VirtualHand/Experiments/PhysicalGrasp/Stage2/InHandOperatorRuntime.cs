// R19 optional keyboard tabletop exercise. Drive rigid bodies by simulated impulses.
// Read motion relative to the original palm. This exercise grants no Host ownership.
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
        Quaternion _initialRotation;
        Vector3 _initialPosition, _penAxis;
        float _pushUntil;
        float _nextFrameTime, _expires;
        readonly float[] _curls = new float[5];


        // These optional task bodies share the scene but not the replay desk.
        // Neither may fall through the central box on scene load.
        void Awake()
        {
            if (die) die.gameObject.SetActive(false);
            if (pen) pen.gameObject.SetActive(false);
        }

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

        public bool StartAction(TrainingAction action)
        {
            Initialize();
            StopAction();
            Action = action;
            _held = action == TrainingAction.DiceFlip ? die : pen;
            if (_held == null || _held.body == null)
            {
                LastRefusal = "training-body-missing";
                return false;
            }
            // The centre of the table is occupied by the large replay box.
            var body = _held.body;
            bool cube = _held == die;
            var orientation = cube ? Quaternion.Euler(0, 180, 90) : Quaternion.Euler(0, 0, -90);
            body.transform.SetPositionAndRotation(new Vector3(0, cube ? .026f : .005f, -.285f), orientation);
            _held.gameObject.SetActive(true);
            body.velocity = body.angularVelocity = Vector3.zero;
            if (cube) { body.maxAngularVelocity = 12f; body.angularDrag = 4f; }
            Pose palm = CapturePalm();
            _palmAtArm = palm.rotation;
            _initialRotation = Quaternion.Inverse(palm.rotation) * orientation;
            _initialPosition = Quaternion.Inverse(palm.rotation) * (body.position - palm.position);
            _penAxis = _initialRotation * Vector3.up;
            ResetGauges();
            OperatorActed = false;
            Array.Clear(_curls, 0, _curls.Length);
            // The simulated gesture starts in flexion. Opening the
            // fingers ends the gesture without changing other bindings.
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
            if (_held) _held.gameObject.SetActive(false);
            _held = null;
        }

        void ResetGauges()
        {
            AccumulatedFlipDeg = 0f;
            GripShiftM = 0f;
            PipShownOnTop = 2;
            _pushUntil = _nextFrameTime = 0;
            _expires = Time.unscaledTime + maxHoldSeconds;
        }

        void Update()
        {
            if (!OperatorRunning || _held == null)
                return;
            if (Time.unscaledTime >= _expires)
            {
                OperatorRunning = false;
                Phase = OperatorPhase.TimedOut;
                LastRefusal = "operator_timeout";
                return;
            }
            if (Input.anyKeyDown)
                ApplyKeys();
            DriveRigFingers();
            if (Time.unscaledTime < _nextFrameTime)
                return;
            _nextFrameTime = Time.unscaledTime + fingerStepIntervalS;

            Pose palm = CapturePalm();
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
            if (OperatorActed && Action == TrainingAction.PenRegrip) UpdatePenRegrip(palm);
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

        // Only exert torque during a thumb stroke. Do not prescribe final angles.
        void FixedUpdate()
        {
            if (!OperatorRunning || _held != die || AllFingersOpen()) return;
            if (OperatorActed) UpdateDiceFlip(CapturePalm());
            if (!OperatorRunning || Time.fixedTime >= _pushUntil) return;
            // Overcome the gravitational moment around the bottom edge. Stop
            // applying torque once the centre of mass has rolled over that edge.
            if (Vector3.Dot(die.body.rotation * Vector3.forward, Vector3.up) < .60f)
            {
                // Lift the rear edge with the thumb rather than spinning the
                // centre into the table. Retain gravity and the real contact patch.
                die.body.AddForceAtPosition(Vector3.up * (die.body.mass * 10f),
                    die.body.position - Vector3.forward * .023f);
            }
        }

        void ApplyKeys()
        {
            if (Input.GetKeyDown(KeyCode.RightArrow)) PressKey(_held == die ? OperatorKey.DiceTipPush : OperatorKey.PenWalkFwd);
            if (Input.GetKeyDown(KeyCode.LeftArrow)) PressKey(_held == die ? OperatorKey.DiceRepositionForward : OperatorKey.PenWalkBack);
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
            if (!OperatorRunning) return;
            if (_held == die && key == OperatorKey.DiceTipPush) _pushUntil = Time.fixedTime + .17f;
            if (_held == pen && (key == OperatorKey.PenWalkFwd || key == OperatorKey.PenWalkBack))
                pen.body.AddForce(pen.body.rotation * Vector3.up * (key == OperatorKey.PenWalkFwd ? .45f : -.45f),
                    ForceMode.VelocityChange);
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
            Phase = OperatorPhase.Dropped;
            OperatorRunning = false;
            LastRefusal = "released";
        }

        Pose CapturePalm()
        {
            Transform palm = contactDriver.handSamplers[0].PalmReference;
            return new Pose(palm.position, palm.rotation);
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
            AccumulatedFlipDeg = Quaternion.Angle(_initialRotation, dieRelative);
            bool threeUp = Vector3.Dot(_held.body.rotation * Vector3.forward, Vector3.up) > .9659f;
            PipShownOnTop = threeUp ? 3 : Vector3.Dot(_held.body.rotation * Vector3.right, Vector3.up) > .9659f ? 2 : 0;
            if (AccumulatedFlipDeg >= diceFlipSuccessDeg && threeUp)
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
            GripShiftM = Vector3.Dot(palmLocal - _initialPosition, _penAxis);
            float crossed = GripShiftM;
            if (crossed >= penBandSeparationM)
            {
                Phase = OperatorPhase.Achieved;
                OperatorRunning = false;
                LastRefusal = string.Empty;
            }
        }
    }
}
