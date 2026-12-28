using System;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
using UnityEngine;

namespace Neuralife.G2.Tests
{
    public class HandSyncChecks
    {
        [Test] public void NamedChannels()
        {
            var m=Mechanism.Load();
            var p=new float[20];p[4]=1;p[7]=1;p[11]=.5f;p[3]=.5f;
            var names=HandSyncTrial.Channels.Reverse().ToArray();
            float[] Map()=>HandSyncTrial.Map(m,SeatedHandSide.Right,names,p.Reverse().ToArray());
            Assert.AreEqual(m.hi[4],Map()[4]);
            Assert.AreEqual(m.lo[5],Map()[5]);
            p[7]=.5f;Assert.AreEqual(0,Map()[5]);
            Assert.Throws<ArgumentException>(()=>HandSyncTrial.Map(m,SeatedHandSide.Left,names,p));
            p[7]=float.NaN;Assert.Throws<ArgumentException>(()=>Map());
            p[7]=.5f;names[0]=names[1];Assert.Throws<ArgumentException>(()=>Map());
        }
        [Test] public void NoFalseReadback()
        {
            var b=new R2GloveBench();
            IGloveDataSource src=b;
            b.Tick(0,"REST");b.Tick(.025,"CLOSE",bends:new[]{0f,1f,0f,0f,0f});
            Assert.False(src.TryReadFrame(SeatedHandSide.Left,.025,out _));
            Assert.False(src.TryReadFrame(SeatedHandSide.Right,.02,out _));
            Assert.True(src.TryReadFrame(SeatedHandSide.Right,.025,out var frame));
            Assert.AreEqual(GloveProvenance.Estimated,frame.Provenance);
            Assert.That(frame.Sane() && frame.Bend[1]>0 && frame.Bend[0]==0);
            b.Tick(.025,"CLOSE");Assert.False(src.TryReadFrame(SeatedHandSide.Right,.025,out _));
            b.Reset();Assert.AreEqual("bend",b.Tick(0,"CLOSE",bends:new float[4]).fault);
        }
    }
}
