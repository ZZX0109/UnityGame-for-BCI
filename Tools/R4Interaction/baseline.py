"""Structural preflight for the host, not a Unity physics test."""
from pathlib import Path
import unittest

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


if __name__ == "__main__":
    unittest.main()
