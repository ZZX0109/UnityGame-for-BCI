using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
namespace Neuralife.R6.Tests
{
    public class SessionTests
    {
        [UnityTest] public IEnumerator StopsLatchAcrossUpdatesAndResetCreatesNewState()
        {
            for(int pass=0;pass<2;pass++)
            {
                var go=new GameObject("R6 play test");
                var lab=go.AddComponent<R6Lab>();
                yield return null;
                for(int i=0;i<6;i++)
                {
                    lab.ResetLab(i);
                    lab.Advance();
                    Assert.IsFalse(lab.Stopped);
                    lab.Halt();
                    yield return null;
                    lab.Advance();
                    Assert.IsTrue(lab.Stopped);
                }
                Object.Destroy(go);
                yield return null;
                Assert.IsTrue(go==null);
            }
        }
    }
}
