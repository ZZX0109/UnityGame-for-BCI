using NUnit.Framework;
using UnityEngine;
using static UnityEngine.Mathf;
namespace Neuralife.G2.Tests
{
    public class SolidGeometryTests
    {
        readonly SurfaceHit[] hits=new SurfaceHit[4];
        static readonly Vector3 X=Vector3.right,Y=Vector3.up,Z=Vector3.forward;
        static Quaternion Turn(Vector3 axis,float angle)
        {
            var u=axis.normalized*Sin(angle*.5f);
            return new Quaternion(u.x,u.y,u.z,Cos(angle*.5f));
        }
        static SolidPose Body(SolidShape kind,Vector3 center,Vector3 size)=>new SolidPose{
            shape=kind,p=center,half=size,q=Quaternion.identity};
        static SolidPose Ball(Vector3 p)=>Body(SolidShape.Ball,p,.006f*Vector3.one);
        static SolidPose Table()=>Body(SolidShape.Box,-.01f*Z,new Vector3(.4f,.3f,.01f));

        [Test] public void ExactSphereOrientedBoxCornerAndReverseOrder()
        {
            var box=Body(SolidShape.Box,new Vector3(.11f,.036f,.152f),new Vector3(.019f,.018f,.013f));
            box.q=Turn(new Vector3(1,3,-2),.77f);
            var dir=box.q*new Vector3(.6f,0,.8f);
            var corner=box.p+box.q*new Vector3(.019f,0,.013f);
            var pad=Ball(corner+.005f*dir);
            Assert.AreEqual(1,SolidGeometry.Contacts(pad,box,0,hits));
            var first=hits[0];
            Assert.AreEqual(-.001f,first.gap,1e-7);
            Assert.Less((first.point-corner+.0005f*dir).magnitude,1e-7f);
            Assert.Greater(Vector3.Dot(first.normal,dir),.99999f);
            Assert.AreEqual(1,SolidGeometry.Contacts(box,pad,0,hits));
            Assert.Less((first.point-hits[0].point).magnitude,1e-7f);
            Assert.Less((first.normal+hits[0].normal).magnitude,1e-7f);
        }

        [Test] public void DrumRimAndEmbeddedPadHaveSignedDepth()
        {
            var drum=Body(SolidShape.Drum,Vector3.zero,new Vector3(.019f,.05f,.019f));
            var pad=Ball(new Vector3(.022f,.054f,0));
            Assert.AreEqual(1,SolidGeometry.Contacts(pad,drum,0,hits));
            Assert.AreEqual(-.001f,hits[0].gap,1e-7);
            Assert.Greater(Vector3.Dot(hits[0].normal,new Vector3(.6f,.8f,0)),.99999f);
            pad.p=Vector3.zero;
            Assert.AreEqual(1,SolidGeometry.Contacts(drum,pad,0,hits));
            Assert.AreEqual(-.025f,hits[0].gap,1e-7);
            Assert.AreEqual(1,hits[0].normal.magnitude,1e-6);
            pad.p=.05025f*Y;
            Assert.AreEqual(1,SolidGeometry.Contacts(pad,drum,0,hits));
            Assert.AreEqual(-.00575f,hits[0].gap,1e-7);
            Assert.Greater(hits[0].normal.y,.99999f);
        }

        [Test] public void SideRollUsesTwoContactsAndHasNoPolygonRipple()
        {
            var drum=Body(SolidShape.Drum,.019f*Z,new Vector3(.019f,.05f,.019f));
            for(int i=0;i<93;i++)
            {
                drum.q=Turn(Y,i*.11f);
                Assert.AreEqual(2,SolidGeometry.Contacts(drum,Table(),0,hits));
                Assert.AreEqual(.10f,(hits[0].point-hits[1].point).magnitude,1e-6);
                for(int k=0;k<2;k++)
                {
                    Assert.AreEqual(0,hits[k].gap,1e-7);
                    Assert.AreEqual(0,hits[k].point.z,1e-7);
                    Assert.Greater(hits[k].normal.z,.99999f);
                }
            }
            drum.p+=Z*.0002f;
            Assert.AreEqual(0,SolidGeometry.Contacts(drum,Table(),0,hits));
            Assert.AreEqual(2,SolidGeometry.Contacts(drum,Table(),.00025f,hits));
            Assert.AreEqual(.0002f,hits[0].gap,1e-7);
        }

        [Test] public void DrumCapAndOverhangingBoxProduceBoundedManifolds()
        {
            var drum=Body(SolidShape.Drum,.05f*Z,new Vector3(.019f,.05f,.019f));
            drum.q=Turn(X,PI*.5f);
            Assert.AreEqual(4,SolidGeometry.Contacts(drum,Table(),0,hits));
            foreach(var h in hits)Assert.AreEqual(.019f,h.point.magnitude,1e-6);
            var box=Body(SolidShape.Box,.01f*Z+.4f*X,.01f*Vector3.one);
            box.q=Turn(Z,.27f);
            Assert.AreEqual(4,SolidGeometry.Contacts(box,Table(),0,hits));
            foreach(var h in hits)
            {
                Assert.LessOrEqual(h.point.x,.400001f);
                Assert.AreEqual(0,h.point.z,1e-7);
                Assert.Greater(h.normal.z,.99999f);
            }
            Assert.AreEqual(1,SolidGeometry.Contacts(box,Table(),0,new SurfaceHit[1]));
            Assert.AreEqual(0,SolidGeometry.Contacts(box,Table(),0,System.Array.Empty<SurfaceHit>()));
        }

        [Test] public void SkewEdgesRequireCrossAxisTest()
        {
            var n=(X+Z).normalized;
            var a=Body(SolidShape.Box,.009f*n,new Vector3(.05f,.003f,.003f));
            var b=Body(SolidShape.Box,Vector3.zero,a.half);
            a.q=Turn(Y,.25f*PI)*Turn(X,.25f*PI);b.q=Turn(Z,.5f*PI);
            Assert.AreEqual(0,SolidGeometry.Contacts(a,b,0,hits));
            a.p=.008f*n;
            Assert.AreEqual(1,SolidGeometry.Contacts(a,b,0,hits));
            Assert.AreEqual(.008f-.006f*Sqrt(2),hits[0].gap,1e-7);
            Assert.Greater(Vector3.Dot(n,hits[0].normal),.99999f);
            Assert.Less((hits[0].point-.004f*n).magnitude,1e-6f);
        }

        // Fixed reduced cases from a seeded search over arbitrary simultaneous rotations.
        [Test] public void DeepOverlapCannotUseAnInfinitePlaneShortcut()
        {
            var a=Body(SolidShape.Box,new Vector3(-.00550357f,.02160659f,-.02112299f),
                       new Vector3(.02366176f,.00810577f,.00606614f));
            a.q=new Quaternion(.55690700f,.24027780f,-.03837493f,-.79413384f).normalized;
            var b=Body(SolidShape.Box,new Vector3(-.00726838f,.02235414f,-.02820245f),
                       new Vector3(.00633933f,.02076074f,.01959066f));
            b.q=new Quaternion(-.08495273f,-.63163739f,.76246691f,-.11163070f).normalized;
            Assert.Greater(SolidGeometry.Contacts(a,b,0,hits),0);
            var first=hits[0];
            Assert.AreEqual(-.02603233f,first.gap,1e-6);
            Assert.Greater(SolidGeometry.Contacts(b,a,0,hits),0);
            Assert.AreEqual(first.gap,hits[0].gap,1e-6);
            Assert.Less(Vector3.Dot(first.normal,hits[0].normal),-.99999f);
        }

        [Test] public void TiltedRimIntersectsEvenWhenDeepestGeneratorMissesTheLedge()
        {
            var a=Body(SolidShape.Drum,new Vector3(.02147139f,-.01408280f,-.01483280f),
                       new Vector3(.02110956f,.01801854f,.02110956f));
            a.q=new Quaternion(.11392715f,.28375101f,-.87731606f,.36989525f).normalized;
            var b=Body(SolidShape.Box,new Vector3(-.02789090f,-.00805256f,-.01251350f),
                       new Vector3(.02019617f,.02135837f,.01546919f));
            b.q=new Quaternion(-.52871549f,-.36247328f,.76472813f,.06529808f).normalized;
            Assert.Greater(SolidGeometry.Contacts(a,b,0,hits),0);
            Assert.Less(hits[0].gap,-.001f);
            a.p+=hits[0].normal*.003f;
            Assert.AreEqual(0,SolidGeometry.Contacts(a,b,0,hits));
        }

        [Test] public void TransformedWallUsesWorldNormalsAndDeepestContactFirst()
        {
            var q=Turn(new Vector3(1,3,-2),1.3f);
            var wall=Table();wall.p=q*wall.p;wall.q=q;
            var a=Body(SolidShape.Box,q*(.009f*Z),.01f*Vector3.one);
            a.q=q*Turn(Y,.04f);
            Assert.AreEqual(4,SolidGeometry.Contacts(a,wall,0,hits));
            foreach(var hit in hits)
            {
                Assert.Greater(Vector3.Dot(hit.normal,q*Z),.99999f);
                Assert.LessOrEqual(hits[0].gap,hit.gap+1e-7f);
            }
            Assert.AreEqual(.009f-.010f*(Cos(.04f)+Sin(.04f)),hits[0].gap,1e-7);
        }
    }
}
