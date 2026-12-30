using System;
using System.Linq;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
public class Arm7HandSampleTests
{
    [Serializable] sealed class Row
    {
        public int side=0,provenance=0;
        public string sourceId="";
        public double timestampS=0;
        public float[] finalHandControls20=null;
    }
    static Row[] ReadDemo()=>Arm7HandSample.JsonLines().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
        .Select(line=>JsonUtility.FromJson<Row>(line)).ToArray();

    [Test] public void SynchronizedSyntheticPairs()
    {
        var rows=ReadDemo();
        Assert.AreEqual(530,rows.Length);
        for(int i=0;i<rows.Length;i++)
        {
            var row=rows[i];
            Assert.AreEqual(i%2+1,row.side);
            Assert.AreEqual(2,row.provenance);
            StringAssert.EndsWith(".Synthetic",row.sourceId);
            Assert.AreEqual((double)(i/2)/24,row.timestampS,1e-6);
            Assert.AreEqual(20,row.finalHandControls20.Length);
            Assert.IsTrue(row.finalHandControls20.All(x=>x>=0&&x<=1));
        }
    }
    [Test] public void FiveIndependentBendsAndRelease()
    {
        var rows=ReadDemo();
        for(int i=0;i<2;i++)
        {
            for(int n=1;n<=5;n++)
            {
                var q=rows[n*48+i].finalHandControls20;
                for(int j=0;j<5;j++)Assert.AreEqual(j==n%5,q[4*j]>.5f);
            }
            CollectionAssert.AreEqual(rows[i].finalHandControls20,rows[528+i].finalHandControls20);
        }
    }
}
