using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    // Each finger is drawn out and back so the polyline never joins two tips.
    internal sealed class HandTrackingOverlay
    {
        static readonly int[] Path =
        {
            0, 1, 0, 2,3,4,5,4,3,2,0, 6,7,8,9,10,9,8,7,6,0,
            11,12,13,14,15,14,13,12,11,0, 16,17,18,19,20,19,18,17,16,0,
            21,22,23,24,25,24,23,22,21,0
        };
        readonly LineRenderer raw, mapped;
        readonly Vector3[] points = new Vector3[Path.Length];

        internal HandTrackingOverlay(Transform space, Material material)
        {
            raw = Line("XR Hands", new Color(.1f,.96f,1f,.85f), .0022f, 1);
            mapped = Line("Elena", new Color(1f,.55f,.04f,1f), .001f, 2);

            LineRenderer Line(string label, Color tint, float width, int order)
            {
                var line = new GameObject(label).AddComponent<LineRenderer>();
                line.transform.SetParent(space, false);
                line.useWorldSpace = false;
                line.sharedMaterial = material;
                line.startColor = line.endColor = tint;
                line.widthMultiplier = width;
                line.sortingOrder = order;
                line.positionCount = Path.Length;
                return line;
            }
        }

        internal void Hide() { raw.enabled=mapped.enabled=false; }

        internal void Draw(BareHandJointFrame frame, Transform[] joints, Transform space, bool visible)
        {
            raw.enabled = frame.ValidJointCount == BareHandJointFrame.JointCount;
            mapped.enabled = visible;
            if (raw.enabled)
            {
                for (int i = 0; i < Path.Length; i++)
                {
                    frame.TryGetJoint(XRHandJointIDUtility.FromIndex(Path[i]), out Pose p);
                    points[i] = p.position;
                }
                raw.SetPositions(points);
            }
            if (!visible) return;
            for (int i = 0; i < Path.Length; i++)
                points[i] = space.InverseTransformPoint(joints[Path[i]].position);
            mapped.SetPositions(points);
        }
    }
}
