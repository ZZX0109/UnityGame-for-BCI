import unittest
from lab import Lab, rerun
from trial import Trial, replay
import links


class Contracts(unittest.TestCase):
    def test_terminal(self):
        from historical import archived, execute

        for s, k in [
            (65000, "x04"),
            (65011, "x01"),
            (65011, "x03"),
            (65013, "x02"),
            (65002, "x03"),
            (65041, "x05"),
        ]:
            tr = execute(archived(s), k, False)
            self.assertEqual(1, sum(r["outcome"] != "running" for r in tr.frames))
            self.assertTrue(tr.frames[-1]["reason"])
            self.assertTrue(tr.frames[-1]["phase"])
            self.assertNotEqual(tr.frames[-1]["outcome"], "success")

    def test_precedence(self):
        a, b = Lab("B"), Lab("B")
        self.assertNotEqual(a.tr.identity["run_id"], b.tr.identity["run_id"])
        self.assertFalse(b.step({"session": a.tr.identity["run_id"]})["valid"])
        c = Lab("F")
        c.step({"ms": 0})
        self.assertFalse(c.step({"ms": 0})["valid"])
        self.assertEqual(rerun(c.tr.frames).frames, c.tr.frames)
        t = Trial("D", "n")
        t.log(1, {})
        z = t.log(1, {}, event="STOP", reason="cancel", action="grab")
        self.assertEqual((z["outcome"], z["accepted_action"]), ("abort", None))

    def test_legacy_failures(self):
        self.assertEqual(
            links.x01("rest").frames[-1]["reason"], "closure_not_confirmed"
        )
        self.assertEqual(links.x04("chest").frames[-1]["reason"], "missing_chest")
        self.assertTrue(links.x02("offset").frames[-1]["reason"])
        for fun, fault in (
            (links.x03, "back"),
            (links.x03, "support"),
            (links.x05, "early"),
        ):
            self.assertNotEqual(fun(fault).frames[-1]["outcome"], "success")

    def test_archive(self):
        from historical import audit, pairs

        self.assertEqual(audit()["overlap"], 31)
        self.assertEqual(
            len(pairs([[{"ok": True}, {"ok": False}, {"ok": True}]], ["a", "b", "c"])),
            3,
        )
