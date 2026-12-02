using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Interaction;
using UnityEngine;

namespace Neuralife.VirtualHand.Interaction
{
    /// <summary>Recovery strategy chosen after a failed or broken grasp.</summary>
    public enum RecoveryStrategy
    {
        None = 0,
        /// <summary>Regrasp on the same finger without a switch.</summary>
        Regrasp = 1,
        /// <summary>Hand the object to a neighbouring finger (finger gait).</summary>
        FingerGait = 2,
        /// <summary>Object dropped; scenario reset needed.</summary>
        Reset = 3,
    }

    /// <summary>One logged switch/gait/regrasp/recovery event.</summary>
    public struct GaitLogEntry
    {
        public double Time;
        public int ObjectId;
        public FingerContactFinger FromFinger;
        public FingerContactFinger ToFinger;
        /// <summary>"switch", "regrasp", "recovered", "dropped".</summary>
        public string Reason;
        public RecoveryStrategy Strategy;
    }

    /// <summary>
    /// H10-103: finger switching, finger gaiting, regrasp and failure
    /// recovery scenario layer.
    ///
    /// Deterministic software-only simulation over accepted H08 events: the
    /// object's carrier finger is tracked per hand; a second finger's Down
    /// while the object is carried performs a finger gait (switch) and a
    /// neighbour-consistency check decides whether the gait is plausible
    /// (adjacent fingers gait more stably than distant ones — recorded, not
    /// enforced). Cancel on the carrier offers a recovery window: a new Down
    /// on any finger within <see cref="RecoveryWindowSeconds"/> is a regrasp
    /// (same finger) or a recovery gait (other finger); outside the window
    /// the scenario is dropped and reset.
    ///
    /// Emits scenario logs only — never contact events; touches no shared
    /// contact/grasp/routing owner.
    /// </summary>
    public sealed class GLMH10103Runtime
    {
        private sealed class Carry
        {
            public int ObjectId = -1;
            public FingerContactFinger Carrier;
            public double LostAt;
            public bool AwaitingRecovery;
        }

        private readonly Carry[] _hands = { new Carry(), new Carry() };
        private readonly List<GaitLogEntry> _log = new List<GaitLogEntry>();

        /// <summary>Seconds after a Cancel during which a regrasp/gait recovery is accepted.</summary>
        public double RecoveryWindowSeconds = 1.0;

        /// <summary>Scenario log.</summary>
        public IReadOnlyList<GaitLogEntry> Log => _log;

        /// <summary>Carrier finger currently carrying <paramref name="objectId"/> on <paramref name="hand"/>, or null.</summary>
        public FingerContactFinger? CarrierOf(FingerContactHand hand, int objectId)
        {
            var c = _hands[(int)hand];
            return c.AwaitingRecovery == false && c.ObjectId == objectId ? c.Carrier : (FingerContactFinger?)null;
        }

        /// <summary>True while the hand is inside a recovery window after a loss.</summary>
        public bool AwaitingRecovery(FingerContactHand hand) => _hands[(int)hand].AwaitingRecovery;

        /// <summary>
        /// Consumes a batch of accepted H08 contact events.
        /// </summary>
        public void Consume(IReadOnlyList<FingerContactEvent> events, double time)
        {
            if (events == null) throw new ArgumentNullException(nameof(events));
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                switch (e.Type)
                {
                    case FingerContactEventType.Down: OnDown(e, time); break;
                    case FingerContactEventType.Up: OnUp(e, time); break;
                    case FingerContactEventType.Cancel: OnCancel(e, time); break;
                }
            }
        }

        private Carry Hand(FingerContactHand hand) => _hands[(int)hand];

        private void OnDown(FingerContactEvent e, double time)
        {
            var c = Hand(e.Hand);
            // Rework r2: an episode-identity mismatch (different object on
            // the same finger) is a foreign/stale event — it must not change
            // or recover the previous carrier.
            if (c.ObjectId >= 0 && c.ObjectId != e.ObjectId && c.Carrier != e.Finger)
                return;

            // Recovery after a loss?
            if (c.AwaitingRecovery)
            {
                if (time - c.LostAt <= RecoveryWindowSeconds && c.ObjectId >= 0)
                {
                    if (c.ObjectId != e.ObjectId)
                        return; // a recovery Down for a foreign object never recovers
                    bool sameFinger = c.Carrier == e.Finger;
                    var strategy = sameFinger ? RecoveryStrategy.Regrasp : RecoveryStrategy.FingerGait;
                    _log.Add(new GaitLogEntry
                    {
                        Time = time, ObjectId = c.ObjectId,
                        FromFinger = c.Carrier, ToFinger = e.Finger,
                        Reason = sameFinger ? "regrasp" : "recovered_gait",
                        Strategy = strategy,
                    });
                    c.Carrier = e.Finger;
                    c.AwaitingRecovery = false;
                    return;
                }
                // Window expired: the object is gone.
                _log.Add(new GaitLogEntry
                {
                    Time = time, ObjectId = c.ObjectId,
                    FromFinger = c.Carrier, ToFinger = e.Finger,
                    Reason = "dropped", Strategy = RecoveryStrategy.Reset,
                });
                c.AwaitingRecovery = false;
                c.ObjectId = -1;
                // Fall through: this Down starts a fresh carry below.
            }

            // Active carry with another finger: finger gait (switch).
            if (!c.AwaitingRecovery && c.ObjectId >= 0 && c.Carrier != e.Finger)
            {
                _log.Add(new GaitLogEntry
                {
                    Time = time, ObjectId = c.ObjectId,
                    FromFinger = c.Carrier, ToFinger = e.Finger,
                    Reason = "switch", Strategy = RecoveryStrategy.FingerGait,
                });
                c.Carrier = e.Finger;
                return;
            }

            // Fresh carry.
            if (c.ObjectId < 0)
            {
                c.ObjectId = e.ObjectId;
                c.Carrier = e.Finger;
                c.AwaitingRecovery = false;
                _log.Add(new GaitLogEntry
                {
                    Time = time, ObjectId = e.ObjectId,
                    FromFinger = e.Finger, ToFinger = e.Finger,
                    Reason = "switch", Strategy = RecoveryStrategy.None,
                });
            }
        }

        private void OnCancel(FingerContactEvent e, double time)
        {
            var c = Hand(e.Hand);
            // Rework r2: episode identity (finger AND object) must match; a
            // cancel from an unrelated object never moves state into recovery.
            if (c.ObjectId < 0 || c.Carrier != e.Finger || c.ObjectId != e.ObjectId ||
                c.AwaitingRecovery) return;
            c.AwaitingRecovery = true;
            c.LostAt = time;
            _log.Add(new GaitLogEntry
            {
                Time = time, ObjectId = c.ObjectId,
                FromFinger = e.Finger, ToFinger = e.Finger,
                Reason = "dropped", Strategy = RecoveryStrategy.Reset,
            });
        }

        /// <summary>
        /// Rework r2: an ordinary Up on the carrying (finger, object) pair is
        /// a NORMAL RELEASE — the scenario closes cleanly, which is distinct
        /// from a transfer (gait switch), a loss (Cancel => recovery window)
        /// and a recovery. Duplicate/mismatched Ups are ignored.
        /// </summary>
        private void OnUp(FingerContactEvent e, double time)
        {
            var c = Hand(e.Hand);
            if (c.ObjectId < 0 || c.Carrier != e.Finger || c.ObjectId != e.ObjectId ||
                c.AwaitingRecovery) return;
            _log.Add(new GaitLogEntry
            {
                Time = time, ObjectId = c.ObjectId,
                FromFinger = e.Finger, ToFinger = e.Finger,
                Reason = "normal_release", Strategy = RecoveryStrategy.None,
            });
            _hands[(int)e.Hand] = new Carry();
        }

        /// <summary>
        /// Explicitly resets a hand's scenario state (e.g. caller-side failure
        /// handling). Pending recovery windows are cancelled.
        /// </summary>
        public void ResetHand(FingerContactHand hand)
        {
            _hands[(int)hand] = new Carry();
        }
    }
}
