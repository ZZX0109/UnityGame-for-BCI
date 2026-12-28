namespace Neuralife.Mobility
{
    // Metres. Sharing the preview defaults does not make a route observation
    // from the graph task a measurement of a physical chair.
    public static class ChairFootprint
    {
        public const float OrbitWidth=.68f, OrbitLength=1.10f, OrbitRear=.35f;
        public const float E50Width=.64f, E50Length=.966f, E50Rear=.30f;

        // Axis-aligned, centred crossing only. Contact counts as interference.
        public static float SideGap(float opening, float width) => (opening-width)*.5f;
    }
}
