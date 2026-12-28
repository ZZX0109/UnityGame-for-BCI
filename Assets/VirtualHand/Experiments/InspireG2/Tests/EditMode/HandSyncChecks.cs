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
        [Test] public void OrderedAndReversedChannelsProduceIndependentSimulationFrames()
        {
            var model = Mechanism.Load();
            var channels = HandSyncTrial.Channels;
            var reverse = channels.Reverse().ToArray();
            var input = new float[20];
            var reversed = new float[20];
            var side = SeatedHandSide.Right;
            var random = new System.Random(1228);
            var captured = HandSyncTrial.Map(model, side, channels, input);
            var prior = (float[])captured.Clone();
            var trace = new float[4096 * 13];
            long ticks = 0;
            for (int frame = 0; frame < 4096; frame++)
            {
                for (int j = 0; j < 20; j++) input[j] = reversed[19-j] = (float)random.NextDouble();
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                var pose = HandSyncTrial.Map(model, side, channels, input);
                ticks += System.Diagnostics.Stopwatch.GetTimestamp() - begin;
                Array.Copy(pose, 0, trace, frame * 13, 13);
                if (frame % 64 == 0) CollectionAssert.AreEqual(pose, HandSyncTrial.Map(model, side, reverse, reversed));
            }
            CollectionAssert.AreEqual(prior, captured);
            var bytes = new byte[trace.Length * sizeof(float)];
            Buffer.BlockCopy(trace, 0, bytes, 0, bytes.Length);
            using var hash = System.Security.Cryptography.SHA256.Create();
            Debug.Log($"SyncMap frames=4096 ms={ticks * 1000d / System.Diagnostics.Stopwatch.Frequency:F3} hash={BitConverter.ToString(hash.ComputeHash(bytes))}");
        }

        [Test] public void DuplicateModelJointsCannotDriveTwoOutputs()
        {
            var model = Mechanism.Load();
            model.names[1] = model.names[0];
            Assert.Throws<ArgumentException>(() => HandSyncTrial.Map(model, SeatedHandSide.Right,
                HandSyncTrial.Channels, new float[20]));
        }

        [TestCase("right_index_MCP_joint")]
        [TestCase("left_index_mcp_joint")]
        [TestCase("right_index_mcp_extra_joint")]
        public void MalformedJointNamesAreRejected(string name)
        {
            var model = Mechanism.Load();
            model.names[4] = name;
            Assert.Throws<ArgumentException>(() => HandSyncTrial.Map(model, SeatedHandSide.Right,
                HandSyncTrial.Channels, new float[20]));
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
