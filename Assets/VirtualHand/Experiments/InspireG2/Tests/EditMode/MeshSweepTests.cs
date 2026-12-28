using System;
using NUnit.Framework;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2.Tests
{
    public class MeshSweepTests
    {
        static readonly Vector3 O=Vector3.zero,X=Vector3.right,Y=Vector3.up,Z=Vector3.forward;
        static readonly Quaternion I=Quaternion.identity;
        static readonly int[] Ids={0,1,2};
        const float Skin=.00001f;

        static MeshSweep Box(float x,float y,float z)
        {
            var points=new Vector3[8];
            for(int i=0;i<8;i++)points[i]=new Vector3((i&1)==0?-x:x,(i&2)==0?-y:y,(i&4)==0?-z:z);
            return new MeshSweep(points,new[]{
                0,1,3,0,3,2,4,7,5,4,6,7,0,5,1,0,4,5,2,3,7,2,7,6,
                0,2,6,0,6,4,1,5,7,1,7,3});
        }
        static MeshSweep Wall()=>new MeshSweep(new[]{new Vector3(-.1f,-.1f,0),
            new Vector3(.1f,-.1f,0),new Vector3(0,.1f,0)},Ids);

        static void Contact(MeshSweep.Hit h)
        {
            Assert.IsTrue(h.converged&&h.hit);
            Assert.That(h.time,Is.InRange(0f,1f));
            Assert.That(h.gap,Is.InRange(0f,Skin+.0000002f));
            Assert.That(h.normal.magnitude,Is.EqualTo(1).Within(.00001f));
            Assert.IsTrue(h.checks>0&&h.iterations>=h.checks&&h.triangleA>=0&&h.triangleB>=0);
        }
        static void Clear(MeshSweep.Hit h)
        {
            Assert.IsTrue(h.converged&&!h.hit);
            Assert.AreEqual(1f,h.time);
        }

        [Test] public void ThinSheetCrossedBetweenTwoSeparatedSamples()
        {
            var sheet=Wall();var body=Box(.004f,.002f,.00015f);
            var start=Z*.33f;var end=-Z*.49f;
            Clear(body.Cast(start,I,start,I,sheet,O,I,O,I));
            Clear(body.Cast(end,I,end,I,sheet,O,I,O,I));
            var h=body.Cast(start,I,end,I,sheet,O,I,O,I);
            Contact(h);
            Assert.AreEqual((.33f-.00015f-Skin)/.82f,h.time,.000002f);
            Assert.Greater(h.normal.z,.995f);
            Assert.AreEqual(.5f*Skin,h.point.z,.000001f);
        }

        [Test] public void EdgeInteriorMeetsEdgeInteriorWithoutVertexContact()
        {
            // Both triangles slope away from the crossed edges. None of the
            // six vertices reaches the other triangle at the first hit.
            var a=new MeshSweep(new[]{-.04f*X,.04f*X,.02f*Z+.01f*Y},Ids);
            var b=new MeshSweep(new[]{-.03f*Y,.03f*Y,-.01f*Z+.01f*X},Ids);
            var h=a.Cast(.05f*Z,I,-.05f*Z,I,b,O,I,O,I);
            Contact(h);
            Assert.AreEqual(.5f-Skin/.10f,h.time,.00001f);
            Assert.Less((h.point-.5f*Skin*Z).magnitude,.000002f);
            Assert.Greater(h.normal.z,.995f);
        }

        [Test] public void RotationAloneHitsBetweenClearEndpointsAndSwapsRoles()
        {
            var arm=Box(.06f,.001f,.002f);var stop=Box(.001f,.001f,.004f);
            var from=Quaternion.AngleAxis(-75,Z);var to=Quaternion.AngleAxis(75,Z);
            var p=X*.04f;
            Clear(arm.Cast(O,from,O,from,stop,p,I,p,I));
            Clear(arm.Cast(O,to,O,to,stop,p,I,p,I));
            var h=arm.Cast(O,from,O,to,stop,p,I,p,I);
            var opposite=stop.Cast(p,I,p,I,arm,O,from,O,to);
            Contact(h);Contact(opposite);
            // Obstacle's near corner touches the rotating long edge.
            float angle=Atan2(.001f,.039f)+Asin((.001f+Skin)/Sqrt(.039f*.039f+.001f*.001f));
            Assert.AreEqual((75-angle*Rad2Deg)/150,h.time,.00002f);
            Assert.AreEqual(h.time,opposite.time,.00001f);
            Assert.Less(Vector3.Dot(h.normal,opposite.normal),-.99f);
            Clear(arm.Cast(O,from,O,to,stop,.07f*X,I,.07f*X,I));
        }

        [Test] public void SharedCarrierAndOppositeQuaternionSignsPreserveImpactTime()
        {
            var a=Box(.005f,.004f,.001f);var b=Wall();
            var turn=Quaternion.Euler(24,-52,16);
            var neg=new Quaternion(-turn.x,-turn.y,-turn.z,-turn.w);
            var p=new Vector3(.10f,.07f,-.17f);
            var q=new Vector3(-.04f,.23f,.05f);
            var n=turn*Z;
            var h=a.Cast(p+n*.08f,neg,q-n*.06f,turn,b,p,turn,q,neg);
            Contact(h);
            Assert.AreEqual((.08f-.001f-Skin)/.14f,h.time,.00001f);
            Assert.Greater(Vector3.Dot(n,h.normal),.99f);
            Assert.AreEqual(Skin*.5f,Vector3.Dot(h.point-Vector3.Lerp(p,q,h.time),n),.000002f);
            Clear(a.Cast(p+n*.0011f,turn,q+n*.0011f,turn,b,p,turn,q,turn));
        }

        [Test] public void PiercedFaceAndGrazingCoplanarOverlap()
        {
            var edge=new MeshSweep(new[]{-.01f*Z,.01f*Z,.15f*Y+.01f*Z},Ids);
            var b=Wall();
            var h=edge.Cast(O,I,O,I,b,O,I,O,I);
            Contact(h);Assert.AreEqual(0,h.time);Assert.Less(h.gap,1e-7f);
            var sheet=Wall();
            Contact(sheet.Cast(.30f*X,I,-.30f*X,I,b,O,I,O,I));
            Clear(sheet.Cast(.30f*X+.0001f*Z,I,-.30f*X+.0001f*Z,I,b,O,I,O,I));
        }

        [Test] public void ThroughHoleAndOffsetImpactUseSameSpoolMesh()
        {
            var part=new MeshWorkpiece();
            var spool=new MeshSweep(part.vertices,part.indices);
            var pin=Box(.003f,.002f,.005f);
            var p=.05f*Z;
            var clear=pin.Cast(p,I,-p,I,spool,O,I,O,I);
            Clear(clear);
            var r=.011f*X;
            var h=pin.Cast(p+r,I,-p+r,I,spool,O,I,O,I);
            Contact(h);
            Assert.AreEqual((.05f-.005f-MeshWorkpiece.HalfHeight-Skin)/.10f,h.time,.00002f);
            Assert.Greater(h.normal.z,.99f);
            Assert.Less(h.checks+clear.checks,part.indices.Length);
            TestContext.WriteLine($"spool apertures: pass={clear.checks}, hit={h.checks}, first={h.time:R}");
        }

        [Test] public void TwoComplexMeshesMeetOnFirstPass()
        {
            var part=new MeshWorkpiece();var bead=new MeshWorkpiece(true);
            var a=new MeshSweep(bead.vertices,bead.indices);
            var b=new MeshSweep(part.vertices,part.indices);
            var p=.009f*X+.08f*Z;
            var h=a.Cast(p,I,p-.16f*Z,I,b,O,I,O,I);
            Contact(h);
            Assert.AreEqual((.08f-MeshWorkpiece.BeadHalfHeight-MeshWorkpiece.HalfHeight-Skin)/.16f,h.time,.00002f);
            Assert.Less(h.checks,5120*5120/100);
            TestContext.WriteLine($"dual BVH 5120x5120: pairs={h.checks}, advances={h.iterations}, t={h.time:R}");
        }

        [Test] public void TwoRotatingMovingFacesCannotSkipTheSharedMidpoint()
        {
            // Both local origins are inside their triangles. Regardless of
            // orientation they must intersect by t=1/2 as their origins meet.
            var a=new MeshSweep(new[]{.02f*X,.014f*Y,-.02f*X-.014f*Y},Ids);
            var b=new MeshSweep(new[]{.022f*Y,.017f*Z,-.022f*Y-.017f*Z},Ids);
            for(int i=0;i<32;i++)
            {
                var p=.042f*Z+.013f*X;var q=.015f*Y-.041f*Z;
                var u=Quaternion.Euler(13*i,17*i,31*i);
                var v=Quaternion.AngleAxis(168,Y)*u;
                var w=Quaternion.Euler(-25*i,11*i,15*i);
                var x=Quaternion.AngleAxis(-161,X)*w;
                var h=a.Cast(p,u,-p,v,b,q,w,-q,x);
                var g=b.Cast(q,w,-q,x,a,p,u,-p,v);
                Contact(h);Contact(g);
                Assert.Less(h.time,.5f);
                Assert.AreEqual(h.time,g.time,.00002f);
            }
        }

        [Test] public void InvalidTrianglesAndMotionsAreRejected()
        {
            Assert.Throws<ArgumentException>(()=>new MeshSweep(new[]{O,X,X},Ids));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new MeshSweep(new[]{O,X,Y},new[]{0,1,3}));
            var a=Wall();
            Assert.Throws<ArgumentException>(()=>a.Cast(O,default,O,I,a,O,I,O,I));
            Assert.Throws<ArgumentException>(()=>a.Cast(O,I,O,I,a,O,I,O,I,float.NaN));
            Assert.Throws<ArgumentException>(()=>a.Cast(O,I,O,I,a,O,I,O,I,0f));
        }
    }
}
