using System;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public class PadSweepTests
    {
        static readonly Vector3 X=Vector3.right,Y=Vector3.up,Z=Vector3.forward,O=Vector3.zero;
        readonly TriangleSurface sheet=new TriangleSurface(new[]{O,X,Y},new[]{0,1,2});

        [Test] public void FastCastFindsFirstThinFaceFromEitherSide()
        {
            var v=new Vector3[48];var indices=new int[48];
            for(int i=0;i<16;i++)
            {
                var a=Z*((i-8)*.0001f);
                v[3*i]=a;v[3*i+1]=a+X;v[3*i+2]=a+Y;
                for(int j=0;j<3;j++)indices[3*i+j]=3*i+j;
            }
            var mesh=new TriangleSurface(v,indices);
            var p=(X+Y)*.2f;
            foreach(int sign in new[]{1,-1})
            {
                var a=p+Z*sign;var b=p-Z*sign;
                var check=new SurfaceHit[1];
                Assert.Zero(mesh.Contacts(a,.006f,0,check));Assert.Zero(mesh.Contacts(b,.006f,0,check));
                Assert.True(mesh.Sweep(a,b,.006f,out var t,out var h,out int tested));
                float z=sign==1?.0007f:-.0008f;
                Assert.AreEqual((1-.006f-sign*z)/2,t,1e-6f);
                Assert.AreEqual(z,h.point.z,1e-7f);Assert.AreEqual(sign,h.normal.z,1e-6f);
                Assert.AreEqual(0,h.gap);Assert.That(tested,Is.InRange(1,16));
            }
        }

        [Test] public void ParallelApproachHitsFiniteEdgeAndVertexOutsideProjectedFace()
        {
            var p=.2f*X+.003f*Z;
            Assert.True(sheet.Sweep(p-.02f*Y,p+.02f*Y,.005f,out var t,out var h,out _));
            Assert.AreEqual(.4f,t,1e-6f);
            Assert.Less((h.point-.2f*X).magnitude,1e-7f);
            Assert.Less((h.normal-(-.8f*Y+.6f*Z)).magnitude,1e-6f);
            Assert.True(sheet.Sweep(-.003f*X-.02f*Y,-.003f*X+.02f*Y,.005f,out t,out h,out _));
            Assert.AreEqual(.4f,t,1e-6f);Assert.AreEqual(O,h.point);
            Assert.Less((h.normal-(-.6f*X-.8f*Y)).magnitude,1e-6f);
            // The side's infinite extension would intersect, but its segment never does.
            Assert.False(sheet.Sweep(-.008f*X-.02f*Y,-.008f*X+.02f*Y,.005f,out _,out _,out _));
        }

        [Test] public void StationaryOverlappingAndEndpointOnlyCastsAreDefined()
        {
            var p=.25f*(X+Y);var inside=p-.002f*Z;
            Assert.True(sheet.Sweep(inside,inside,.006f,out var t,out var h,out _));
            Assert.Zero(t);Assert.AreEqual(-.004f,h.gap,1e-7f);
            Assert.AreEqual(-Z,h.normal);Assert.AreEqual(p,h.point);
            Assert.True(sheet.Sweep(inside,p-Z,.006f,out t,out _,out _));Assert.Zero(t);
            Assert.False(sheet.Sweep(p+Z,p+Z,.006f,out t,out _,out int tested));
            Assert.AreEqual(1,t);Assert.Zero(tested);
            Assert.True(sheet.Sweep(p+Z,p+.006f*Z,.006f,out t,out h,out _));
            Assert.AreEqual(1,t);Assert.AreEqual(Z,h.normal);
            Assert.Throws<ArgumentException>(()=>sheet.Sweep(O,X,0,out _,out _,out _));
            Assert.Throws<ArgumentException>(()=>sheet.Sweep(X*float.NaN,X,.006f,out _,out _,out _));
        }

        [Test] public void ExactTangentAtVertexAndSmallMissRemainDistinct()
        {
            var p=-.006f*X;
            Assert.True(sheet.Sweep(p-.25f*Y,p+.25f*Y,.006f,out var t,out var h,out _));
            Assert.AreEqual(.5f,t,1e-6f);Assert.AreEqual(-X,h.normal);
            p-=.000001f*X;
            Assert.False(sheet.Sweep(p-.25f*Y,p+.25f*Y,.006f,out _,out _,out _));
        }

        [Test] public void FullSpeedBoreTransitRejectsWallAndCatchesOffsetPad()
        {
            var part=new MeshWorkpiece();
            var mesh=new TriangleSurface(part.vertices,part.indices);
            var a=Z*.15f;var b=-a;
            Assert.False(mesh.Sweep(a,b,.006f,out _,out _,out int tested));
            Assert.Less(tested,mesh.TriangleCount);
            var off=.014f*X;
            Assert.True(mesh.Sweep(a+off,b+off,.006f,out float t,out var h,out tested));
            Assert.Less(tested,mesh.TriangleCount);
            Assert.AreEqual((.15f-MeshWorkpiece.HalfHeight-.006f)/.30f,t,2e-6f);
            Assert.AreEqual(MeshWorkpiece.HalfHeight,h.point.z,1e-6f);
            Assert.Greater(h.normal.z,.999f);
            Assert.False(mesh.Sweep(-.1f*X+Z*.03f,.1f*X+Z*.03f,.006f,out _,out _,out _));
        }
    }
}
