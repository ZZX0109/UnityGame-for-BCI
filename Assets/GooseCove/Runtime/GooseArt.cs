using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using System.Collections.Generic;

namespace GooseCove.Sorting
{
    // One shared, pre-lit mesh per costume. No importer package or network requests at runtime.
    internal sealed class GooseArt : IDisposable
    {
        internal readonly Mesh[] Flock = new Mesh[GooseRound.TypeCount];
        readonly Dictionary<int, Material> palette = new Dictionary<int, Material>();
        readonly Shader shader;
        readonly bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;

        internal GooseArt()
        {
            shader = Resources.Load<Shader>("GooseCove/Lagoon");
            var packed = Resources.Load<TextAsset>("GooseCove/Flock");
            if (!shader || !packed) throw new InvalidDataException("Missing GooseCove Resources");
            using (var reader = new BinaryReader(new GZipStream(new MemoryStream(packed.bytes), CompressionMode.Decompress)))
            {
                if (reader.ReadUInt32() != 0x31564347) throw new InvalidDataException("Expected GCV1");
                for (int kind = 0; kind < Flock.Length; kind++)
                {
                    var points = new Vector3[reader.ReadUInt16()];
                    var indices = new int[reader.ReadUInt16()];
                    var colors = new Color32[points.Length];
                    for (int i = 0; i < points.Length; i++)
                    {
                        points[i] = new Vector3(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16()) / 30000f;
                        Color c = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), 255);
                        colors[i] = linear ? c.linear : c;
                    }
                    for (int i = 0; i < indices.Length; i++) indices[i] = reader.ReadUInt16();
                    var mesh = new Mesh { name = "Goose " + kind, vertices = points, colors32 = colors, triangles = indices };
                    mesh.RecalculateBounds();
                    mesh.UploadMeshData(true);
                    Flock[kind] = mesh;
                }
            }
        }

        internal static Color Tone(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);

        internal Material Paint(int hex)
        {
            if (!palette.TryGetValue(hex, out var value))
            {
                value = new Material(shader) { color = Tone(hex), enableInstancing = true };
                palette.Add(hex, value);
            }
            return value;
        }

        public void Dispose()
        {
            foreach (var mesh in Flock) UnityEngine.Object.Destroy(mesh);
            foreach (var item in palette.Values) UnityEngine.Object.Destroy(item);
        }
    }
}
