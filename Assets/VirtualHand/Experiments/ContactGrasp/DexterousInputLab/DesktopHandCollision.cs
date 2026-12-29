using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    /// <summary>Limits the relative motion of the two desktop hands using their posed skin.</summary>
    internal static class DesktopHandCollision
    {
        private const float ClearanceM = 0.0006f;
        private const float SweepBackoffM = 0.0001f;
        private const float Epsilon = 1e-6f;
        private static readonly Vector3[] Axes =
        {
            Vector3.right, Vector3.up, Vector3.forward,
            new Vector3(1, 1, 0).normalized, new Vector3(1, -1, 0).normalized,
            new Vector3(1, 0, 1).normalized, new Vector3(1, 0, -1).normalized,
            new Vector3(0, 1, 1).normalized, new Vector3(0, 1, -1).normalized,
        };

        internal sealed class SkinBounds
        {
            private readonly int[][] _regions;
            private readonly float[] _minima;
            private readonly float[] _maxima;
            private bool _hasPose;
            public int Count => _regions.Length;
            public float PoseChangeM { get; private set; }

            public SkinBounds(SkinnedMeshRenderer[] skins)
            {
                var regions = new List<int[]>();
                int vertexOffset = 0;
                foreach (SkinnedMeshRenderer skin in skins)
                {
                    Mesh mesh = skin.sharedMesh;
                    AddRegions(mesh, vertexOffset, regions);
                    vertexOffset += mesh.vertexCount;
                }
                _regions = regions.ToArray();
                _minima = new float[Count * Axes.Length];
                _maxima = new float[_minima.Length];
            }

            public void Read(Vector3[] boardVertices, Vector3 origin)
            {
                PoseChangeM = 0f;
                for (int region = 0; region < Count; region++)
                for (int axis = 0; axis < Axes.Length; axis++)
                {
                    float min = float.PositiveInfinity;
                    float max = float.NegativeInfinity;
                    foreach (int vertex in _regions[region])
                    {
                        float projection = Vector3.Dot(boardVertices[vertex] - origin, Axes[axis]);
                        min = Mathf.Min(min, projection);
                        max = Mathf.Max(max, projection);
                    }

                    int index = region * Axes.Length + axis;
                    if (_hasPose)
                        PoseChangeM = Mathf.Max(PoseChangeM,
                            Mathf.Max(Mathf.Abs(min - _minima[index]), Mathf.Abs(max - _maxima[index])));
                    _minima[index] = min;
                    _maxima[index] = max;
                }
                _hasPose = true;
            }

            public float Min(int region, int axis) => _minima[region * Axes.Length + axis];
            public float Max(int region, int axis) => _maxima[region * Axes.Length + axis];

            private static void AddRegions(Mesh mesh, int vertexOffset, List<int[]> layout)
            {
                BoneWeight[] weights = mesh.boneWeights;
                var dominant = new int[weights.Length];
                for (int i = 0; i < dominant.Length; i++)
                    dominant[i] = ElenaSkinContactSampler.DominantBoneIndex(weights[i]);

                // Each rendered triangle belongs to one region. Keep all three vertices
                // in that region so the convex bounds cover the complete skin.
                var regions = new Dictionary<int, HashSet<int>>();
                int[] triangles = mesh.triangles;
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int a = triangles[i];
                    int b = triangles[i + 1];
                    int c = triangles[i + 2];
                    int bone = dominant[b] == dominant[c] ? dominant[b] : dominant[a];
                    if (!regions.TryGetValue(bone, out HashSet<int> vertices))
                    {
                        vertices = new HashSet<int>();
                        regions.Add(bone, vertices);
                    }
                    vertices.Add(a + vertexOffset);
                    vertices.Add(b + vertexOffset);
                    vertices.Add(c + vertexOffset);
                }

                foreach (HashSet<int> vertices in regions.Values)
                {
                    var indices = new int[vertices.Count];
                    vertices.CopyTo(indices);
                    layout.Add(indices);
                }
            }
        }

        // A desktop control can be pushed well past the other wrist. Only
        // integrate fresh pressure from the displayed pose until the control
        // comes back across it. Repeated input must not replay old overtravel.
        private static float DepthTarget(float displayed, float prior, float raw)
        {
            if (Mathf.Abs(prior - displayed) <= Epsilon ||
                (prior - displayed) * (raw - displayed) <= 0f)
                return raw;
            float delta = raw - prior;
            // Reversing within the blocked interval just removes pressure.
            // A large slider reset must never launch the hand past its target.
            return delta * (raw - displayed) > 0f ? displayed + delta : displayed;
        }

        internal static void LimitPianoMotion(SkinBounds leftSkin, SkinBounds rightSkin,
            Vector3 previousLeft, Vector3 previousRight, Vector3 priorLeftRaw, Vector3 priorRightRaw,
            ref Vector3 leftTarget, ref Vector3 rightTarget)
        {
            float leftStroke = leftTarget.y - priorLeftRaw.y;
            float rightStroke = rightTarget.y - priorRightRaw.y;
            leftTarget.z = DepthTarget(previousLeft.z, priorLeftRaw.z, leftTarget.z);
            rightTarget.z = DepthTarget(previousRight.z, priorRightRaw.z, rightTarget.z);
            float requestedSum = leftTarget.z + rightTarget.z;

            LimitMotion(leftSkin, rightSkin, previousLeft, previousRight, ref leftTarget, ref rightTarget, true);

            // The normal solver already splits opposing depth inputs. On a
            // common stroke both hands can also yield along the keys. Preserve
            // their swept relative path by adding the same translation to both.
            // Pay for it from the common vertical distance, so a resting hand
            // cannot be pushed and a tiny stroke cannot cause a large slide.
            if (leftStroke * rightStroke <= 0f) return;
            float sign = Mathf.Sign(leftStroke);
            float common = Mathf.Min(Mathf.Abs(leftStroke), Mathf.Abs(rightStroke));
            common = Mathf.Min(common, (leftTarget.y - previousLeft.y) * sign);
            common = Mathf.Min(common, (rightTarget.y - previousRight.y) * sign);
            if (common <= Epsilon) return;

            float shift = Mathf.Clamp((requestedSum - (leftTarget.z + rightTarget.z)) * .5f, -common, common);
            if (Mathf.Abs(shift) <= Epsilon) return;
            float vertical = Mathf.Sqrt(Mathf.Max(0f, common * common - shift * shift));
            var transfer = new Vector3(0f, sign * (vertical - common), shift);
            leftTarget += transfer;
            rightTarget += transfer;
        }

        public static void LimitMotion(SkinBounds leftSkin, SkinBounds rightSkin, Vector3 previousLeft,
            Vector3 previousRight, ref Vector3 leftTarget, ref Vector3 rightTarget, bool piano = false)
        {
            Vector3 left = previousLeft;
            Vector3 right = previousRight;
            for (int pass = 0; pass < 3; pass++)
            {
                Vector3 relativeStep = (rightTarget - right) - (leftTarget - left);
                if (!FirstOverlap(leftSkin, rightSkin, right - left, relativeStep,
                    out float entry, out Vector3 normal))
                    return;

                float fraction = Mathf.Max(0f, entry - SweepBackoffM / Mathf.Max(relativeStep.magnitude, Epsilon));
                left = Vector3.LerpUnclamped(left, leftTarget, fraction);
                right = Vector3.LerpUnclamped(right, rightTarget, fraction);

                float leftInward = Mathf.Max(0f, Vector3.Dot(leftTarget - left, normal));
                float rightInward = Mathf.Max(0f, -Vector3.Dot(rightTarget - right, normal));
                float inward = -Vector3.Dot((rightTarget - right) - (leftTarget - left), normal);
                if (normal == Vector3.zero || inward <= Epsilon) break;

                float leftShare = leftInward / (leftInward + rightInward);
                Vector3 correction = SlideDirection(normal, piano);
                leftTarget -= correction * (inward * leftShare);
                rightTarget += correction * (inward * (1f - leftShare));
            }

            leftTarget = left;
            rightTarget = right;
        }

        // Keep a stroke in its lane. Both YZ and XZ support planes can absorb
        // contact along the length of a key. A normal-only XZ correction would
        // turn a blocked depth request into lateral motion across adjacent keys.
        // Pure X and Y faces still stop the stroke. dot(correction, normal) is one.
        // Re-sweep the new path against all regions, including both forearms.
        internal static Vector3 SlideDirection(Vector3 normal, bool piano)
        {
            if (piano && Mathf.Abs(normal.z) > 0.5f)
                return Vector3.forward / normal.z;
            return normal;
        }

        public static bool RepairOverlap(SkinBounds leftSkin, SkinBounds rightSkin, Vector3 priorSeparation,
            float leftMotion, float rightMotion, ref Vector3 left, ref Vector3 right)
        {
            if (!Overlaps(leftSkin, rightSkin, right - left))
                return false;

            // A new finger pose, or lifting one hand onto a key, can change the
            // shapes at their existing positions. Separate on a horizontal plane
            // so the following keyboard-height correction cannot undo it.
            int axis = Mathf.Abs(priorSeparation.x) >= Mathf.Abs(priorSeparation.z) ? 0 : 2;
            bool forward = Vector3.Dot(priorSeparation, Axes[axis]) >= 0f;
            float edgeLeft = Extreme(leftSkin, axis, forward) + Vector3.Dot(left, Axes[axis]);
            float edgeRight = Extreme(rightSkin, axis, !forward) + Vector3.Dot(right, Axes[axis]);
            float sign = forward ? 1f : -1f;
            float required = (edgeLeft - edgeRight) * sign + ClearanceM + SweepBackoffM;
            Vector3 correction = Axes[axis] * (required * sign);
            float totalMotion = leftMotion + rightMotion;
            float share = totalMotion > Epsilon ? leftMotion / totalMotion : 0.5f;
            left -= correction * share;
            right += correction * (1f - share);
            return true;
        }

        public static bool Overlaps(SkinBounds left, SkinBounds right, Vector3 rightMinusLeft) =>
            FirstOverlap(left, right, rightMinusLeft, Vector3.zero, out _, out _);

        private static float Extreme(SkinBounds shape, int axis, bool max)
        {
            float value = max ? float.NegativeInfinity : float.PositiveInfinity;
            for (int i = 0; i < shape.Count; i++)
                value = max ? Mathf.Max(value, shape.Max(i, axis)) : Mathf.Min(value, shape.Min(i, axis));
            return value;
        }

        private static bool FirstOverlap(SkinBounds left, SkinBounds right, Vector3 from, Vector3 step,
            out float earliest, out Vector3 normal)
        {
            Span<float> position = stackalloc float[9];
            Span<float> velocity = stackalloc float[9];
            for (int i = 0; i < Axes.Length; i++)
            {
                position[i] = Vector3.Dot(from, Axes[i]);
                velocity[i] = Vector3.Dot(step, Axes[i]);
            }

            earliest = 1f;
            normal = Vector3.zero;
            for (int a = 0; a < left.Count; a++)
            for (int b = 0; b < right.Count; b++)
            {
                if (!OverlapWindow(left, a, right, b, position, velocity, out float enter, out int plane) ||
                    enter >= earliest)
                    continue;
                earliest = Mathf.Max(0f, enter);
                normal = enter < 0f ? Vector3.zero : (velocity[plane] > 0f ? -Axes[plane] : Axes[plane]);
                if (earliest == 0f && normal == Vector3.zero) return true;
            }
            return earliest < 1f;
        }

        private static bool OverlapWindow(SkinBounds left, int a, SkinBounds right, int b,
            ReadOnlySpan<float> position, ReadOnlySpan<float> velocity, out float enter, out int plane)
        {
            enter = float.NegativeInfinity;
            float exit = 1f;
            plane = 0;
            for (int axis = 0; axis < Axes.Length; axis++)
            {
                float min = left.Min(a, axis) - right.Max(b, axis) - ClearanceM;
                float max = left.Max(a, axis) - right.Min(b, axis) + ClearanceM;
                float speed = velocity[axis];
                if (Mathf.Abs(speed) < Epsilon)
                {
                    if (position[axis] <= min || position[axis] >= max) return false;
                    continue;
                }

                float first = (min - position[axis]) / speed;
                float last = (max - position[axis]) / speed;
                float axisEnter = Mathf.Min(first, last);
                if (axisEnter > enter)
                {
                    enter = axisEnter;
                    plane = axis;
                }

                exit = Mathf.Min(exit, Mathf.Max(first, last));
                if (exit <= Mathf.Max(enter, 0f)) return false;
            }
            return true;
        }
    }
}
