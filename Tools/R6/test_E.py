import unittest
import tempfile
from pathlib import Path
import numpy as np
from body import Solver, Profile, simulate, reference, MASKS, check_contacts
from mocap import frames, rotation
from wrist import audit, layers


class Body(unittest.TestCase):
    def test_pose(self):
        for f in [0.85, 1.0, 1.14]:
            for level in range(3):
                tr, r = simulate(scale=f, level=level)
                self.assertTrue(r["ok"])
                self.assertNotIn("Lknee", tr.frames[0]["observed_mask"])
                self.assertLess(tr.frames[-1]["state"]["drift"], 1e-8)
        self.assertTrue(simulate(True)[0].stopped)
        self.assertTrue(simulate()[1]["ok"])

    def test_conflict(self):
        p = Profile()
        s = Solver(p)
        j = reference(p, 0)
        obs = {k: j[k] for k in MASKS[0]}
        obs["Rwrist"] = np.array([2.0, 2.0, 2.0])
        r = s.solve(obs)
        self.assertTrue(r["unreachable"] and r["drift"] < 1e-6)
        self.assertIsNone(s.solve({}))
        self.assertIsNone(s.solve(obs))
        j["Lknee"][1] = 1.0
        j["Lelbow"] = j["pelvis"] + [0, 0.25, 0]
        self.assertIn("Ltable", check_contacts(j))
        self.assertIn("Ltorso", check_contacts(j))

    def test_files(self):
        with tempfile.TemporaryDirectory() as d:
            f = Path(d) / "profile"
            p = Profile.size(0.9)
            p.save(f)
            self.assertAlmostEqual(Profile.load(f).upper[0], p.upper[0])
            with self.assertRaises(ValueError):
                Profile(unit="cm")
            a = f.with_suffix(".asf")
            m = f.with_suffix(".amc")
            a.write_text(
                ":units\nlength 1\nangle deg\n:root\norder TX TY TZ RZ RY RX\naxis XYZ\nposition 0 0 0\norientation 0 0 0\n:bonedata\nbegin\nname arm\naxis 0 0 0 XYZ\ndirection 1 0 0\nlength 10\ndof rz\nend\n:hierarchy\nbegin\nroot arm\nend\n"
            )
            m.write_text(":DEGREES\n1\nroot 1 0 0 0 0 0\narm 90\n")
            np.testing.assert_allclose(
                next(frames(a, m))["arm"], [0.0254, 0.254, 0], atol=1e-9
            )
            np.testing.assert_allclose(
                rotation("zx", [90, 90], True) @ [1, 0, 0], [0, 0, 1], atol=1e-9
            )

    def test_layers(self):
        self.assertEqual(len(audit()), 2)
        self.assertGreater(layers(double=True)["radius"], layers()["radius"])
        self.assertEqual(layers()["capsule"][-1], layers(double=True)["capsule"][-1])

    def test_routes(self):
        p = Profile()
        a, b, c = [reference(p, 1, route) for route in ["arm", "combined", "trunk"]]
        np.testing.assert_allclose(a["Rwrist"], c["Rwrist"])
        self.assertTrue(a["chest"][2] < b["chest"][2] < c["chest"][2])

    def test_elena_skin(self):
        import skin

        neutral = skin.deform()
        self.assertLess(neutral["delta"], 1e-5)
        self.assertGreater(sum(neutral["region"]), 1000)
        self.assertTrue(skin.deform(scale=1.25)["p95"] > neutral["p95"])
        self.assertGreater(skin.deform(twist=80)["delta"], 0.01)


class Axis(unittest.TestCase):
    def test_masked_rotation_and_loss(self):
        from heading import Moving

        p = Profile()
        neutral = reference(p, 0)
        solver = Moving(neutral)
        for i in range(20):
            theta = i * 0.04
            c, s = np.cos(theta), np.sin(theta)
            R = np.array([[c, 0, -s], [0, 1, 0], [s, 0, c]])
            frame = {k: R @ neutral[k] for k in MASKS[2]}
            ans = solver.solve(frame)
            self.assertLess(ans["drift"], 1e-6)
            self.assertTrue(ans["limits"] == 0)
        self.assertLess(
            np.linalg.norm(ans["joints"]["Lhip"] - R @ neutral["Lhip"]), 0.01
        )
        self.assertIsNone(solver.solve({**frame, "Lknee": neutral["Lknee"]}))
        self.assertIsNone(solver.solve(frame))


class SparseChecks(unittest.TestCase):
    def test_independent_landmarks(self):
        import sparse

        obs = dict(
            pelvis=np.array([0.0, 1.0, 0.0]),
            head=np.array([0.0, 1.65, 0.0]),
            Lwrist=np.array([0.2, 0.85, 0.12]),
            Rwrist=np.array([-0.2, 0.85, 0.12]),
        )
        cfg = sparse.calibration([obs])
        old = sparse.Sparse(cfg, landmarks=False).solve(obs)
        new = sparse.Sparse(cfg).solve(obs)
        j = new["joints"]
        self.assertLess(j["spine"][1], j["chest"][1])
        self.assertGreater(j["Lshoulder"][1] - j["chest"][1], 0.05)
        self.assertLess(new["errors"]["Lwrist"], old["errors"]["Lwrist"])
        self.assertLess(new["drift"], 1e-9)
        for args in (dict(height=0), dict(span=float("nan")), dict(seat=-1)):
            with self.assertRaises(ValueError):
                sparse.calibration([obs], **args)
        with self.assertRaises(ValueError):
            sparse.calibration([])
        self.assertTrue(
            sparse.Sparse(cfg).solve(dict(obs, Lwrist=np.array([2.0, 0, 0])))[
                "unreachable"
            ]
        )

    def test_visible(self):
        import sparse, json

        o = {
            k: np.array(v)
            for k, v in dict(
                head=[0, 1.6, 0],
                pelvis=[0, 0.95, 0],
                Lwrist=[0.28, 1.18, 0.26],
                Rwrist=[-0.28, 1.18, 0.26],
            ).items()
        }
        profile = json.loads(json.dumps(sparse.calibration([o], side="L")))
        s = sparse.Sparse(profile)
        self.assertTrue(s.feed(0, o)["control"])
        self.assertIsNotNone(s.feed(20, {}, 0)["display"])
        self.assertIsNone(s.feed(100, {}, 0)["display"])
        self.assertFalse(
            s.feed(200, dict(o, Lwrist=o["Rwrist"], Rwrist=o["Lwrist"]))["control"]
        )
        self.assertEqual(
            [s.feed(k, o)["control"] for k in (220, 240, 260)], [False, False, True]
        )
        np.testing.assert_array_equal(o["pelvis"], [0, 0.95, 0])
        with self.assertRaises(ValueError):
            sparse.calibration([dict(o, chest=o["head"])])
        with self.assertRaises(ValueError):
            s.feed(260, o)

    def test_fk(self):
        import sparse

        with tempfile.TemporaryDirectory() as d:
            f = Path(d) / "L.asf"
            f.write_text(""":units
length 1
angle deg
:root
order TX TY TZ RZ RY RX
axis XYZ
position 0 0 0
orientation 0 0 90
:bonedata
begin
name a
direction 1 0 0
axis 0 90 0 XYZ
length 1
dof rx rz
end
begin
name b
direction -1 0 0
axis 0 0 0 XYZ
length 2
end
:hierarchy
begin
root a
a b
end
""")
            m = f.with_suffix(".amc")
            m.write_text(":RADIANS\n1\nroot 1 0 0 0 0 0\na 1.5707963267948966 0\n")
            v = next(frames(f, m))
            np.testing.assert_allclose(v["a"], [0.0508, 0, 0], atol=1e-8)
            np.testing.assert_allclose(v["b"], [0, 0, 0], atol=1e-8)
            np.testing.assert_allclose(
                sparse.independent(f, m, 0)["a"], v["a"], atol=1e-8
            )
