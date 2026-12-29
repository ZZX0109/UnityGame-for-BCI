import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from breakfast_pairs import MODES, compare, export, inputs


class BreakfastPairsTests(unittest.TestCase):
    def setUp(self):
        self.rows = [dict(epoch=4, input="Synthetic", layout="Blocked", seed=73, hand=1,
                          seq=i, source_ms=i*20, received_ms=i*20+3, motion="Move",
                          item_id=601, x_mm=i, y_mm=120, z_mm=20, tracked="True", supported="True",
                          contact="False", open="False", braced="False", accepted="False",
                          events="secret", correctArea="secret") for i in range(1, 4)]
        self.data, _ = inputs(self.rows)

    def test_matched_export_and_no_answer_fields(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            export(self.data, folder)
            for mode in MODES:
                packet = json.loads((folder / (mode + ".json")).read_text(encoding="utf-8"))
                self.assertEqual(packet.pop("mode"), mode)
                self.assertEqual(packet, self.data)
                self.assertNotIn("secret", json.dumps(packet))
                self.assertNotIn("accepted", json.dumps(packet))
            with self.assertRaises(FileExistsError):
                export(self.data, folder)

    def test_no_result_leak_via_digest_or_repeated_callback(self):
        repeat = dict(self.rows[-1], events="complete", accepted="True")
        packet, duplicates = inputs(self.rows + [repeat])
        self.assertEqual((packet, duplicates), (self.data, 1))
        self.assertEqual(packet["samples"][0]["receivedMs"], 3)

    def test_reject_conflicts_gaps_and_non_synthetic(self):
        for edit in (dict(input="Mouse"), dict(seq=2), dict(seq=4), dict(seed=74),
                     dict(source_ms=39), dict(motion="complete"), dict(tracked="unknown")):
            with self.subTest(edit=edit), self.assertRaises(ValueError):
                inputs(self.rows[:2] + [dict(self.rows[2], **edit)])

    def output(self, mode):
        return dict(mode=mode, inputSha256=self.data["inputSha256"],
                    trajectory=[dict(sourceSeq=i, xyzMm=[i, 0, 0]) for i in range(1, 4)])

    def test_first_divergence_or_equal(self):
        a, b = self.output("none"), self.output("fixed")
        self.assertIsNone(compare(self.data, a, b))
        b["trajectory"][1]["xyzMm"][2] = 1
        b["trajectory"][2]["xyzMm"][2] = 5
        self.assertEqual(compare(self.data, a, b), dict(sourceSeq=2, ms=20, leftMm=[2, 0, 0], rightMm=[2, 0, 1]))

    def test_reject_changed_inputs_and_missing_or_invalid_points(self):
        a, b = self.output("none"), self.output("on-demand")
        for changed in (dict(mode="none"), dict(inputSha256="bad"), dict(trajectory=b["trajectory"][:-1]),
                        dict(trajectory=b["trajectory"][::-1])):
            with self.assertRaises(ValueError):
                compare(self.data, a, dict(b, **changed))
        b["trajectory"][2]["xyzMm"][2] = float("nan")
        with self.assertRaises(ValueError):
            compare(self.data, a, b)
