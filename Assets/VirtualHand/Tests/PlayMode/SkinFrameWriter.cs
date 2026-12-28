#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.PlayTests
{
    // Same little-endian step/count/xyz records as the original BinaryWriter.
    internal sealed class SkinFrameWriter : IDisposable
    {
        const int Block = 1024;
        readonly float[] xyz = new float[Block * 3];
        readonly byte[] bytes = new byte[Block * 3 * sizeof(float)];
        readonly BinaryWriter output;

        internal SkinFrameWriter(Stream stream) => output = new BinaryWriter(stream);

        internal void Write(int step, IReadOnlyList<Vector3> points)
        {
            int count = points?.Count ?? 0;
            output.Write(step);
            output.Write(count);
            for (int start = 0; start < count; start += Block)
            {
                int n = Math.Min(Block, count - start);
                for (int i = 0; i < n; i++)
                {
                    var p = points[start + i];
                    xyz[i*3] = p.x;
                    xyz[i*3+1] = p.y;
                    xyz[i*3+2] = p.z;
                }
                int length = n * 3 * sizeof(float);
                Buffer.BlockCopy(xyz, 0, bytes, 0, length);
                if (!BitConverter.IsLittleEndian)
                    for (int i=0; i<length; i+=4) Array.Reverse(bytes, i, 4);
                output.Write(bytes, 0, length);
            }
        }

        public void Dispose() => output.Dispose();
    }

    public class SkinFrameWriterTests
    {
        [Test]
        public void ByteExactAcrossBlockBoundariesAndMissingSamples()
        {
            using var baseline = new MemoryStream();
            using var candidate = new MemoryStream();
            using var old = new BinaryWriter(baseline);
            using var current = new SkinFrameWriter(candidate);
            int step = 0;
            foreach (int count in new[] { 0, 1, 1023, 1024, 1025, 16495, 0, 7 })
            {
                var points = new Vector3[count];
                old.Write(++step);
                old.Write(count);
                for (int i=0; i<count; i++)
                {
                    var v = new Vector3(i*.00001f, -i*.000003f, (i%7)-.25f);
                    points[i] = v;
                    old.Write(v.x);
                    old.Write(v.y);
                    old.Write(v.z);
                }
                current.Write(step, count == 0 ? null : points);
            }
            Assert.AreEqual(baseline.Length, candidate.Length);
            Assert.True(System.Linq.Enumerable.SequenceEqual(baseline.ToArray(), candidate.ToArray()));
        }
    }
}
#endif