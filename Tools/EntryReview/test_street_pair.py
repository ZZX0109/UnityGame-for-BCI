import unittest
from street_pair import paired


class Pair(unittest.TestCase):
    def setUp(self):
        base = dict(attempt=2, scenarioId="test", runId="e"*32)
        self.events = [dict(base, sessionId="events", simulationSeconds=i*.1, eventName=event, detail="seed=7")
                       for i, event in enumerate(["AttemptStarted", "MotionStarted", "NearMiss",
                                                  "InputWithdrawn", "MotionStopped"])]
        self.signals = [dict(base, sessionId="research", simulationSeconds=.2, signal="camera-orientation",
                             measured=True)]
        self.mark = dict(base, onsetMs=150, evidenceSha256="a"*64)

    def trial(self, *marks):
        return paired(self.events, self.signals, marks)["attempts"][0]

    def test_near_miss_is_not_onset(self):
        self.assertIsNone(self.trial()["hazard_stop_ms"])
        self.assertIsNone(self.trial()["research"]["eye_hits"])
        self.assertEqual(self.trial(self.mark)["hazard_stop_ms"], [250])

    def test_ambiguous_missing_or_late_annotation(self):
        with self.assertRaises(ValueError):
            self.trial(self.mark, dict(self.mark, onsetMs=200))
        self.assertIsNone(self.trial(dict(self.mark, onsetMs=350))["hazard_stop_ms"])
        self.events.insert(-1, dict(self.events[-1], eventName="MotionInterrupted"))
        self.assertIsNone(self.trial(self.mark)["hazard_stop_ms"])

    def test_incompatible_run(self):
        for patch in (dict(runId=None), dict(runId="f"*32), dict(attempt=3), dict(scenarioId="other")):
            with self.assertRaises(ValueError):
                paired(self.events, [dict(self.signals[0], **patch)])
        with self.assertRaises(ValueError):
            self.trial(dict(self.mark, attempt=3))
