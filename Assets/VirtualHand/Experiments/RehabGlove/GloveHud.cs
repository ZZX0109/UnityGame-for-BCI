// Rehab glove module r2: on-screen monitoring (P0 module 1). Shows
// per-hand connection state, the provenance lane of the displayed
// data, the simulated-device mode and five finger bend bars. The HUD
// is read-only: it renders runtime state, it never drives the
// pipeline. IMGUI keeps it scene-free — drop it on any GameObject
// beside a GloveRehabRuntime.
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    [DefaultExecutionOrder(20)] // after the runtime's tick
    public sealed class GloveHud : MonoBehaviour
    {
        public GloveRehabRuntime runtime;
        public bool showBars = true;

        const int BoxW = 250;
        const int BoxH = 230;
        const int BarH = 20;

        void OnGUI()
        {
            if (runtime == null) return;
            DrawHand(SeatedHandSide.Left, new Rect(10, 10, BoxW, BoxH));
            DrawHand(SeatedHandSide.Right,
                new Rect(10, 10 + BoxH + 10, BoxW, BoxH));
            var y = 10 + 2 * (BoxH + 10);
            GUI.Label(new Rect(10, y, BoxW, 22),
                runtime.MirrorEnabled
                    ? "mirror: " + runtime.MirrorHealthyHand + " -> " +
                      GloveMirror.Other(runtime.MirrorHealthyHand) +
                      " (ESTIMATED)"
                    : "mirror: off");
        }

        void DrawHand(SeatedHandSide hand, Rect box)
        {
            var connected = hand == SeatedHandSide.Left
                ? runtime.LeftConnected
                : runtime.RightConnected;
            GUI.color = connected ? Color.white : new Color(1f, .4f, .4f);
            GUI.Box(box, string.Empty);
            GUI.color = Color.white;

            var title = hand + (connected
                ? "  [connected]"
                : "  [DISCONNECTED — pose held]");
            GUI.Label(new Rect(box.x + 8, box.y + 8, box.width - 16, 20),
                title);
            var lane = runtime.GetLastProvenance(hand);
            var mode = runtime.DataSource is SimulatedGloveSource sim
                ? " / " + sim.CurrentMode
                : string.Empty;
            GUI.Label(new Rect(box.x + 8, box.y + 28, box.width - 16, 20),
                "lane: " + lane + mode + "  cal: " +
                (runtime.IsCalibrated ? "yes" : "no"));

            if (!showBars) return;
            if (!runtime.TryGetBends(hand, out var bends))
            {
                GUI.Label(new Rect(box.x + 8, box.y + 52, box.width - 16, 20),
                    "no frame yet");
                return;
            }
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                var r = new Rect(box.x + 8,
                    box.y + 52 + f * (BarH + 4), box.width - 16, BarH);
                GUI.Label(new Rect(r.x, r.y - 1, 46, BarH),
                    GloveFingers.Names[f]);
                var track = new Rect(r.x + 48, r.y + 3, r.width - 48,
                    BarH - 8);
                GUI.Box(track, string.Empty);
                var fill = new Rect(track.x, track.y,
                    track.width * Mathf.Clamp01(bends[f]), track.height);
                GUI.Box(fill, string.Empty);
            }
        }
    }
}
