// Rehab glove module: the device seam. A real glove SDK (ZRH300 or
// otherwise) implements this interface behind its own adapter; the
// whole downstream pipeline (filter, calibration, mapping, records)
// only ever sees GloveFrames. Until a vendor SDK lands, the only
// implementation is SimulatedGloveSource, whose frames are labelled
// PRESET — a real device implementation would label them MEASURED.
// Whether ZRH300 exposes continuous angles, trigger gestures and
// external control is unconfirmed; this seam makes no assumption
// beyond "poll a frame of five bend values per hand".
using System;

namespace Neuralife.VirtualHand.RehabGlove
{
    public interface IGloveDataSource
    {
        string Name { get; }
        bool IsConnected { get; }
        /// <summary>Provenance this source stamps on its frames
        /// (Preset for the simulated source, Measured for a device).</summary>
        GloveProvenance Provenance { get; }
        void Connect();
        void Disconnect();
        /// <summary>Polls the latest frame for one hand. Returns false
        /// when disconnected or when no new data is available.</summary>
        bool TryReadFrame(SeatedHandSide hand, double timeS,
            out GloveFrame frame);
    }
}
