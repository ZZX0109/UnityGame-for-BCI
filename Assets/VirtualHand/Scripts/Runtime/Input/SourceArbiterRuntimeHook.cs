using System;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.SourceArbitration
{
        /// <summary>
        /// GLM-H13-021 rework 8: the production caller of the arbiter's
        /// time/acceptance methods, owned and ticked by the real host
        /// (<see cref="HandSourceAuthorityHost"/>, a MonoBehaviour Unity
        /// Update calls every frame). No test fixture is involved.
        ///
        /// Per-side authority: the hook reports ONLY the frames of its own
        /// authority side (the arbiter's hand), so one hand's accepted frame
        /// can never renew the other hand's lease, and the sample time is
        /// the frame's OWN timestamp — never the host clock.
        /// </summary>
        public sealed class SourceArbiterRuntimeHook
    {
        readonly HandSourceArbiter _arbiter;
        readonly XRHandsPoseProvider _provider;
        readonly HandSourceType _providerSourceType;
        readonly string _providerIdentity;
        readonly double _leaseSeconds;

        /// <summary>
        /// The hand side whose frames feed this arbiter, derived from the
        /// arbiter's own Hand string ("left"/"right"). Only this side's
        /// frames are reported — a two-hand provider is shared, but each
        /// hand's authority is arbitrated independently.
        /// </summary>
        public SeatedHandSide AuthoritySide { get; }

        bool _wasDriverLastTick;
        bool _hasLastTick;
        bool _lastLostEmitted;

        /// <summary>The last arbitration decision (for diagnostics/tests).</summary>
        public HandSourceDecision LastDecision { get; private set; }

        /// <summary>Exactly-once loss/recovery boundary flags.</summary>
        public bool LostEmitted { get; private set; }
        public bool RecoveredEmitted { get; private set; }

        /// <summary>Accepted-sample count per side since the hook was built (diagnostic).</summary>
        public long AcceptedLeftSamples { get; private set; }
        public long AcceptedRightSamples { get; private set; }

        double _lastReportedLeftSample = double.NegativeInfinity;
        double _lastReportedRightSample = double.NegativeInfinity;

        /// <summary>
        /// The single actual monotonic seconds source: Time.timeAsDouble in
        /// production. Tests may inject a deterministic wrapper via
        /// <see cref="SetSecondsSourceForTest"/>; production code never does.
        /// </summary>
        Func<double> _secondsSource = () => Time.timeAsDouble;

        public SourceArbiterRuntimeHook(
            HandSourceArbiter arbiter, XRHandsPoseProvider provider,
            HandSourceType providerSourceType, string providerIdentity, double leaseSeconds)
        {
            _arbiter = arbiter ?? throw new ArgumentNullException(nameof(arbiter));
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _providerSourceType = providerSourceType;
            _providerIdentity = providerIdentity;
            _leaseSeconds = leaseSeconds;
            AuthoritySide = arbiter.Hand != null
                        && arbiter.Hand.Equals("left", StringComparison.OrdinalIgnoreCase)
                ? SeatedHandSide.Left : SeatedHandSide.Right;
        }

        /// <summary>Test-only: pin the monotonic seconds source deterministically.</summary>
        public void SetSecondsSourceForTest(Func<double> seconds)
        {
            if (seconds == null) throw new ArgumentNullException(nameof(seconds));
            _secondsSource = seconds;
        }

        /// <summary>
        /// One real runtime tick: pull the H03 seam once, then report ONE
        /// accepted sample per side whose pulled frame is strictly newer
        /// than the last frame that side reported — the sample time is the
        /// frame's OWN timestamp, never the host clock, and one hand's
        /// fresh frame can never renew the other hand's lease. The lease
        /// TIME domain stays the arbiter's independent arrival clock.
        /// Lost/Recovered fire exactly once per boundary.
        /// </summary>
        public HandSourceDecision Tick()
        {
            double nowSeconds = _secondsSource();
            _provider.UpdateFromSource();
            return TickPolled(nowSeconds);
        }

        /// <summary>
        /// rework 9: one runtime tick WITHOUT polling — the composition root
        /// (HandSourceAuthorityHost) polls the shared bilateral provider
        /// EXACTLY ONCE per frame and hands the pulled snapshot to both
        /// side hooks through this entry. Use <see cref="Tick"/> only when
        /// this hook is the sole owner of the provider.
        /// </summary>
        public HandSourceDecision TickPolled(double nowSeconds)
        {
            // per-side authority: this hook reports ONLY its own side's
            // frames; the other hand belongs to the other hook's arbiter
            if (AuthoritySide == SeatedHandSide.Left)
                ReportSide(SeatedHandSide.Left, ref _lastReportedLeftSample);
            else
                ReportSide(SeatedHandSide.Right, ref _lastReportedRightSample);

            var decision = _arbiter.ArbitrateByArrival();
            LastDecision = decision;

            // exactly-once Lost/Recovered boundaries on the real tick path
            bool hasDriver = decision.HasDriver;
            if (_hasLastTick)
            {
                if (_wasDriverLastTick && !hasDriver && !_lastLostEmitted)
                {
                    LostEmitted = true;
                    RecoveredEmitted = false;
                    _lastLostEmitted = true;
                }
                else if (!_wasDriverLastTick && hasDriver && _lastLostEmitted)
                {
                    RecoveredEmitted = true;
                    _lastLostEmitted = false;
                }
            }
            _wasDriverLastTick = hasDriver;
            _hasLastTick = true;
            return decision;
        }

        void ReportSide(SeatedHandSide side, ref double lastReportedSample)
        {
            var f = _provider.GetFrame(side);
            if (f.jointPoses == null)
                return;    // the provider holds no frame for this side yet

            // rework 9: a malformed (non-finite) sample timestamp is refused
            // BEFORE the reporting waterline moves — it can neither renew the
            // lease nor block the next valid sample
            if (double.IsNaN(f.timestamp) || double.IsInfinity(f.timestamp))
                return;

            // per-side sample waterline: only a strictly newer frame is
            // reported, once. A duplicate or held snapshot is never re-sent,
            // so it can never renew the lease (the arbiter's own waterline
            // refuses it too — two independent guards on one contract).
            if (f.timestamp <= lastReportedSample)
                return;
            lastReportedSample = f.timestamp;
            if (_arbiter.ReportAcceptedSample(_providerSourceType, _providerIdentity, f.timestamp))
            {
                if (side == SeatedHandSide.Left) AcceptedLeftSamples++;
                else AcceptedRightSamples++;
            }
        }
    }
}
