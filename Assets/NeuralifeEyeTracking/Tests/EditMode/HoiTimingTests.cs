using NUnit.Framework;
namespace Neuralife.EyeTracking
{
    public class HoiTimingTests
    {
        [Test] public void NoInferredHoldTimeAndNoAssistedDoubleCount()
        {
            var m=new HandEyeMetrics(1);
            m.Observe(1,true,"601");
            m.Observe(1.12,true,"601");
            Assert.True(m.FirstSourceEvent("601","first_touch",5));
            Assert.False(m.FirstSourceEvent("601","first_touch",6));
            Assert.True(m.FirstSourceEvent("601","task_hold",6));
            Assert.Zero(m.Grabs);
            Assert.AreEqual(1,m.Assisted);
            StringAssert.Contains("clock_uncalibrated",m.Constraint("601","Left",double.NaN,false));
            Assert.AreEqual(1,m.Grabs);
            Assert.Zero(m.Eligible);
            Assert.True(m.FirstSourceEvent("601","lifted",7));
            Assert.True(m.FirstSourceEvent("601","release",8));
        }
    }
}
