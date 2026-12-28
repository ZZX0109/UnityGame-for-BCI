using UnityEngine;
using NUnit.Framework;

namespace Neuralife.G2.Tests
{
    public class AdaptiveSafetyTests
    {
        [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)]
        public void FastRigidHandleClearsOpeningButCannotTunnelThroughRim(int profile)
        {
            SolidFrame Fire(float x)=>MeshGate.Launch(profile,.042f,new Vector3(x,0,.1f),Vector3.up*12,
                Quaternion.identity,Vector3.up*30,.025f);
            var miss=Fire(0);var hit=Fire(.093f);
            TestContext.WriteLine($"gate: {profile} {hit.impactFraction:F6} y={hit.item.p.y:F5} v={hit.v.y:F3} pairs={hit.meshPairs} impacts={hit.meshImpacts} stops={hit.conservativeStops}");
            Assert.False(miss.wall);Assert.AreEqual(0,miss.conservativeStops);
            Assert.AreEqual(.3f,miss.item.p.y,1e-5f);
            Assert.True(hit.wall);
            Assert.AreEqual((MeshGate.Front-.052f)/.30f,hit.impactFraction,.001f);
            Assert.Less(hit.item.p.y,MeshGate.Front);
            Assert.Less(hit.firstNormal.y,-.99f);
            Assert.Less(hit.gateImpulse.y,0);
            Assert.Less((.024f*(hit.v-Vector3.up*12)-hit.gateImpulse).magnitude,.00001f);
        }
        [Test] public void RejectInvalidWristAndIncompatibleGeometry()
        {
            var s=AdaptiveGrip.Config(0,.045f,Vector3.zero);
            s.attitude=default;Assert.False(DexterityWorld.Legal(s));
            s.attitude=new Quaternion(0,float.NaN,0,1);Assert.False(DexterityWorld.Legal(s));
            s.attitude=Quaternion.identity;s.profile=5;Assert.False(DexterityWorld.Legal(s));
            Assert.Throws<System.ArgumentException>(()=>AdaptiveGrip.Config(1,.063f,Vector3.zero));
        }
    }
}
