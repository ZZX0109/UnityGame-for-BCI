using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public sealed class MeshWorkpieceTests
    {
        readonly MeshWorkpiece body=new MeshWorkpiece();
        readonly SurfaceHit[] hits=new SurfaceHit[4];
        static readonly Vector3 X=Vector3.right,Z=Vector3.forward;

        [Test] public void MeshHasOneThroughHoleAndOutwardWinding()
        {
            var edges=new HashSet<(int,int)>();
            var points=body.vertices;
            int inner=0,outer=0;
            for(int i=0;i<body.indices.Length;i+=3)
            {
                int a=body.indices[i],b=body.indices[i+1],c=body.indices[i+2];
                if(!edges.Add((a,b))||!edges.Add((b,c))||!edges.Add((c,a)))
                    Assert.Fail("Nonmanifold or inconsistent winding");
                var n=Vector3.Cross(points[b]-points[a],points[c]-points[a]);
                if(n.sqrMagnitude<1e-18f)Assert.Fail("Degenerate face");
                var mean=(points[a]+points[b]+points[c])/3;
                if(Math.Abs(mean.z)<.011f)
                {
                    mean.z=0;
                    float radial=Vector3.Dot(n,mean);
                    if(mean.magnitude<.008f){inner++;if(radial>=0)Assert.Fail("Inward bore normal");}
                    else {outer++;if(radial<=0)Assert.Fail("Inward waist normal");}
                }
            }
            foreach(var e in edges)if(!edges.Contains((e.Item2,e.Item1)))Assert.Fail("Open edge");
            Assert.Greater(inner,0);Assert.Greater(outer,0);
            Assert.AreEqual(0,points.Length-edges.Count/2+body.indices.Length/3);
            Assert.Greater(body.volume,0);
        }

        [Test] public void TetrahedraMatchIndependentPolygonSliceQuadrature()
        {
            // Each profile segment is a frustum with regular polygon sections.
            // Three-node Gauss integration is exact through degree 5, including
            // fourth moments of the section radius and its quadratic z offset.
            const int sectors=64;
            double angle=2*Math.PI/sectors,volume=0,axial=0,transverse=0;
            for(int k=0;k<body.vertices.Length;k+=sectors)
            {
                var a=body.vertices[k];var b=body.vertices[(k+sectors)%body.vertices.Length];
                for(int j=-1;j<=1;j++)
                {
                    double t=.5*(1+j*Math.Sqrt(.6));
                    double r=a.x*(1-t)+b.x*t,z=a.z*(1-t)+b.z*t;
                    double dv=.5*sectors*Math.Sin(angle)*r*r*((double)b.z-a.z)*(j==0?8:5)/18;
                    double polar=dv*r*r*(2+Math.Cos(angle))/6;
                    volume+=dv;axial+=polar;transverse+=polar*.5+dv*z*z;
                }
            }
            Assert.AreEqual(volume,body.volume,1e-11);
            Assert.AreEqual(transverse/volume,body.inertia.x,1e-10);
            Assert.AreEqual(body.inertia.x,body.inertia.y,1e-10);
            Assert.AreEqual(axial/volume,body.inertia.z,1e-10);
        }

        [Test] public void EndAndSideRestOnSeparatedContactsWithSignedGaps()
        {
            var p=.0158f*Z;
            int n=body.Plane(p,Quaternion.identity,Vector3.zero,3*Z,0,hits);
            Assert.AreEqual(4,n);
            Vector3 mean=Vector3.zero;
            for(int i=0;i<n;i++)
            {
                Assert.AreEqual(-.0002f,hits[i].gap,1e-7);
                Assert.AreEqual(-.0001f,hits[i].point.z,1e-7);
                Assert.AreEqual(1,hits[i].normal.z,1e-7);
                mean+=hits[i].point;
                for(int j=0;j<i;j++)Assert.Greater((hits[i].point-hits[j].point).magnitude,.025f);
            }
            Assert.Less(new Vector2(mean.x,mean.y).magnitude,1e-6f);
            Assert.AreEqual(0,body.Plane(.0222f*X,Quaternion.identity,Vector3.zero,X,.0001f,hits));
            n=body.Plane(.0222f*X,Quaternion.identity,Vector3.zero,X,.00025f,hits);
            Assert.GreaterOrEqual(n,2);
            Assert.AreEqual(.0002f,hits[0].gap,1e-7);
            Assert.Less(hits[0].point.z*hits[1].point.z,0);
        }

        [Test] public void ArbitraryPlaneMatchesEveryWorldVertexIncludingQuaternionSign()
        {
            var p=new Vector3(.093f,-.124f,.051f);
            var n=new Vector3(.4f,.73f,1).normalized;
            var axis=new Vector3(-.2f,.74f,1).normalized;
            var one=new SurfaceHit[1];
            for(int i=0;i<67;i++)
            {
                var a=axis*(float)Math.Sin(i*.052);
                var q=new Quaternion(a.x,a.y,a.z,(float)Math.Cos(i*.052));
                float lowest=float.PositiveInfinity;
                foreach(var v in body.vertices)lowest=Math.Min(lowest,Vector3.Dot(n,q*v));
                var plane=p+n*(lowest+.00016f);
                Assert.Greater(body.Plane(p,q,plane,n,0,hits),0);
                Assert.AreEqual(-.00016f,hits[0].gap,1e-7);
                Assert.AreEqual(hits[0].gap*.5f,Vector3.Dot(n,hits[0].point-plane),1e-7);
                Assert.AreEqual(1,body.Plane(p,new Quaternion(-q.x,-q.y,-q.z,-q.w),plane,n,0,one));
                Assert.Less((hits[0].point-one[0].point).magnitude,1e-7f);
                Assert.AreEqual(0,body.Plane(p,q,plane-n*.0002f,n,0,hits));
            }
        }

        [Test] public void InvalidPlaneInputsCannotGenerateContacts()
        {
            Assert.Throws<ArgumentException>(()=>body.Plane(X,Quaternion.identity,X,Vector3.zero,0,hits));
            Assert.Throws<ArgumentException>(()=>body.Plane(X,default,X,Z,0,hits));
            Assert.Throws<ArgumentException>(()=>body.Plane(X,Quaternion.identity,X,Z,float.NaN,hits));
            Assert.Throws<ArgumentException>(()=>body.Plane(float.NaN*X,Quaternion.identity,X,Z,0,hits));
        }
    }
}
