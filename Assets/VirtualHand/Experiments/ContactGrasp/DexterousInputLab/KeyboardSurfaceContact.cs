using System;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    /// <summary>Stops desktop replay poses at the keyboard and reads the resulting key stroke.</summary>
    internal sealed class KeyboardSurfaceContact
    {
        private const int DigitsPerHand = 5;
        private const float ActuationTravelM = 0.0007f;
        private const float HostEnterDistanceM = 0.005f;

        private readonly Transform _board;
        private readonly Layout _qwerty;
        private readonly Layout _nineKey;
        private readonly Transform[] _offsetRoots = new Transform[2];
        private readonly Vector3[] _restPositions = new Vector3[2];
        private readonly bool[] _lifted = new bool[2];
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

        public void BeginFrame(bool useQwerty, bool useNineKey)
        {
            for (int i = 0; i < _offsetRoots.Length; i++)
            {
                if (_lifted[i] && _offsetRoots[i] != null)
                    _offsetRoots[i].localPosition = _restPositions[i];
                _lifted[i] = false;
            }

            Array.Clear(_readings, 0, _readings.Length);
            _usedThisFrame = false;
            Layout nextLayout = useNineKey ? _nineKey : useQwerty ? _qwerty : null;
            if (nextLayout != _layout) _layout?.ResetOwners();
            _layout = nextLayout;
            if (_layout == null) return;
            for (int i = 0; i < _layout.Keys.Length; i++)
            {
                if (_layout.Travel[i] <= 0f) _layout.Owner[i] = -1;
                _layout.Travel[i] = 0f;
            }
        }

        public bool ApplyHand(int side, FirstPersonWrist wrist, Pose pose, ElenaSkinContactSampler sampler)
        {
            if (_layout == null || wrist == null || wrist.visualRoot == null ||
                !wrist.ApplyCalibratedWristPose(pose) || !sampler.TryReadBakedSkin(out var vertices, out var digits))
                return false;

            Transform visualRoot = wrist.visualRoot;
            if (_offsetRoots[side] != visualRoot)
            {
                _offsetRoots[side] = visualRoot;
                _restPositions[side] = visualRoot.localPosition;
            }

            _layout.ResetHand();
            float lift = 0f;
            Matrix4x4 toBoard = _board.worldToLocalMatrix;
            for (int i = 0; i < vertices.Count; i++)
            {
                Vector3 point = toBoard.MultiplyPoint3x4(vertices[i]);
                if (!_layout.Housing.Contains(point)) continue;

                lift = Mathf.Max(lift, _layout.Housing.TopM - point.y);
                int keyIndex = _layout.KeyIndexAt(point);
                if (keyIndex < 0) continue;

                if (point.y < _layout.Lowest[keyIndex])
                    _layout.Lowest[keyIndex] = point.y;
                int digit = digits[i];
                if (digit < 0) continue;
                int sampleIndex = keyIndex * DigitsPerHand + digit;
                if (point.y < _layout.Tips[sampleIndex].y)
                    _layout.Tips[sampleIndex] = point;
            }

            // The full skinned surface limits the hand, including non-fingertip
            // geometry. Only distal skin can turn physical travel into typed input.
            for (int i = 0; i < _layout.Keys.Length; i++)
                lift = Mathf.Max(lift, _layout.Keys[i].Surface.TopM -
                    KeyboardKeycapVisual.MaxTravelM - _layout.Lowest[i]);

            if (lift > 0f)
            {
                visualRoot.localPosition = _restPositions[side] +
                    visualRoot.parent.InverseTransformVector(_board.up * lift);
                _lifted[side] = true;
            }
            RecordContacts(side, lift);
            _usedThisFrame = true;
            return true;
        }

        private void RecordContacts(int side, float lift)
        {
            for (int i = 0; i < _layout.Keys.Length; i++)
            {
                Key key = _layout.Keys[i];
                float capTravel = Mathf.Clamp(key.Surface.TopM - (_layout.Lowest[i] + lift),
                    0f, KeyboardKeycapVisual.MaxTravelM);
                _layout.Travel[i] = Mathf.Max(_layout.Travel[i], capTravel);

                for (int digit = 0; digit < DigitsPerHand; digit++)
                {
                    Vector3 point = _layout.Tips[i * DigitsPerHand + digit];
                    if (float.IsPositiveInfinity(point.y)) continue;
                    point.y += lift;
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
            public readonly float[] Lowest;
            public readonly Vector3[] Tips;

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
                Lowest = new float[Keys.Length];
                Tips = new Vector3[Keys.Length * DigitsPerHand];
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

            public void ResetHand()
            {
                for (int i = 0; i < Lowest.Length; i++) Lowest[i] = float.PositiveInfinity;
                var missing = new Vector3(0f, float.PositiveInfinity, 0f);
                for (int i = 0; i < Tips.Length; i++) Tips[i] = missing;
            }
        }
    }
}
