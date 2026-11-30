using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H03-023: declared capabilities of one tracked-joint provider.
    /// Every field is a declaration made by the provider itself — the mux
    /// never infers or invents capability data. Capability matching is a
    /// consumer decision; a provider without declared capabilities is never
    /// silently promoted.
    /// </summary>
    public sealed class HandProviderCapabilities
    {
        public string ProviderId { get; }
        public string ClockDomain { get; }
        public string CanonicalOriginId { get; }
        public string LayoutId { get; }
        public bool SupportsLeft { get; }
        public bool SupportsRight { get; }
        public int Priority { get; }

        public HandProviderCapabilities(
            string providerId,
            string clockDomain,
            string canonicalOriginId,
            string layoutId,
            bool supportsLeft,
            bool supportsRight,
            int priority)
        {
            if (string.IsNullOrEmpty(providerId))
                throw new ArgumentException("providerId is required");
            if (string.IsNullOrEmpty(clockDomain))
                throw new ArgumentException("clockDomain is required");
            if (string.IsNullOrEmpty(canonicalOriginId))
                throw new ArgumentException("canonicalOriginId is required");
            if (string.IsNullOrEmpty(layoutId))
                throw new ArgumentException("layoutId is required");
            ProviderId = providerId;
            ClockDomain = clockDomain;
            CanonicalOriginId = canonicalOriginId;
            LayoutId = layoutId;
            SupportsLeft = supportsLeft;
            SupportsRight = supportsRight;
            Priority = priority;
        }
    }

    /// <summary>
    /// What changed between two capability declarations, from the consumer's
    /// point of view. Any non-None reason forces a new segment per the frozen
    /// H18 session rules: layout, coordinate origin, clock and source may
    /// never change silently inside one segment.
    /// </summary>
    public enum SwitchReason
    {
        None,
        ProviderChanged,
        ClockDomainChanged,
        OriginChanged,
        LayoutChanged,
        HandAvailabilityChanged,
    }

    /// <summary>
    /// typed decision returned by <see cref="HandProviderMultiplexer.SelectProvider"/>.
    /// </summary>
    public sealed class ProviderDecision
    {
        public string ProviderId { get; }
        public SwitchReason Reason { get; }
        public bool SegmentRequired => Reason != SwitchReason.None;
        public string DeclaredBy { get; }

        public ProviderDecision(string providerId, SwitchReason reason, string declaredBy)
        {
            ProviderId = providerId;
            Reason = reason;
            DeclaredBy = declaredBy;
        }
    }

    /// <summary>
    /// Deterministic source multiplexer over the accepted
    /// <see cref="ITrackedJointSource"/> seam: selection is by declared
    /// capabilities only, and every provider/clock/origin/layout/hand-
    /// availability transition opens exactly one explicit segment boundary
    /// (recorded locally with H18-024-aligned semantics), so hot switching
    /// never smuggles state across segment boundaries. Provenance is never
    /// carried across providers: the mux rewrites nothing and each provider's
    /// own declarations flow through verbatim.
    /// </summary>
    public sealed class HandProviderMultiplexer
    {
        private readonly List<HandProviderCapabilities> _registry =
            new List<HandProviderCapabilities>();
        private readonly string _layoutId;
        private long _segmentsOpened;
        private readonly List<string> _segmentLog = new List<string>();

        /// <summary>
        /// Segment boundaries opened by this mux, one per enacted transition.
        /// Semantics align with the H18-024 segment rules (one explicit
        /// segment per provider/clock/origin/layout/hand transition); the
        /// lightweight local recorder keeps this task self-contained on its
        /// accepted baseline instead of coupling to a pending review branch.
        /// </summary>
        public long SegmentsOpened => _segmentsOpened;

        public IReadOnlyList<string> SegmentLog => _segmentLog;

        private HandProviderCapabilities _active;

        public HandProviderMultiplexer(string layoutId)
        {
            if (string.IsNullOrEmpty(layoutId))
                throw new ArgumentException("layoutId is required");
            _layoutId = layoutId;
        }

        private void OpenSegment(string providerId, string reason)
        {
            _segmentsOpened++;
            _segmentLog.Add(_segmentsOpened + ":" + providerId + ":" + reason);
        }

        public HandProviderCapabilities Active => _active;

        /// <summary>Register a provider's declared capabilities (idempotent by id).</summary>
        public void Register(HandProviderCapabilities capabilities)
        {
            if (capabilities == null) throw new ArgumentNullException(nameof(capabilities));
            if (capabilities.LayoutId != _layoutId)
                throw new ArgumentException(
                    $"provider {capabilities.ProviderId} declares foreign layout {capabilities.LayoutId}");
            for (int i = 0; i < _registry.Count; i++)
            {
                if (_registry[i].ProviderId == capabilities.ProviderId)
                {
                    _registry[i] = capabilities; // re-registration replaces the declaration
                    return;
                }
            }
            _registry.Add(capabilities);
        }

        /// <summary>Register several declarations in one call (test convenience).</summary>
        public void Register(params HandProviderCapabilities[] capabilitiesList)
        {
            foreach (var capabilities in capabilitiesList)
                Register(capabilities);
        }

        /// <summary>
        /// Deterministically choose the best provider for the requested hands:
        /// must serve every requested hand, highest Priority wins, ties break
        /// on ProviderId (ordinal) for reproducibility. Returns the typed
        /// decision; call <see cref="SwitchProvider"/> to enact it.
        /// </summary>
        public ProviderDecision SelectProvider(bool needLeft, bool needRight)
        {
            if (!needLeft && !needRight)
                throw new ArgumentException("at least one hand must be requested");

            // Asymmetric hand availability (sticky retention): when the
            // active provider no longer covers the full request but still
            // serves at least one requested hand, it is retained — migrating
            // a surviving hand to a partial fallback would drop it. The
            // unserved hand stays unserved; never masked by a fake selection.
            // Full coverage short-circuits retention entirely.
            var activeDeclaration = _active == null
                ? null
                : _registry.Find(c => c.ProviderId == _active.ProviderId);
            bool activeFullCoverage = activeDeclaration != null
                                      && (!needLeft || activeDeclaration.SupportsLeft)
                                      && (!needRight || activeDeclaration.SupportsRight);
            bool activePartial = activeDeclaration != null && !activeFullCoverage
                                 && ((activeDeclaration.SupportsLeft && needLeft)
                                     || (activeDeclaration.SupportsRight && needRight));
            if (activePartial)
            {
                return new ProviderDecision(activeDeclaration.ProviderId,
                    SwitchReason.HandAvailabilityChanged, "retention");
            }

            HandProviderCapabilities best = null;
            foreach (var candidate in _registry)
            {
                if (needLeft && !candidate.SupportsLeft) continue;
                if (needRight && !candidate.SupportsRight) continue;
                if (best == null
                    || candidate.Priority > best.Priority
                    || (candidate.Priority == best.Priority
                        && string.CompareOrdinal(candidate.ProviderId, best.ProviderId) < 0))
                {
                    best = candidate;
                }
            }

            if (best == null)
                return new ProviderDecision(null, SwitchReason.None, "registry");

            if (_active == null)
                return new ProviderDecision(best.ProviderId, SwitchReason.ProviderChanged, "initial-selection");

            return new ProviderDecision(best.ProviderId, Classify(_active, best, needLeft, needRight), "selection");
        }

        /// <summary>
        /// Enact a decision: opens exactly one new segment on any non-None
        /// transition and returns the activated capabilities. The live
        /// re-classification below is authoritative — a stale decision with
        /// Reason None can still enact a real transition (e.g. after a
        /// re-registration changed capabilities). A zero-transition
        /// re-selection (same provider, unchanged everything) is refused
        /// with false — the caller keeps the current provider.
        /// </summary>
        public bool SwitchProvider(ProviderDecision decision, bool needLeft, bool needRight)
        {
            if (decision == null) throw new ArgumentNullException(nameof(decision));
            if (decision.ProviderId == null) return false;

            var next = _registry.Find(c => c.ProviderId == decision.ProviderId);
            if (next == null)
                throw new ArgumentException("decision references an unregistered provider");

            // Live re-classification against current state: the decision may
            // be stale, so this is the authoritative transition check.
            var reason = _active == null
                ? SwitchReason.ProviderChanged
                : Classify(_active, next, needLeft, needRight);
            if (reason == SwitchReason.None && decision.Reason == SwitchReason.None)
                return false;

            OpenSegment(next.ProviderId, reason.ToString());

            _active = next;
            return true;
        }

        /// <summary>
        /// Asymmetric hand availability: when one hand's provider is lost,
        /// only that hand's requirement is re-evaluated — the surviving hand
        /// never inherits the lost provider's provenance.
        /// </summary>
        private static SwitchReason Classify(
            HandProviderCapabilities current, HandProviderCapabilities next,
            bool needLeft, bool needRight)
        {
            if (current.ProviderId != next.ProviderId)
                return SwitchReason.ProviderChanged;
            if (current.ClockDomain != next.ClockDomain)
                return SwitchReason.ClockDomainChanged;
            if (current.CanonicalOriginId != next.CanonicalOriginId)
                return SwitchReason.OriginChanged;
            if (current.LayoutId != next.LayoutId)
                return SwitchReason.LayoutChanged;
            if ((current.SupportsLeft != next.SupportsLeft && needLeft)
                || (current.SupportsRight != next.SupportsRight && needRight))
                return SwitchReason.HandAvailabilityChanged;
            return SwitchReason.None;
        }

        /// <summary>Recover a provider after transient loss: re-register then re-select.</summary>
        public ProviderDecision ReportRecovery(HandProviderCapabilities recovered)
        {
            Register(recovered);
            return SelectProvider(recovered.SupportsLeft, recovered.SupportsRight);
        }
    }
}
