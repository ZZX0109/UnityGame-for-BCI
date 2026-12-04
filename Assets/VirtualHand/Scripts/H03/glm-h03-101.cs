// GLM-H03-101 (P0, LONG-TERM-V112-101): PICO/OpenXR actual subsystem,
// permission and SDK/package version connection — the smallest complete
// software-only slice.
//
// What "接通" (connected) means here, deterministically and without a
// real headset: the adapter exposes a typed RUNTIME PROBE surface that
// records WHICH subsystem backend was selected, WHICH permissions have
// been requested/granted/refused, and WHICH SDK/package versions the
// host declared — and refuses to report "connected" unless all three
// are consistent. Synthetic tests feed the probe exactly like a device
// layer would; no real device, package install or Unity upgrade.
//
// Data contract: neuralife.virtual-hand.joint-frame/1.0.0 identity
// semantics — every record carries a provenance label and the audit
// ledger is append-only (defensive copies out, no rewrites).
using System;
using System.Collections.Generic;

namespace Neuralife.VirtualHand.H03
{
    /// <summary>Supported PICO/OpenXR subsystem backends for this slice.</summary>
    public enum GLMH03101Backend
    {
        /// <summary>OpenXR with the PICO vendor runtime (the production path).</summary>
        PicoOpenXR,
        /// <summary>OpenXR with a generic vendor runtime (e.g. desktop simulator).</summary>
        GenericOpenXR,
    }

    /// <summary>A version record declared by the host (audit-only, immutable).</summary>
    public sealed class GLMH03101VersionRecord
    {
        public string Component { get; }
        public string Version { get; }
        public GLMH03101VersionRecord(string component, string version)
        {
            Component = component;
            Version = version;
        }
    }

    /// <summary>One permission lifecycle entry in the append-only ledger.</summary>
    public sealed class GLMH03101PermissionEntry
    {
        public string Permission { get; }
        /// <summary>"requested" | "granted" | "refused".</summary>
        public string State { get; }
        public double RequestedAtSeconds { get; }
        public GLMH03101PermissionEntry(string permission, string state, double atSeconds)
        {
            Permission = permission;
            State = state;
            RequestedAtSeconds = atSeconds;
        }
    }

    /// <summary>Provenance labels for the audit surface (distinct, per contract).</summary>
    public static class GLMH03101Provenance
    {
        /// <summary>Value observed from the runtime probe (device path).</summary>
        public const string DeviceObserved = "device-observed";
        /// <summary>Value asserted by host configuration (a declared constant).</summary>
        public const string HostDeclared = "host-declared";
    }

    public sealed class GLMH03101Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";
        /// <summary>The hand-tracking permission PICO/OpenXR hand data needs.</summary>
        public const string HandTrackingPermission = "android.permission.HAND_TRACKING";

        readonly Func<double> _clock;
        readonly List<GLMH03101PermissionEntry> _permissionLedger =
            new List<GLMH03101PermissionEntry>();
        readonly List<GLMH03101VersionRecord> _versionRecords =
            new List<GLMH03101VersionRecord>();
        GLMH03101Backend _backend;
        string _backendProvenance;
        bool _backendSelected;

        public GLMH03101Runtime(Func<double> clock)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <summary>Selects the subsystem backend. Re-selection with a DIFFERENT
        /// backend is refused (the connected surface must be stable);
        /// re-selecting the same backend is idempotent.</summary>
        public void SelectBackend(GLMH03101Backend backend, string provenance)
        {
            // r2: undefined enum casts like (GLMH03101Backend)42 are refused —
            // only the two declared backends are valid selections.
            if (backend != GLMH03101Backend.PicoOpenXR
                && backend != GLMH03101Backend.GenericOpenXR)
                throw new ArgumentException(
                    "backend must be a defined enum value", nameof(backend));
            if (provenance != GLMH03101Provenance.DeviceObserved
                && provenance != GLMH03101Provenance.HostDeclared)
                throw new ArgumentException(
                    "provenance must be a typed label (device-observed|host-declared)",
                    nameof(provenance));
            if (_backendSelected && _backend != backend)
                throw new InvalidOperationException(
                    "backend re-selection to a different runtime is refused: "
                    + "the connected surface must stay stable");
            _backend = backend;
            _backendProvenance = provenance;
            _backendSelected = true;
        }

        /// <summary>The selected backend (throws if none — not connected).</summary>
        public GLMH03101Backend Backend
        {
            get
            {
                if (!_backendSelected)
                    throw new InvalidOperationException("no backend selected yet");
                return _backend;
            }
        }

        /// <summary>
        /// r2 (review): the typed provenance of the backend selection
        /// (device-observed | host-declared) is now OBSERVABLE — storing it
        /// without a read surface left the audit claim unverifiable. Throws
        /// when no backend has been selected yet.
        /// </summary>
        public string BackendProvenance
        {
            get
            {
                if (!_backendSelected)
                    throw new InvalidOperationException("no backend selected yet");
                return _backendProvenance;
            }
        }

        /// <summary>
        /// r2 (review): HONEST PROBE CLASS. This runtime is a SOFTWARE PROBE
        /// of the subsystem/permission/version connection state — it is NOT
        /// a PICO device callback, and IsConnected must never be presented
        /// as device-confirmed state. Consumers visualising the verdict must
        /// label it with this constant.
        /// </summary>
        public const string ProbeClass = "software-probe";

        /// <summary>
        /// Declares one SDK/package version record (append-only, audited).
        /// Empty names/versions are refused: an unnamed record cannot be audited.
        /// </summary>
        public void DeclareVersion(string component, string version)
        {
            if (string.IsNullOrWhiteSpace(component) || string.IsNullOrWhiteSpace(version))
                throw new ArgumentException("component and version must be non-empty identity strings");
            _versionRecords.Add(new GLMH03101VersionRecord(component, version));
        }

        /// <summary>Snapshot of the version audit records (defensive copy out).</summary>
        public GLMH03101VersionRecord[] VersionRecords => _versionRecords.ToArray();

        /// <summary>Requests a runtime permission (ledger entry "requested").</summary>
        public void RequestPermission(string permission)
        {
            if (string.IsNullOrWhiteSpace(permission))
                throw new ArgumentException("permission must be a non-empty identity string");
            _permissionLedger.Add(new GLMH03101PermissionEntry(
                permission, "requested", RequireTime()));
        }

        /// <summary>Resolves a permission as granted (ledger entry "granted").</summary>
        public void GrantPermission(string permission)
        {
            RequireKnownPermission(permission, "granted");
            _permissionLedger.Add(new GLMH03101PermissionEntry(
                permission, "granted", RequireTime()));
        }

        /// <summary>Resolves a permission as refused (ledger entry "refused").</summary>
        public void RefusePermission(string permission)
        {
            RequireKnownPermission(permission, "refused");
            _permissionLedger.Add(new GLMH03101PermissionEntry(
                permission, "refused", RequireTime()));
        }

        void RequireKnownPermission(string permission, string state)
        {
            if (string.IsNullOrWhiteSpace(permission))
                throw new ArgumentException("permission must be a non-empty identity string");
            bool requested = _permissionLedger.Exists(
                e => e.Permission == permission && e.State == "requested");
            if (!requested)
                throw new InvalidOperationException(
                    $"permission '{permission}' cannot be {state} before it is requested");
        }

        double RequireTime()
        {
            double t = _clock();
            if (double.IsNaN(t) || double.IsInfinity(t))
                throw new InvalidOperationException("the audit clock must be finite");
            return t;
        }

        /// <summary>Snapshot of the permission ledger (defensive copy out).</summary>
        public GLMH03101PermissionEntry[] PermissionLedger => _permissionLedger.ToArray();

        /// <summary>
        /// The hand-tracking permission is CONSENTED only when its LAST
        /// ledger state is "granted" (a later refusal overrides an earlier
        /// grant — the user's most recent decision wins).
        /// </summary>
        public bool IsHandTrackingConsented
        {
            get
            {
                GLMH03101PermissionEntry last = null;
                foreach (var e in _permissionLedger)
                    if (e.Permission == HandTrackingPermission)
                        last = e;
                return last != null && last.State == "granted";
            }
        }

        /// <summary>
        /// CONNECTED verdict: a stable backend is selected AND the declared
        /// SDK records cover both the OpenXR runtime and the PICO feature
        /// package AND hand tracking is consented. Anything less is
        /// explicitly "not connected yet" (false, with the reason).
        /// </summary>
        public bool IsConnected(out string reason)
        {
            if (!_backendSelected)
            {
                reason = "no-backend-selected";
                return false;
            }
            bool hasOpenXR = _versionRecords.Exists(v =>
                v.Component == "OpenXR" && !string.IsNullOrWhiteSpace(v.Version));
            if (!hasOpenXR)
            {
                reason = "missing-openxr-version-record";
                return false;
            }
            bool hasPico = _versionRecords.Exists(v =>
                v.Component == "PICO-Feature" && !string.IsNullOrWhiteSpace(v.Version));
            if (!hasPico)
            {
                reason = "missing-pico-package-version-record";
                return false;
            }
            if (!IsHandTrackingConsented)
            {
                reason = "hand-tracking-permission-not-consented";
                return false;
            }
            reason = "connected";
            return true;
        }
    }
}
