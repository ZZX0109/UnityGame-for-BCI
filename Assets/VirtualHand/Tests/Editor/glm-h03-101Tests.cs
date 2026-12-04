// GLM-H03-101 targeted EditMode tests: the software-only PICO/OpenXR
// connection slice — backend stability, append-only permission audit,
// version records and the CONNECTED verdict. Deterministic, synthetic.
using System;
using NUnit.Framework;
using Neuralife.VirtualHand.H03;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH03101RuntimeTests
    {
        [Test]
        public void BackendSelection_StableAndTyped()
        {
            var rt = new GLMH03101Runtime(clock: () => 1.0);
            Assert.Throws<InvalidOperationException>(
                () => _ = rt.Backend, "reading the backend before selection is refused");
            rt.SelectBackend(GLMH03101Backend.PicoOpenXR,
                GLMH03101Provenance.DeviceObserved);
            Assert.AreEqual(GLMH03101Backend.PicoOpenXR, rt.Backend);
            // Re-selecting the SAME backend is idempotent.
            rt.SelectBackend(GLMH03101Backend.PicoOpenXR,
                GLMH03101Provenance.HostDeclared);
            Assert.AreEqual(GLMH03101Backend.PicoOpenXR, rt.Backend);
            // Re-selecting a DIFFERENT backend is refused.
            Assert.Throws<InvalidOperationException>(
                () => rt.SelectBackend(GLMH03101Backend.GenericOpenXR,
                    GLMH03101Provenance.DeviceObserved),
                "backend re-selection to another runtime is refused");
            // Untyped provenance is refused.
            Assert.Throws<ArgumentException>(
                () => new GLMH03101Runtime(clock: () => 1.0) // fresh instance
                    .SelectBackend(GLMH03101Backend.PicoOpenXR, "loose-string"));
        }

        [Test]
        public void PermissionLedger_AppendOnly_LastDecisionWins()
        {
            double now = 1.0;
            var rt = new GLMH03101Runtime(clock: () => now);
            // Grant/refuse before any request is refused.
            Assert.Throws<InvalidOperationException>(() => rt.GrantPermission(
                GLMH03101Runtime.HandTrackingPermission));
            rt.RequestPermission(GLMH03101Runtime.HandTrackingPermission);
            rt.GrantPermission(GLMH03101Runtime.HandTrackingPermission);
            Assert.IsTrue(rt.IsHandTrackingConsented,
                "the permission is consented after a grant");
            // The user's MOST RECENT decision wins: refuse overrides.
            now = 2.0;
            rt.RefusePermission(GLMH03101Runtime.HandTrackingPermission);
            Assert.IsFalse(rt.IsHandTrackingConsented,
                "a later refusal overrides the earlier grant");
            var ledger = rt.PermissionLedger;
            Assert.AreEqual(3, ledger.Length, "the ledger is append-only");
            Assert.AreEqual("requested", ledger[0].State);
            Assert.AreEqual("granted", ledger[1].State);
            Assert.AreEqual("refused", ledger[2].State);
            Assert.AreEqual(2.0, ledger[2].RequestedAtSeconds, 1e-15);
        }

        [Test]
        public void VersionRecords_RefuseEmptyAndSnapshotDefensively()
        {
            var rt = new GLMH03101Runtime(clock: () => 1.0);
            Assert.Throws<ArgumentException>(() => rt.DeclareVersion("", "1.0"));
            Assert.Throws<ArgumentException>(() => rt.DeclareVersion("OpenXR", "  "));
            rt.DeclareVersion("OpenXR", "1.1");
            var snapshot = rt.VersionRecords;
            Assert.AreEqual(1, snapshot.Length);
            Assert.AreEqual("OpenXR", snapshot[0].Component);
        }

        [Test]
        public void ConnectedVerdict_RequiresAllThreeConsistent()
        {
            double now = 1.0;
            var rt = new GLMH03101Runtime(clock: () => now);
            Assert.IsFalse(rt.IsConnected(out var reason0));
            Assert.AreEqual("no-backend-selected", reason0);

            rt.SelectBackend(GLMH03101Backend.PicoOpenXR,
                GLMH03101Provenance.DeviceObserved);
            Assert.IsFalse(rt.IsConnected(out var reason1));
            Assert.AreEqual("missing-openxr-version-record", reason1);

            rt.DeclareVersion("OpenXR", "1.1");
            Assert.IsFalse(rt.IsConnected(out var reason2));
            Assert.AreEqual("missing-pico-package-version-record", reason2);

            rt.DeclareVersion("PICO-Feature", "5.12.0");
            Assert.IsFalse(rt.IsConnected(out var reason3));
            Assert.AreEqual("hand-tracking-permission-not-consented", reason3);

            rt.RequestPermission(GLMH03101Runtime.HandTrackingPermission);
            rt.GrantPermission(GLMH03101Runtime.HandTrackingPermission);
            Assert.IsTrue(rt.IsConnected(out var reason),
                "backend + both version records + consented permission = connected");
            Assert.AreEqual("connected", reason);
        }

        // ---- r2 (review): enum validation, observable provenance, honest probe class ----

        [Test]
        public void R2_UndefinedBackendCast_Refused()
        {
            var rt = new GLMH03101Runtime(clock: () => 1.0);
            Assert.Throws<ArgumentException>(
                () => rt.SelectBackend((GLMH03101Backend)42, GLMH03101Provenance.DeviceObserved),
                "an undefined backend cast is refused");
            // The defined selections still work and the provenance is observable.
            rt.SelectBackend(GLMH03101Backend.PicoOpenXR, GLMH03101Provenance.DeviceObserved);
            Assert.AreEqual(GLMH03101Backend.PicoOpenXR, rt.Backend);
            Assert.AreEqual(GLMH03101Provenance.DeviceObserved, rt.BackendProvenance,
                "the selection provenance is observable through the typed surface");
            Assert.AreEqual(GLMH03101Runtime.ProbeClass, "software-probe",
                "the probe is honestly labelled software-probe, never device-confirmed");
        }

        [Test]
        public void R2_BackendProvenance_ThrowsBeforeSelection()
        {
            var rt = new GLMH03101Runtime(clock: () => 1.0);
            Assert.Throws<InvalidOperationException>(() => _ = rt.BackendProvenance);
        }
    }
}
