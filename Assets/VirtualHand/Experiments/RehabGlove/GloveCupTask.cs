// Rehab glove module r14: the cup-hold task engine (module 4, item 3
// — 抓握水杯, engine layer). GloveCupTask asks the player to hold a
// cup-like grasp: the hand's mean bend must stay inside a target band
// [graspBend, squeezeBend] for holdSeconds. Above the band = squeezing
// too hard (the cup deforms / spills); below = the cup slips. A
// momentary excursion is tolerated up to lapseSeconds (grip
// readjustment), but exceeding it resets the hold — the cup "was put
// down".
//
// Pure state machine on the r8 base (which gained a lapse grace in
// r14), lane-neutral, EditMode-drivable. Descriptive software scoring
// only; no patient data, no clinical claim.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed class GloveCupTask : GloveTaskBase
    {
        bool released = true;
        readonly float _graspBend;
        readonly float _squeezeBend;
        readonly float _lapseSeconds;

        /// <param name="reps">Number of cup-hold units.</param>
        /// <param name="graspBend">Mean bend at/above this grips the cup.</param>
        /// <param name="squeezeBend">Mean bend above this over-squeezes.</param>
        /// <param name="lapseSeconds">Grip-readjustment grace before
        /// the hold resets.</param>
        public GloveCupTask(SeatedHandSide hand, int reps = 3,
            float graspBend = 0.45f, float squeezeBend = 0.85f,
            double holdSeconds = 2.0, float lapseSeconds = 0.3f)
            : base(hand, holdSeconds, reps)
        {
            if (reps <= 0) throw new ArgumentException("reps must be > 0");
            if (graspBend >= squeezeBend)
                throw new ArgumentException(
                    "graspBend must be below squeezeBend");
            if (lapseSeconds < 0f)
                throw new ArgumentException("lapseSeconds must be >= 0");
            _graspBend = graspBend;
            _squeezeBend = squeezeBend;
            _lapseSeconds = lapseSeconds;
        }

        public int RepsCompleted => UnitsCompleted;

        protected override float LapseSeconds => _lapseSeconds;

        /// <summary>In-band: gripping without over-squeezing. Mean bend
        /// above the band = over-squeeze (spill); below = slip.</summary>
        protected override bool InTargetZone(GloveFrame frame)
        {
            var mean = MeanBend(frame);
            if(mean < .35f) released = true;
            return released && mean >= _graspBend && mean <= _squeezeBend;
        }

        protected override void OnUnitCompleted()
        {
            released=false;
            // one held cup per unit; nothing extra to book
        }
    }
}
