using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control;
using UnityEngine;

namespace Neuralife.VirtualHand.H15
{
    /// <summary>Assistance-mode ladder: strictly ordered, never silently reversed.</summary>
    public enum AssistanceMode
    {
        UserAutonomous = 0,
        OnDemandAssistance = 1,
        FullAssistance = 2,
    }

    /// <summary>Typed refusal codes for the H15-101 mode governor.</summary>
    public static class H15101Refusal
    {
        public const string ModeReversalRefused = "MODE_REVERSAL_REFUSED";
        public const string ModeChangeWhileStopped = "MODE_CHANGE_WHILE_STOPPED";
        public const string StoppedLatch = "STOPPED_LATCH";
        public const string LostTracking = "LOST_TRACKING";
        public const string StaleInput = "STALE_INPUT";
        public const string NonFiniteTime = "NON_FINITE_TIME";

        public static string Describe(string code)
        {
            switch (code)
            {
                case ModeReversalRefused: return "the assistance ladder never reverses silently - de-escalation goes through the explicit stop/veto authority";
                case ModeChangeWhileStopped: return "the governor is latched stopped - resume before changing modes";
                case StoppedLatch: return "the governor is latched stopped - no command is produced and no arbiter state advances";
                case LostTracking: return "the measurement channel is missing or non-finite - latched stop, no ghost events";
                case StaleInput: return "no fresh input within the lost-tracking timeout - latched stop";
                case NonFiniteTime: return "the step time must be a finite number of seconds";
                default: return "unspecified refusal";
            }
        }
    }

    /// <summary>Typed outcome of a mode-change request.</summary>
    public sealed class ModeChangeResult
    {
        public bool Accepted { get; }
        public string Refusal { get; }
        public AssistanceMode ModeBefore { get; }
        public AssistanceMode ModeAfter { get; }
        public double TimeSeconds { get; }

        public ModeChangeResult(bool accepted, string refusal, AssistanceMode before, AssistanceMode after, double timeSeconds)
        {
            Accepted = accepted;
            Refusal = refusal;
            ModeBefore = before;
            ModeAfter = after;
            TimeSeconds = timeSeconds;
        }
    }

    /// <summary>Typed outcome of one governed arbitration step.</summary>
    public sealed class AssistStepResult
    {
        /// <summary>True when the accepted arbiter produced a drivable command.</summary>
        public bool Produced { get; }
        /// <summary>Governor-level refusal (latch/lost-tracking/stale), or null.</summary>
        public string Refusal { get; }
        /// <summary>The underlying accepted-arbiter decision when the step was arbitrated; null on governor refusals.</summary>
        public SharedControlDecision Decision { get; }
        public AssistanceMode Mode { get; }
        public bool StopLatched { get; }
        public double TimeSeconds { get; }

        public AssistStepResult(bool produced, string refusal, SharedControlDecision decision,
            AssistanceMode mode, bool stopLatched, double timeSeconds)
        {
            Produced = produced;
            Refusal = refusal;
            Decision = decision;
            Mode = mode;
            StopLatched = stopLatched;
            TimeSeconds = timeSeconds;
        }
    }

    /// <summary>One immutable mode/stop journal line (the governor's own evidence, distinct from the command ledger).</summary>
    public sealed class GovernorEvent
    {
        public long Index { get; }
        public string Kind { get; }        // MODE_SET / STOP / VETO / RESUME / LOST_TRACKING
        public bool Accepted { get; }
        public string Refusal { get; }
        public AssistanceMode ModeBefore { get; }
        public AssistanceMode ModeAfter { get; }
        public double TimeSeconds { get; }
        /// <summary>For VETO: the arbiter ledger index the veto refers to (-1 otherwise).</summary>
        public long VetoedLedgerIndex { get; }

        public GovernorEvent(long index, string kind, bool accepted, string refusal,
            AssistanceMode before, AssistanceMode after, double timeSeconds, long vetoedLedgerIndex)
        {
            Index = index;
            Kind = kind;
            Accepted = accepted;
            Refusal = refusal;
            ModeBefore = before;
            ModeAfter = after;
            TimeSeconds = timeSeconds;
            VetoedLedgerIndex = vetoedLedgerIndex;
        }
    }

    /// <summary>
    /// GLM-H15-101: assistance-mode governor over the ACCEPTED
    /// <see cref="SharedControlArbiter"/> (GLM-H15-020). Three frozen rungs —
    /// user-autonomous / on-demand assistance / full assistance — plus the
    /// user's stop and veto authority:
    ///
    ///  1. LADDER NEVER REVERSES SILENTLY. SetMode accepts escalations and
    ///     same-rung sets; a de-escalation is a typed refusal
    ///     (MODE_REVERSAL_REFUSED). The ONLY way down is the explicit user
    ///     authority: RequestStop or Veto, which latch a stop and reset the
    ///     ladder to UserAutonomous. Resume clears the latch; the ladder then
    ///     starts from UserAutonomous again.
    ///  2. LOST-TRACKING STOP. A step whose measurement channel is missing or
    ///     non-finite, or whose time is staler than the configured timeout,
    ///     latches the stop WITHOUT calling the arbiter — no command, no
    ///     projector advance, no ledger entry, no ghost events. Only an
    ///     explicit Resume re-arms production.
    ///  3. PER-CHANNEL AUTHORITY RECOMPUTABLE. The governor adds no second
    ///     blend: every command is produced by the accepted arbiter's
    ///     Arbitrate (scalar API preserved bit-for-bit), so each joint's
    ///     effective authority and pre-command recompute EXACTLY from the
    ///     immutable ledger evidence (RecomputePerChannelAuthority /
    ///     RecomputePreCommand below).
    ///
    /// Mode-governed authority: UserAutonomous forces authority 0 (the
    /// additive shortcut then reproduces the user contribution exactly);
    /// OnDemandAssistance passes the caller's demanded authority; and
    /// FullAssistance forces 1. The measurement / intent / assistance /
    /// final-output separation is owned by the accepted arbiter and is never
    /// relabelled here.
    /// </summary>
    public sealed class GLMH15101Runtime
    {
        /// <summary>Default stale-input window (seconds) before the stop latches.</summary>
        public const double DefaultLostTrackingTimeoutSeconds = 1.0;

        private readonly SharedControlArbiter _arbiter;
        private readonly double _lostTrackingTimeoutSeconds;

        private AssistanceMode _mode = AssistanceMode.UserAutonomous;
        private bool _stopped;
        private double _lastStepTimeSeconds = double.NegativeInfinity;
        private bool _hasStepTime;
        private long _governorEventIndex;
        private long _lastVetoedLedgerIndex = -1;

        // explicit denominators: every requested event is counted exactly once
        private int _stepsRequested;
        private int _stepsArbitrated;
        private int _stepsRefusedByGovernor;
        private int _modeChangesRequested;
        private int _modeChangesAccepted;
        private int _modeChangesRefused;
        private int _stopRequests;
        private int _vetoes;
        private int _resumes;
        private int _lostTrackingLatches;

        private readonly List<GovernorEvent> _events = new List<GovernorEvent>();

        public GLMH15101Runtime(JointCommandLimits limits)
            : this(limits, DefaultLostTrackingTimeoutSeconds)
        {
        }

        public GLMH15101Runtime(JointCommandLimits limits, double lostTrackingTimeoutSeconds)
        {
            if (limits == null) throw new ArgumentNullException(nameof(limits));
            if (double.IsNaN(lostTrackingTimeoutSeconds) || double.IsInfinity(lostTrackingTimeoutSeconds) ||
                lostTrackingTimeoutSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(lostTrackingTimeoutSeconds),
                    "the lost-tracking timeout must be finite and positive");
            _arbiter = new SharedControlArbiter(limits);
            _lostTrackingTimeoutSeconds = lostTrackingTimeoutSeconds;
        }

        /// <summary>The accepted arbiter (its immutable command ledger and scalar API are untouched).</summary>
        public SharedControlArbiter Arbiter { get { return _arbiter; } }

        public AssistanceMode Mode { get { return _mode; } }
        public bool StopLatched { get { return _stopped; } }
        public long LastVetoedLedgerIndex { get { return _lastVetoedLedgerIndex; } }
        public IReadOnlyList<GovernorEvent> Events { get { return _events; } }

        // explicit denominators (requested = accepted + refused, per family)
        public int StepsRequested { get { return _stepsRequested; } }
        public int StepsArbitrated { get { return _stepsArbitrated; } }
        public int StepsRefusedByGovernor { get { return _stepsRefusedByGovernor; } }
        public int ModeChangesRequested { get { return _modeChangesRequested; } }
        public int ModeChangesAccepted { get { return _modeChangesAccepted; } }
        public int ModeChangesRefused { get { return _modeChangesRefused; } }
        public int StopRequests { get { return _stopRequests; } }
        public int Vetoes { get { return _vetoes; } }
        public int Resumes { get { return _resumes; } }
        public int LostTrackingLatches { get { return _lostTrackingLatches; } }

        /// <summary>
        /// Requests a ladder position. Escalation and same-rung sets are
        /// accepted; de-escalation is refused (the ladder never reverses
        /// silently) unless it travels through the explicit stop/veto
        /// authority. Refused while latched stopped.
        /// </summary>
        public ModeChangeResult SetMode(AssistanceMode requested, double timeSeconds)
        {
            _modeChangesRequested++;
            if (!IsFinite(timeSeconds))
            {
                _modeChangesRefused++;
                return new ModeChangeResult(false, H15101Refusal.NonFiniteTime, _mode, _mode, timeSeconds);
            }
            if (_stopped)
            {
                _modeChangesRefused++;
                return new ModeChangeResult(false, H15101Refusal.ModeChangeWhileStopped, _mode, _mode, timeSeconds);
            }
            if (requested < _mode)
            {
                _modeChangesRefused++;
                return new ModeChangeResult(false, H15101Refusal.ModeReversalRefused, _mode, _mode, timeSeconds);
            }
            var before = _mode;
            _mode = requested;
            _modeChangesAccepted++;
            return new ModeChangeResult(true, null, before, requested, timeSeconds);
        }

        /// <summary>
        /// Explicit user STOP: latches the production stop and resets the
        /// ladder to UserAutonomous. Idempotent while already stopped (still
        /// counted, still journaled).
        /// </summary>
        public ModeChangeResult RequestStop(double timeSeconds, out GovernorEvent journal)
        {
            _stopRequests++;
            var before = _mode;
            _stopped = true;
            _mode = AssistanceMode.UserAutonomous;
            journal = Journal("STOP", true, null, before, _mode, timeSeconds, -1);
            return new ModeChangeResult(true, null, before, _mode, timeSeconds);
        }

        /// <summary>
        /// Explicit user VETO of the most recent command: latches the stop,
        /// resets the ladder and records WHICH arbiter ledger entry the veto
        /// refers to (<paramref name="vetoedLedgerIndex"/>; pass the last
        /// ledger index, or -1 when nothing was produced yet).
        /// </summary>
        public ModeChangeResult Veto(long vetoedLedgerIndex, double timeSeconds, out GovernorEvent journal)
        {
            _vetoes++;
            _lastVetoedLedgerIndex = vetoedLedgerIndex;
            var before = _mode;
            _stopped = true;
            _mode = AssistanceMode.UserAutonomous;
            journal = Journal("VETO", true, null, before, _mode, timeSeconds, vetoedLedgerIndex);
            return new ModeChangeResult(true, null, before, _mode, timeSeconds);
        }

        /// <summary>
        /// Explicit user re-confirmation after a stop. Clears the latch; the
        /// ladder resumes from UserAutonomous. Counted and journaled whether
        /// or not a latch was set (idempotent).
        /// </summary>
        public ModeChangeResult Resume(double timeSeconds, out GovernorEvent journal)
        {
            _resumes++;
            var before = _mode;
            _stopped = false;
            journal = Journal("RESUME", true, null, before, _mode, timeSeconds, -1);
            return new ModeChangeResult(true, null, before, _mode, timeSeconds);
        }

        /// <summary>
        /// One governed control step. When the governor holds a stop latch,
        /// or tracking is lost (missing/non-finite measurement, staler than
        /// the timeout) the step is refused BEFORE the arbiter is touched:
        /// no command, no ledger entry, no ghost events. Otherwise the step
        /// is delegated to the accepted <see cref="SharedControlArbiter.Arbitrate"/>
        /// with the mode-governed authority (0 / demanded / 1).
        /// </summary>
        public AssistStepResult Step(float[] measurement, float[] intent, float[] assistance,
            float authority01, float intentConfidence, float dt, double timeSeconds)
        {
            _stepsRequested++;

            if (!IsFinite(timeSeconds))
            {
                _stepsRefusedByGovernor++;
                return GovernorRefuse(H15101Refusal.NonFiniteTime, timeSeconds);
            }

            // stale-input stop: no fresh input within the window
            if (_hasStepTime && timeSeconds - _lastStepTimeSeconds > _lostTrackingTimeoutSeconds)
            {
                LatchLostTracking(timeSeconds);
            }
            _lastStepTimeSeconds = timeSeconds;
            _hasStepTime = true;

            if (_stopped)
            {
                _stepsRefusedByGovernor++;
                return GovernorRefuse(H15101Refusal.StoppedLatch, timeSeconds);
            }

            // lost-tracking stop: the measurement channel is the truth anchor;
            // without it (or with corrupted samples) nothing may be produced
            if (measurement == null || !IsFinite(measurement))
            {
                _stepsRefusedByGovernor++;
                LatchLostTracking(timeSeconds);
                return GovernorRefuse(H15101Refusal.LostTracking, timeSeconds);
            }

            float governedAuthority;
            switch (_mode)
            {
                case AssistanceMode.UserAutonomous:
                    governedAuthority = 0f;
                    break;
                case AssistanceMode.FullAssistance:
                    governedAuthority = 1f;
                    break;
                default: // OnDemandAssistance: the caller's demanded authority
                    governedAuthority = authority01;
                    break;
            }

            var decision = _arbiter.Arbitrate(measurement, intent, assistance, governedAuthority,
                intentConfidence, dt, timeSeconds);
            _stepsArbitrated++;

            // a governor-level invalid step mirrors the arbiter's refusal
            if (!decision.Valid)
            {
                _stepsRefusedByGovernor++;
                return new AssistStepResult(false, decision.Refusal, decision, _mode, _stopped, timeSeconds);
            }
            return new AssistStepResult(true, null, decision, _mode, _stopped, timeSeconds);
        }

        private AssistStepResult GovernorRefuse(string refusal, double timeSeconds)
        {
            return new AssistStepResult(false, refusal, null, _mode, _stopped, timeSeconds);
        }

        private void LatchLostTracking(double timeSeconds)
        {
            if (_stopped) return; // already latched: no duplicate latch events
            _stopped = true;
            _lostTrackingLatches++;
            var before = _mode;
            _mode = AssistanceMode.UserAutonomous;
            Journal("LOST_TRACKING", true, null, before, _mode, timeSeconds, -1);
        }

        private GovernorEvent Journal(string kind, bool accepted, string refusal,
            AssistanceMode before, AssistanceMode after, double timeSeconds, long vetoedLedgerIndex)
        {
            var entry = new GovernorEvent(_governorEventIndex++, kind, accepted, refusal,
                before, after, timeSeconds, vetoedLedgerIndex);
            _events.Add(entry);
            return entry;
        }

        private static bool IsFinite(double d) { return !double.IsNaN(d) && !double.IsInfinity(d); }

        private static bool IsFinite(float[] v)
        {
            if (v == null) return false;
            for (int i = 0; i < v.Length; i++)
            {
                if (float.IsNaN(v[i]) || float.IsInfinity(v[i])) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------
        // Per-channel recomputation from immutable ledger evidence
        // ------------------------------------------------------------------

        /// <summary>
        /// Recomputes each channel's pre-command EXACTLY as the accepted
        /// additive blend does (same zero-shortcut, same double arithmetic,
        /// same clamp) from the ledger entry's recorded inputs alone. Returns
        /// null for refused entries (no command was ever produced). A match
        /// with <see cref="AuthorityLedgerEntry.PreCommand"/> proves the
        /// per-joint command is recomputable from evidence.
        /// </summary>
        public static float[] RecomputePreCommand(AuthorityLedgerEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (!string.IsNullOrEmpty(entry.Refusal)) return null;
            var user = entry.UserCommand;
            var assistance = entry.AssistanceCommand;
            var pre = new float[SharedControlArbiter.ChannelCount];
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                float u = user != null ? user[c] : 0f;
                float a = assistance != null ? assistance[c] : 0f;
                // same zero-shortcut and double arithmetic as the accepted blend
                double value = entry.AuthorityApplied == 0f || a == 0f
                    ? (double)u
                    : (double)u + (double)entry.AuthorityApplied * (double)a;
                pre[c] = Mathf.Clamp((float)value, 0f, 1f);
            }
            return pre;
        }

        /// <summary>
        /// Recomputes the authority exercised on EACH channel from the ledger
        /// entry alone: the applied scalar where that channel carried a
        /// non-zero assistance demand, 0 where it did not, and all-zero for
        /// refused entries (no control, no applied authority). This is the
        /// auditable per-joint authority receipt.
        /// </summary>
        public static float[] RecomputePerChannelAuthority(AuthorityLedgerEntry entry)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            var perChannel = new float[SharedControlArbiter.ChannelCount];
            if (!string.IsNullOrEmpty(entry.Refusal) || entry.AuthorityApplied == 0f)
                return perChannel; // refused or unassisted: every channel at 0
            var assistance = entry.AssistanceCommand;
            if (assistance == null) return perChannel;
            for (int c = 0; c < SharedControlArbiter.ChannelCount; c++)
            {
                if (assistance[c] != 0f) perChannel[c] = entry.AuthorityApplied;
            }
            return perChannel;
        }
    }
}
