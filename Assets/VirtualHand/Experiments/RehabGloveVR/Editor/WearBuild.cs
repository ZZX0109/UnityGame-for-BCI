using Neuralife.VirtualHand.RehabGlove;
namespace Neuralife.VirtualHand.GloveVR {
    public static class WearBuild {
        public static void Bake(){
            GloveLoom.Generate();
            GloveVrBuild.Desktop();
        }
    }
}