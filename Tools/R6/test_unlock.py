import unittest
from unlock import trial, scenario, reach


class Chain(unittest.TestCase):
    def test_cancel_each_stage(self):
        s = scenario(71004)
        t = []
        v = trial(s, trace=t)
        self.assertTrue(v["ok"] and v["turned"] and v["returned"])
        self.assertEqual({z["state"]["id"] for z in t}, {"key-1"})
        self.assertEqual(v["steps"], len(t))
        for k in [i for i in range(1, len(t)) if t[i - 1]["stage"] != t[i]["stage"]]:
            with self.subTest(k=k):
                rows = []
                q = trial(s, cancel=k, trace=rows)
                self.assertEqual(q["reason"], "cancel")
                self.assertEqual(len(rows), k + 1)
                self.assertIsNone(rows[-1]["action"])
                self.assertFalse(rows[-1]["state"]["aid"] or rows[-1]["state"]["owner"])

    def test_regrasp(self):
        s = scenario(71004)
        self.assertFalse(trial(s, fault="recover")["ok"])
        t = []
        v = trial(s, fault="recover", trace=t, regrasp=True)
        self.assertTrue(v["recovered"])
        self.assertLessEqual(max(z.get("pad_correction_mm", 0) for z in t), 0.8)
        self.assertFalse(trial(s, fault="thumb", regrasp=True)["ok"])
        self.assertEqual(
            trial(s, fault="recover", cancel=163, regrasp=True)["reason"], "cancel"
        )

    def test_no_axial_command_on_loss(self):
        from transfer import coupled_trial

        t = []
        v = coupled_trial(
            scenario(77098), fault="recover", regrasp=True, brake=True, trace=t
        )
        self.assertEqual(v["reason"], "locked_contact_loss")
        self.assertGreaterEqual(t[-1]["state"]["p"][2], 0.0399)
        self.assertFalse(t[-1]["state"]["owner"])

    def test_turn_compensation(self):
        from transfer import coupled_trial

        s = scenario(77098)
        trace = []
        v = coupled_trial(
            s, fault="recover", regrasp=True, brake=True, track_axis=True, trace=trace
        )
        self.assertTrue(v["ok"] and v["turned"] and v["returned"])
        self.assertGreater(v["axis_trim_mm"], 0.0)
        self.assertLessEqual(v["axis_trim_mm"], 4.00001)
        self.assertLessEqual(v["center_mm"], 24.00001)
        self.assertLessEqual(
            max(
                b["axis_trim_mm"] - a["axis_trim_mm"] for a, b in zip(trace, trace[1:])
            ),
            0.35001,
        )
        self.assertFalse(trial(s, track_axis=True, fault="profile")["ok"])
        self.assertEqual(
            trial(s, centering=False, track_axis=True)["axis_trim_mm"], 0.0
        )

    def test_eased_corner(self):
        from transfer import coupled_trial
        from unlock import transfer_step

        profile = [transfer_step(i) for i in range(1, 28)]
        self.assertAlmostEqual(sum(profile), 0.074)
        self.assertLess(max(profile), 0.003)
        self.assertEqual(profile, profile[::-1])
        s = scenario(79025)
        args = dict(
            method="trim", fault="recover", track_axis=True, brake=True, regrasp=True
        )
        self.assertEqual(coupled_trial(s, **args)["reason"], "lost_support")
        self.assertTrue(coupled_trial(s, smooth_move=True, **args)["recovered"])
        from transfer import measure

        approach = measure(s, "trim")
        self.assertEqual(
            trial(s, approach=approach, smooth_move=True, fault="thumb", regrasp=True)[
                "reason"
            ],
            "lost_support",
        )
        self.assertEqual(
            trial(s, approach=approach, smooth_move=True, cancel=163)["reason"],
            "cancel",
        )

    def test_distributed_acceleration(self):
        from transfer import coupled_trial
        from unlock import ramp_step

        profile = [ramp_step(i) for i in range(30)]
        self.assertAlmostEqual(sum(profile), 0.074)
        self.assertEqual(profile, profile[::-1])
        self.assertLessEqual(
            max(abs(a - b) for a, b in zip(profile, profile[1:])), 0.000741
        )
        for seed, tick, reason in [(83009, 156, "lost_support"), (83071, 174, "slip")]:
            args = dict(
                method="trim",
                fault="recover",
                track_axis=True,
                brake=True,
                regrasp=True,
                loss_tick=tick,
            )
            self.assertEqual(
                coupled_trial(scenario(seed), smooth_move=True, **args)["reason"],
                reason,
            )
            self.assertTrue(
                coupled_trial(scenario(seed), ramp=True, **args)["recovered"]
            )
        self.assertFalse(
            trial(scenario(71004), fault="thumb", ramp=True, regrasp=True)["ok"]
        )

    def test_indentation_relief(self):
        from transfer import coupled_trial

        for seed, tick in ((85035, 155), (86044, 162)):
            s = scenario(seed)
            args = dict(
                method="trim",
                fault="recover",
                track_axis=True,
                brake=True,
                regrasp=True,
                loss_tick=tick,
                ramp=True,
            )
            self.assertEqual(
                coupled_trial(s, **args)["reason"], "sustained_penetration"
            )
            v = coupled_trial(s, relief=True, **args)
            self.assertTrue(v["recovered"] and v["turned"] and v["returned"])
            self.assertGreater(v["peak_relief_mm"], 0)
            self.assertLessEqual(v["peak_relief_mm"], 0.60001)
        for fault in ("thumb", "loss", "air", "profile"):
            self.assertFalse(
                trial(
                    scenario(71004), fault=fault, relief=True, ramp=True, regrasp=True
                )["ok"]
            )

    def test_touchdown(self):
        from transfer import coupled_trial

        before = coupled_trial(scenario(75016), fault="recover", regrasp=True)
        self.assertEqual(before["reason"], "sustained_penetration")
        t = []
        improved = coupled_trial(
            scenario(75016), fault="recover", regrasp=True, brake=True, trace=t
        )
        self.assertTrue(improved["ok"])
        self.assertTrue(t[-1]["state"]["table"] and not t[-1]["state"]["owner"])

    def test_negative(self):
        s = scenario(71004)
        for fault in (
            "early",
            "air",
            "single",
            "behind",
            "loss",
            "thumb",
            "profile",
            "push",
        ):
            with self.subTest(fault=fault):
                self.assertFalse(trial(s, fault=fault)["ok"])
        self.assertFalse(trial(s, signals={5: "close", 414: "open"}, guided=True)["ok"])
        self.assertTrue(trial(s, fault="early", guided=True)["ok"])
        self.assertFalse(trial(dict(s, slot=0.019), centering=False)["ok"])
        self.assertEqual(reach(s, fault="chest")[0]["reason"], "missing_chest")
        self.assertTrue(trial(s, task="X05")["ok"])
