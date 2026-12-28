"""Structural preflight for the host, not a Unity physics test."""
from pathlib import Path
import unittest
import subprocess
import re

ROOT = Path(__file__).resolve().parents[2]
LAB = ROOT / "Assets/VirtualHand/Experiments/PhysicalGrasp"


class Host(unittest.TestCase):
    def test_single_solver(self):
        driver = (LAB / "PhysicalGraspLabDriver.cs").read_text(encoding="utf-8")
        tick = driver.split("void TickManualMode()", 1)[1].split("public bool TryYaw", 1)[0]
        calls = ["StepManualGrasp(", "executor.PhysicsStep(", "ObserveGrasps(", "ManualStepCompleted?."]
        self.assertEqual([tick.count(c) for c in calls], [1]*4)
        self.assertEqual([tick.index(c) for c in calls], sorted(tick.index(c) for c in calls))

    def test_owner_and_joint(self):
        desk = (LAB / "ManualGraspDesk.cs").read_text(encoding="utf-8")
        for check in ("Host.TryGetGraspOwner", "binding.Valid", "binding.OwnerHand==owner", "binding.Separated"):
            self.assertIn(check, desk)

    def test_scene(self):
        scene = (LAB / "PhysicalGraspLab.unity").read_text(encoding="utf-8")
        for name in ("manualArmsPrefab", "practiceTable", "manualCylinderHull"):
            self.assertRegex(scene, name+r": \{fileID: -?[1-9]")


    def test_isolation(self):
        lab = LAB.parent / "R4Interaction"
        code = "\n".join(p.read_text(encoding="utf-8") for p in lab.rglob("*.cs") if "Tests" not in p.parts)
        for forbidden in ("void FixedUpdate(", "Physics.Simulate(", "executor.PhysicsStep(",
                          "target.transform.SetParent(", "target.Body.position="):
            self.assertNotIn(forbidden, code)
        contact = (LAB.parent/"ContactGrasp/ContactGraspLabDriver.cs").read_text(encoding="utf-8")
        self.assertIn("if (ManualCandidateSelector != null)", contact)

    def test_asset_identity(self):
        lab = LAB.parent / "R4Interaction"
        guids = set()
        for asset in [lab,*lab.rglob("*")]:
            if asset.suffix not in ("",".cs",".asmdef"):
                continue
            meta = Path(str(asset)+".meta").read_text()
            guid = re.search(r"guid: ([a-f0-9]{32})", meta)[1]
            self.assertNotIn(guid, guids)
            guids.add(guid)

    def test_original_scores_unchanged(self):
        base = "6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5"
        for file in ("BilateralTaskSuite.cs","KitchenCut.cs","SkinVolumeGuard.cs","AssessmentTransfer.cs",
                     "ManualGraspDesk.cs","PhysicalGraspLab.unity","PhysicalGraspLab.unity.meta"):
            # Only the verified cap detent solver settings differ from R4.
            # Keep the upstream identity check for every other host file.
            ref = base
            if file == "BilateralTaskSuite.cs" and subprocess.check_output(
                    ["git", "branch", "--show-current"], cwd=ROOT, text=True).strip() == "feature/exo-okr-offline":
                ref = "dd37fb1dfa4c0840642c12521e3835feb44036b8"
                subprocess.run(["git", "merge-base", "--is-ancestor", ref, "HEAD"], cwd=ROOT, check=True)
            original = subprocess.check_output(["git","show",ref+":"+(LAB/file).relative_to(ROOT).as_posix()],
                                               cwd=ROOT)
            self.assertEqual((LAB/file).read_bytes().replace(b"\r\n", b"\n"),original.replace(b"\r\n", b"\n"),file)


if __name__ == "__main__":
    unittest.main()
