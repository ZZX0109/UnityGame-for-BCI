using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-105 (rework 4): a component the HOST ticks every frame from
    /// its own Update — the production call chain. Lab consumers (piano,
    /// keyboard labs) implement this so real authorized host frames drive
    /// them, never test-only invocations.
    /// </summary>
    public interface IHostFrameTick
    {
        /// <summary>Called once per host frame with the host clock.</summary>
        void HostTick(double hostTimeSeconds);
    }
}
