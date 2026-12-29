using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    /// <summary>Constrains the desktop hands against the keys and each other before sampling input.</summary>
    internal sealed class KeyboardSurfaceContact
    {
        private const int DigitsPerHand = 5;
        private const float ActuationTravelM = 0.0007f;
        private const float HostEnterDistanceM = 0.005f;

        private readonly Transform _board;
        private readonly Layout _qwerty;
        private readonly Layout _nineKey;
        private readonly Hand[] _hands = { new Hand(), new Hand() };
        private readonly List<Vector3> _extraVertices = new List<Vector3>();
        private Mesh _extraSkinBake;
        private readonly FingerReading[] _readings = new FingerReading[2 * DigitsPerHand];
        private Layout _layout;
        private bool _usedThisFrame;

        internal readonly struct FingerReading
        {
            public readonly int ObjectId;
            public readonly Vector3 PointWorld;
            public readonly float ClearanceM;

            public FingerReading(int objectId, Vector3 pointWorld, float clearanceM)
            {
                ObjectId = objectId;
                PointWorld = pointWorld;
                ClearanceM = clearanceM;
            }

            // The keyboard switch has a sub-millimetre stroke. Encode it in
            // the existing Host hysteresis without changing other contact consumers.
            public float HostDistanceM => ClearanceM * (HostEnterDistanceM / ActuationTravelM);
        }

        public KeyboardSurfaceContact(Transform board, Renderer qwerty, Renderer nineKey,
            KeyboardTargetDescriptor[] qwertyDescriptors, KeyboardTargetDescriptor[] nineKeyDescriptors,
            GraspGeometryTarget[] targets)
        {
            _board = board;
            _qwerty = new Layout(board, qwerty, qwertyDescriptors, targets);
            _nineKey = new Layout(board, nineKey, nineKeyDescriptors, targets);
        }

        public bool HasActiveLayout => _layout != null;

        private sealed class Hand
        {
            public DesktopHandCollision.SkinBounds Skin;
            public FirstPersonWrist Wrist;
            public SkinnedMeshRenderer[] Renderers;
            public Vector3 RawOrigin;
            public Vector3 PreviousRawOrigin;
            public Vector3 PreviousOrigin;
            public Vector3[] Vertices;
            public IReadOnlyList<int> Digits;
            public bool Prepared;
            public bool HasPrevious;
            public bool OffsetApplied;
            public KeyStroke Stroke;
        }

        // A desktop height control can keep requesting downward travel after
        // the cap bottoms out. Discard that blocked displacement on reversal.
        // Resolve the same slider against the same physical stop at most once
        // per frame. The raw pose, cap geometry and Host switch remain unchanged.
        internal struct KeyStroke
        {
            int _stopId;
            float _blockedM;

            public float Resolve(int stopId, float requested, float floor)
            {
                float y = Mathf.Max(requested, floor);
                if (stopId != 0 && stopId == _stopId && _blockedM > 0f)
                {
                    // Follow the upward delta through the switch stroke and one
                    // stroke of clearance. Then let the absolute slider catch up.
                    float recovery = Mathf.Min(requested + _blockedM, floor + 2f * KeyboardKeycapVisual.MaxTravelM);
                    y = Mathf.Max(y, recovery);
                }
                _stopId = stopId;
                _blockedM = stopId == 0 ? 0f : y - requested;
                return y;
            }
        }

        public void BeginFrame(bool useQwerty, bool useNineKey)
        {
            foreach (Hand hand in _hands)
            {
                if (hand.OffsetApplied && hand.Wrist != null)
                    hand.Wrist.SetDesktopContactOffset(Vector3.zero);
                hand.OffsetApplied = false;
                hand.Prepared = false;
            }

            Array.Clear(_readings, 0, _readings.Length);
            _usedThisFrame = false;
            Layout nextLayout = useNineKey ? _nineKey : useQwerty ? _qwerty : null;
            if (nextLayout != _layout)
            {
                _layout?.ResetOwners();
                foreach (Hand hand in _hands) hand.Stroke = default;
            }
            _layout = nextLayout;
            if (_layout == null) return;
            foreach (SurfaceSamples samples in _layout.Samples) samples.Captured = false;
            for (int i = 0; i < _layout.Keys.Length; i++)
            {
                if (_layout.Travel[i] <= 0f) _layout.Owner[i] = -1;
                _layout.Travel[i] = 0f;
            }
        }

        public void Clear()
        {
            BeginFrame(false, false);
            foreach (Hand hand in _hands) hand.HasPrevious = false;
        }

        public void Dispose()
        {
            if (_extraSkinBake != null) UnityEngine.Object.Destroy(_extraSkinBake);
        }

        public bool PrepareHand(int side, FirstPersonWrist wrist, Pose pose, ElenaSkinContactSampler sampler)
        {
            if (wrist == null || wrist.visualRoot == null ||
                !wrist.ApplyCalibratedWristPose(pose) || !sampler.TryReadBakedSkin(out var vertices, out var digits))
                return false;

            Hand hand = _hands[side];
            if (hand.Wrist != wrist || hand.Renderers[0] != sampler.skinRenderer)
                BindHand(hand, wrist, sampler.skinRenderer);

            Matrix4x4 toBoard = _board.worldToLocalMatrix;
            for (int i = 0; i < vertices.Count; i++)
                hand.Vertices[i] = toBoard.MultiplyPoint3x4(vertices[i]);

            // The bare forearm is a separate skinned renderer. Include it
            // in the wrist frame along with the palm and fingers.
            int offset = vertices.Count;
            for (int i = 1; i < hand.Renderers.Length; i++)
            {
                SkinnedMeshRenderer skin = hand.Renderers[i];
                if (_extraSkinBake == null)
                {
                    _extraSkinBake = new Mesh { name = "Desktop forearm contact readback" };
                    _extraSkinBake.MarkDynamic();
                }
                skin.BakeMesh(_extraSkinBake, true);
                _extraSkinBake.GetVertices(_extraVertices);
                Matrix4x4 skinToBoard = toBoard * skin.transform.localToWorldMatrix;
                for (int vertex = 0; vertex < _extraVertices.Count; vertex++)
                    hand.Vertices[offset++] = skinToBoard.MultiplyPoint3x4(_extraVertices[vertex]);
            }

            hand.Digits = digits;
            hand.RawOrigin = toBoard.MultiplyPoint3x4(wrist.transform.position);
            hand.Skin.Read(hand.Vertices, hand.RawOrigin);
            hand.Prepared = true;
            return true;
        }

        private static void BindHand(Hand hand, FirstPersonWrist wrist, SkinnedMeshRenderer palm)
        {
            var renderers = new List<SkinnedMeshRenderer> { palm };
            int vertexCount = palm.sharedMesh.vertexCount;
            foreach (SkinnedMeshRenderer skin in wrist.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skin == palm || !skin.enabled || skin.sharedMesh == null) continue;
                renderers.Add(skin);
                vertexCount += skin.sharedMesh.vertexCount;
            }

            hand.Wrist = wrist;
            hand.Renderers = renderers.ToArray();
            hand.Vertices = new Vector3[vertexCount];
            hand.Skin = new DesktopHandCollision.SkinBounds(hand.Renderers);
            hand.HasPrevious = false;
        }

        public void FinishFrame()
        {
            Hand left = _hands[0];
            Hand right = _hands[1];
            Vector3 leftTarget = left.RawOrigin;
            Vector3 rightTarget = right.RawOrigin;
            ConstrainToKeyboard(0, ref leftTarget, true);
            ConstrainToKeyboard(1, ref rightTarget, true);

            if (left.Prepared && right.Prepared)
            {
                bool havePrevious = left.HasPrevious && right.HasPrevious;
                if (havePrevious)
                {
                    if (_layout == null)
                        DesktopHandCollision.LimitPianoMotion(left.Skin, right.Skin, left.PreviousOrigin,
                            right.PreviousOrigin, left.PreviousRawOrigin, right.PreviousRawOrigin,
                            ref leftTarget, ref rightTarget);
                    else
                        DesktopHandCollision.LimitMotion(left.Skin, right.Skin, left.PreviousOrigin,
                            right.PreviousOrigin, ref leftTarget, ref rightTarget);
                    ConstrainToKeyboard(0, ref leftTarget);
                    ConstrainToKeyboard(1, ref rightTarget);
                }

                Vector3 priorSeparation = havePrevious ? right.PreviousOrigin - left.PreviousOrigin :
                    rightTarget - leftTarget;
                float leftMotion = havePrevious ? (left.RawOrigin - left.PreviousRawOrigin).magnitude +
                    left.Skin.PoseChangeM : 1f;
                float rightMotion = havePrevious ? (right.RawOrigin - right.PreviousRawOrigin).magnitude +
                    right.Skin.PoseChangeM : 1f;
                if (DesktopHandCollision.RepairOverlap(left.Skin, right.Skin, priorSeparation,
                    leftMotion, rightMotion, ref leftTarget, ref rightTarget))
                {
                    ConstrainToKeyboard(0, ref leftTarget);
                    ConstrainToKeyboard(1, ref rightTarget);
                }
            }

            ApplyResolvedHand(0, leftTarget);
            ApplyResolvedHand(1, rightTarget);
        }

        private void ConstrainToKeyboard(int side, ref Vector3 target, bool firstPass = false)
        {
            Hand hand = _hands[side];
            if (_layout == null || !hand.Prepared) return;

            Vector3 offset = target - hand.RawOrigin;
            var horizontal = new Vector2(offset.x, offset.z);
            SurfaceSamples samples = _layout.Samples[side];
            if (!samples.Captured || horizontal != samples.HorizontalOffset)
            {
                samples.Begin(horizontal);
                Vector3 horizontalShift = new Vector3(horizontal.x, 0f, horizontal.y);
                for (int i = 0; i < hand.Vertices.Length; i++)
                {
                    Vector3 point = hand.Vertices[i] + horizontalShift;
                    if (!_layout.Housing.Contains(point)) continue;
                    samples.MinimumOffsetY = Mathf.Max(samples.MinimumOffsetY, _layout.Housing.TopM - point.y);
                    int keyIndex = _layout.KeyIndexAt(point);
                    if (keyIndex < 0) continue;

                    samples.Lowest[keyIndex] = Mathf.Min(samples.Lowest[keyIndex], point.y);
                    int digit = i < hand.Digits.Count ? hand.Digits[i] : -1;
                    if (digit < 0) continue;
                    int sampleIndex = keyIndex * DigitsPerHand + digit;
                    if (point.y < samples.Tips[sampleIndex].y)
                        samples.Tips[sampleIndex] = point;
                }

                // Non-fingertip skin also stops at the surface, but cannot type.
                for (int i = 0; i < _layout.Keys.Length; i++)
                {
                    float stop = _layout.Keys[i].Surface.TopM - KeyboardKeycapVisual.MaxTravelM - samples.Lowest[i];
                    if (stop <= samples.MinimumOffsetY) continue;
                    samples.MinimumOffsetY = stop;
                    samples.StopId = _layout.Keys[i].ObjectId;
                }
            }

            float floor = hand.RawOrigin.y + samples.MinimumOffsetY;
            if (firstPass)
            {
                if (!hand.HasPrevious) hand.Stroke = default;
                target.y = hand.Stroke.Resolve(samples.StopId, target.y, floor);
            }
            else target.y = Mathf.Max(target.y, floor);
        }

        private void ApplyResolvedHand(int side, Vector3 target)
        {
            Hand hand = _hands[side];
            hand.HasPrevious = hand.Prepared;
            if (!hand.Prepared) return;

            hand.PreviousRawOrigin = hand.RawOrigin;
            hand.PreviousOrigin = target;
            Vector3 offset = target - hand.RawOrigin;
            if (offset != Vector3.zero)
            {
                hand.Wrist.SetDesktopContactOffset(_board.TransformVector(offset));
                hand.OffsetApplied = true;
            }

            if (_layout == null) return;
            RecordContacts(side, offset.y);
            _usedThisFrame = true;
        }

        private void RecordContacts(int side, float heightOffset)
        {
            SurfaceSamples samples = _layout.Samples[side];
            for (int i = 0; i < _layout.Keys.Length; i++)
            {
                Key key = _layout.Keys[i];
                float capTravel = Mathf.Clamp(key.Surface.TopM - (samples.Lowest[i] + heightOffset),
                    0f, KeyboardKeycapVisual.MaxTravelM);
                _layout.Travel[i] = Mathf.Max(_layout.Travel[i], capTravel);

                for (int digit = 0; digit < DigitsPerHand; digit++)
                {
                    Vector3 point = samples.Tips[i * DigitsPerHand + digit];
                    if (float.IsPositiveInfinity(point.y)) continue;
                    point.y += heightOffset;
                    float clearance = point.y - key.Surface.TopM;
                    int actor = side * DigitsPerHand + digit;
                    FingerReading previous = _readings[actor];
                    if (previous.ObjectId == 0 || clearance < previous.ClearanceM)
                        _readings[actor] = new FingerReading(key.ObjectId, _board.TransformPoint(point), clearance);
                }
            }
        }

        public bool TryGetReading(int actor, float maximumClearanceM, out FingerReading reading)
        {
            reading = _readings[actor];
            return reading.ObjectId != 0 && reading.ClearanceM <= maximumClearanceM;
        }

        public float SwitchDistance(int actor, in FingerReading reading)
        {
            int index = _layout.IndexOf(reading.ObjectId);
            int owner = _layout.Owner[index];
            // Several fingertips may touch a wide cap. Its switch can go down
            // once and rearms only after the cap itself rises.
            if (owner < 0 && reading.ClearanceM <= -ActuationTravelM)
                _layout.Owner[index] = owner = actor;
            if (owner >= 0 && owner != actor) return HostEnterDistanceM * 2f;
            return reading.HostDistanceM;
        }

        public bool TryGetTravel(int objectId, out float travelM)
        {
            int index = _usedThisFrame ? _layout.IndexOf(objectId) : -1;
            travelM = index < 0 ? 0f : _layout.Travel[index];
            return index >= 0;
        }

        private readonly struct Footprint
        {
            public readonly float TopM;
            private readonly float _minX;
            private readonly float _maxX;
            private readonly float _minZ;
            private readonly float _maxZ;

            public Footprint(Vector3 center, Vector3 halfSize, float topM)
            {
                TopM = topM;
                _minX = center.x - halfSize.x;
                _maxX = center.x + halfSize.x;
                _minZ = center.z - halfSize.z;
                _maxZ = center.z + halfSize.z;
            }

            public bool Contains(Vector3 point) =>
                point.x >= _minX && point.x <= _maxX && point.z >= _minZ && point.z <= _maxZ;
        }

        private readonly struct Key
        {
            public readonly int ObjectId;
            public readonly Footprint Surface;

            public Key(int objectId, Footprint surface)
            {
                ObjectId = objectId;
                Surface = surface;
            }
        }

        private sealed class Layout
        {
            public readonly Footprint Housing;
            public readonly Key[] Keys;
            public readonly float[] Travel;
            public readonly int[] Owner;
            public readonly SurfaceSamples[] Samples;

            public Layout(Transform board, Renderer housing, KeyboardTargetDescriptor[] descriptors,
                GraspGeometryTarget[] targets)
            {
                Bounds bounds = housing.bounds;
                Vector3 center = board.InverseTransformPoint(bounds.center);
                Housing = new Footprint(center, bounds.extents, center.y + bounds.extents.y);
                Keys = new Key[descriptors.Length];
                Travel = new float[Keys.Length];
                Owner = new int[Keys.Length];
                ResetOwners();
                Samples = new[] { new SurfaceSamples(Keys.Length), new SurfaceSamples(Keys.Length) };
                for (int i = 0; i < descriptors.Length; i++)
                {
                    int id = descriptors[i].ObjectId;
                    GraspGeometryTarget key = Array.Find(targets, item => item != null && item.objectId == id);
                    if (key == null) throw new InvalidOperationException($"Missing key surface {id}.");
                    Vector3 keyCenter = board.InverseTransformPoint(key.transform.position);
                    // The saved cap crowns sit at board-local y=0.
                    Keys[i] = new Key(id, new Footprint(keyCenter, key.boxSizeM * 0.5f, 0f));
                }
            }

            public int IndexOf(int objectId)
            {
                for (int i = 0; i < Keys.Length; i++)
                    if (Keys[i].ObjectId == objectId) return i;
                return -1;
            }

            public void ResetOwners()
            {
                for (int i = 0; i < Owner.Length; i++) Owner[i] = -1;
            }

            public int KeyIndexAt(Vector3 point)
            {
                for (int i = 0; i < Keys.Length; i++)
                    if (Keys[i].Surface.Contains(point)) return i;
                return -1;
            }

        }

        private sealed class SurfaceSamples
        {
            public readonly float[] Lowest;
            public readonly Vector3[] Tips;
            public Vector2 HorizontalOffset;
            public float MinimumOffsetY;
            public int StopId;
            public bool Captured;

            public SurfaceSamples(int keyCount)
            {
                Lowest = new float[keyCount];
                Tips = new Vector3[keyCount * DigitsPerHand];
            }

            public void Begin(Vector2 offset)
            {
                Captured = true;
                HorizontalOffset = offset;
                MinimumOffsetY = float.NegativeInfinity;
                StopId = 0;
                for (int i = 0; i < Lowest.Length; i++) Lowest[i] = float.PositiveInfinity;
                var missing = new Vector3(0f, float.PositiveInfinity, 0f);
                for (int i = 0; i < Tips.Length; i++) Tips[i] = missing;
            }
        }
    }
}
