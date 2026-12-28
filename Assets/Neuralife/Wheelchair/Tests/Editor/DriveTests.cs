using NUnit.Framework;
using UnityEngine;

namespace Neuralife.Wheelchair.Tests
{
    public class DriveTests
    {
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(-.01f)]
        [TestCase(0f)]
        public void InvalidTimeStepDisarmsMovingChair(float dt)
        {
            var drive = new DifferentialDrive(new WheelchairProfile());
            drive.Tick(Vector2.zero,true,0,true,false,.02f);
            drive.Tick(Vector2.one,true,0,false,false,.02f);
            Assert.Greater(drive.Speed,0);
            drive.Tick(Vector2.one,true,0,false,false,dt);
            Assert.IsFalse(drive.Authorized);
            Assert.AreEqual(0,drive.Speed);
            Assert.AreEqual(0,drive.Omega);
        }

        [TestCase(1f)]
        [TestCase(-1f)]
        public void TurnEndsOnExactArcForEitherTravelDirection(float sign)
        {
            var axle = new GameObject("Test axle");
            try
            {
                var guard = new ChairCollisionGuard();
                foreach (float resolution in new[]{.005f,.05f,.2f})
                {
                    axle.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                    Assert.AreEqual(1,guard.Move(axle.transform,sign*Mathf.PI/2,Mathf.PI/2,resolution));
                    float error = Vector3.Distance(axle.transform.position,sign*new Vector3(1,0,1));
                    Debug.Log($"Arc sweep {resolution} m error {error*1000} mm");
                    Assert.Less(error,1e-6f);
                }
                var end = axle.transform.position;
                Assert.AreEqual(0,guard.Move(axle.transform,.1f,0,0));
                Assert.AreEqual(end,axle.transform.position);
                Assert.IsNotEmpty(guard.Hit);
            }
            finally { Object.DestroyImmediate(axle); }
        }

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
        public void RepeatedStickIsValidOnlyWhileDeviceTimeIsFresh()
        {
            var drive = new DifferentialDrive(new WheelchairProfile());
            void Read(double now, double update, Vector2 axis, bool confirm=false)
            {
                bool valid = WheelchairIndoor.FreshUpdate(now,update,.2f,out var age);
                drive.Tick(axis,valid,age,confirm,false,.02f);
            }
            Read(0,0,Vector2.zero,true);
            for (int i=1;i<=25;i++) Read(i*.02,i*.02,Vector2.up);
            Assert.Greater(drive.Speed,.2f);
            Read(.71,.50,Vector2.up);
            Assert.IsFalse(drive.Authorized);
            Read(.72,.72,Vector2.up,true);
            Assert.IsFalse(drive.Authorized);
            Read(.73,.73,Vector2.zero,true);
            Assert.IsTrue(drive.Authorized);
            Read(.74,.75,Vector2.zero,true);
            Assert.IsFalse(drive.Authorized);
            Read(.75,double.NaN,Vector2.zero,true);
            Assert.IsFalse(drive.Authorized);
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
