using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // E5V3: header, count, ordered (geometry digest, #vertices, samples), SHA256(payload).
    // This is a consistency check on the rest mesh, not a signature of its authorship.
    public static class E50Cavity
    {
        public const string Schema = "E5V3";
        const int DigestSize = 32;
        public const int SurfaceCount = 6;

        // Must match the surface identifiers used by the vertex shader and GLB.
        public static int Surface(int alpha) =>
            alpha==20 || alpha==26 ? 0 : alpha==18 || alpha==24 ? 1 :
            alpha>=128 ? 2 : alpha==96 || alpha==45 || alpha==70 ? 3 : alpha==83 ? 4 : 5;

        static float Clean(float value) => value == 0f ? 0f : value;
        static void Pose(BinaryWriter writer, Transform node, Transform root)
        {
            if(node!=root) Pose(writer,node.parent,root);
            writer.Write(node.name);
            var p=node.localPosition;
            var q=node.localRotation;
            var s=node.localScale;
            writer.Write(Clean(-p.x)); writer.Write(Clean(p.y)); writer.Write(Clean(p.z));
            writer.Write(Clean(q.x)); writer.Write(Clean(-q.y)); writer.Write(Clean(-q.z)); writer.Write(Clean(q.w));
            writer.Write(Clean(s.x)); writer.Write(Clean(s.y)); writer.Write(Clean(s.z));
        }

        // Canonical GLB basis (-X, Y, Z), float32 LE, including winding reversal
        // and the six primitive buckets. Compare the order, not a vertex set.
        static byte[] PartDigest(MeshFilter part, Transform root, SHA256 hash, MemoryStream stream, BinaryWriter writer)
        {
            stream.SetLength(0);
            var mesh=part.sharedMesh;
            writer.Write(mesh.name);
            Pose(writer,part.transform,root);
            writer.Write(mesh.vertexCount);
            void WriteVectors(Vector3[] vectors)
            {
                foreach(var p in vectors)
                {
                    writer.Write(-p.x);
                    writer.Write(p.y);
                    writer.Write(p.z);
                }
            }
            WriteVectors(mesh.vertices);
            WriteVectors(mesh.normals);
            var triangles=mesh.triangles;
            var paint=mesh.colors32;
            for(int m=0;m<SurfaceCount;m++)
            {
                int start=(int)stream.Position;
                writer.Write(0);
                for(int t=0;t<triangles.Length;t+=3)
                {
                    if(Surface(paint[triangles[t]].a)!=m) continue;
                    writer.Write(triangles[t]);
                    writer.Write(triangles[t+2]);
                    writer.Write(triangles[t+1]);
                }
                long end=stream.Position;
                stream.Position=start;
                writer.Write((int)(end-start-4)/4);
                stream.Position=end;
            }
            stream.Position=0;
            return hash.ComputeHash(stream);
        }

        static bool Matches(byte[] packet,int offset,byte[] digest)
        {
            for(int i=0;i<digest.Length;i++) if(packet[offset+i]!=digest[i]) return false;
            return true;
        }

        // Validate every record before touching UV2. A stale or missing bake must
        // never leave a mixture of shaded and unshaded parts on a single chair.
        public static bool TryApply(Transform root, byte[] packet, out string status, out string fingerprint)
        {
            var parts=root.GetComponentsInChildren<MeshFilter>(true);
            var offsets=new int[parts.Length];
            var digests=new byte[parts.Length*DigestSize];
            using var hash=SHA256.Create();
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream,Encoding.UTF8,true);
            int expected=8+DigestSize;
            for(int i=0;i<parts.Length;i++)
            {
                var part=parts[i];
                expected+=DigestSize+4+part.sharedMesh.vertexCount;
                var digest=PartDigest(part,root,hash,stream,writer);
                Buffer.BlockCopy(digest,0,digests,i*DigestSize,DigestSize);
            }
            fingerprint=BitConverter.ToString(hash.ComputeHash(digests)).Replace("-","").ToLowerInvariant();
            status=Validate(parts,offsets,packet,expected,digests,hash);
            bool ok=status=="ok";
            for(int i=0;i<parts.Length;i++)
            {
                var mesh=parts[i].sharedMesh;
                if(!ok)
                {
                    mesh.uv2=Array.Empty<Vector2>();
                    continue;
                }
                var uv=new Vector2[mesh.vertexCount];
                for(int j=0;j<uv.Length;j++) uv[j].x=packet[offsets[i]+j]*(1f/255f);
                mesh.uv2=uv;
            }
            return ok;
        }

        static string Validate(MeshFilter[] parts,int[] offsets,byte[] packet,int expected,byte[] digests,SHA256 hash)
        {
            if(packet==null || packet.Length==0) return "missing";
            if(packet.Length<8) return "truncated";
            if(Encoding.ASCII.GetString(packet,0,4)!=Schema) return "bad signature";
            if(BitConverter.ToInt32(packet,4)!=parts.Length) return "part count";
            if(packet.Length!=expected) return packet.Length<expected ? "truncated or changed size" : "extra data or changed size";
            int footer=packet.Length-DigestSize;
            if(!Matches(packet,footer,hash.ComputeHash(packet,0,footer))) return "checksum";
            int pos=8;
            for(int i=0;i<parts.Length;i++)
            {
                var mesh=parts[i].sharedMesh;
                for(int j=0;j<DigestSize;j++)
                    if(packet[pos+j]!=digests[i*DigestSize+j]) return "geometry "+mesh.name;
                pos+=DigestSize;
                if(BitConverter.ToInt32(packet,pos)!=mesh.vertexCount) return "vertices "+mesh.name;
                offsets[i]=pos+4;
                pos=offsets[i]+mesh.vertexCount;
            }
            return "ok";
        }
    }
}
