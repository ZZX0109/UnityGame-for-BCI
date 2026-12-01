using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Intent
{
    /// <summary>
    /// H14-021 replay entry point: convenience factory over
    /// <see cref="IntentReplaySource"/> kept in its own file so downstream
    /// code may reference the replay adapter by its spec-named path.
    /// Deterministic, immutable over the fixture.
    /// </summary>
    public static class IntentReplay
    {
        /// <summary>
        /// Creates a replay source over an offline fixture. Modality label
        /// ("EEG" | "EMG" | "EEG+EMG") is bound at construction; the fixture
        /// itself is copied defensively — external mutation cannot affect
        /// replay determinism.
        /// </summary>
        public static IntentReplaySource FromFixture(IReadOnlyList<IntentPacket> fixture, IntentModality modality,
            IReadOnlyList<int> declaredClasses)
        {
            return new IntentReplaySource(fixture, modality, declaredClasses);
        }
    }
}
