using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Wheelchair.Tests
{
    public class DriveTests
    {
        [TestCase(.5f,0,.5f,.5f)]
        [TestCase(0,.5f,-.135f,.135f)]
        [TestCase(.4f,.5f,.265f,.535f)]
        [TestCase(-.2f,0,-.2f,-.2f)]
        public void WheelSigns(float v,float omega,float left,float right)
        {
            var pair = DifferentialDrive.Wheels(v,omega,.54f);
            Assert.AreEqual(left,pair.x,1e-6);
            Assert.AreEqual(right,pair.y,1e-6);
        }

        [Test]
        public void NeutralAndFreshConfirmationRequiredAfterLoss()
        {
            var d = new DifferentialDrive(new WheelchairProfile());
            void Tick(Vector2 stick,bool valid=true,bool confirm=false,double age=0)
                => d.Tick(stick,valid,age,confirm,false,.02f);
            Tick(Vector2.zero,true,true);
            Tick(Vector2.one*.05f);
            Assert.AreEqual(0,d.Speed);
            Tick(Vector2.up);
            Assert.Greater(d.Speed,0);
            Tick(Vector2.up,false);
            Assert.AreEqual(0,d.Speed);
            Tick(Vector2.up,true,true);
            Tick(Vector2.zero);
            Assert.IsFalse(d.Authorized);
            Tick(Vector2.zero,true,true);
            Assert.IsTrue(d.Authorized);
            Tick(Vector2.up,true,false,.21);
            Assert.IsFalse(d.Authorized);
        }
    }
}
