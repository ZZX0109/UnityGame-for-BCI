import json
import tempfile
import unittest
from pathlib import Path

from intent_comparison import compare, read_trial, report


SESSION = dict(trial_id='test', input_source='Desktop', provenance='Synthetic')


def row(event, t, number=1, **fields):
    return dict(trial_id='test', attempt=number, unity_time_s=t, frame=round(t*100), event=event, **fields)


def trial(number=1, selected=1, cue=3):
    base = number*2
    return [row('start',base-1,number,requested=cue),
            *(row('sample',base+d,number,head=2,eye=1,wrist=1,wrist_source='MouseProxy',
                  eye_time_s=500+d,eye_age_s=.005) for d in (-.16,-.12,-.06)),
            row('end',base,number,selected=selected,reason='confirm' if selected else 'timeout')]


class ChoiceTests(unittest.TestCase):
    def test_file_labels_never_change_predictors(self):
        rows = trial()
        with tempfile.TemporaryDirectory() as path:
            root = Path(path)
            (root/'session.json').write_text(json.dumps(SESSION), encoding='utf-8')
            (root/'choice.ndjson').write_text('\n'.join(map(json.dumps, rows)),encoding='utf-8')
            data = read_trial(root)
        self.assertIn('MouseProxy','\n'.join(report(data)))
        one = data['attempts'][0]
        self.assertFalse(one['compliant'])
        self.assertTrue(one['common'])
        self.assertEqual([p['target'] for p in one['models'].values()],[2,2,1,1])
        self.assertAlmostEqual(one['models']['D']['lead_s'],.12)
        changed = trial(cue=2,selected=3)
        for s in changed[1:-1]:
            s.update(requested=2,selected=3)
        self.assertEqual(one['models'],compare(SESSION,changed)['attempts'][0]['models'])
        self.assertEqual(data['all_trials']['models']['C']['correct'],1)
        self.assertEqual(data['all_trials']['models']['B']['wrong'],1)
        self.assertEqual(data['all_trials']['wrong_choice'],1)

    def test_same_frame_equal_time_and_later_samples_excluded(self):
        rows = trial()
        rows[2].update(frame=200, unity_time_s=1.999)
        rows[3].update(frame=200, unity_time_s=2.)
        rows.append(dict(rows[3],frame=201,unity_time_s=2.01))
        result = compare(SESSION,rows)
        self.assertEqual(result['excluded_late_samples'],1)
        self.assertEqual(result['all_trials']['models']['C']['abstained'],1)
        self.assertEqual(result['common']['total'],0)

    def test_duplicate_stale_reversed_or_lost_eye_never_falls_back_to_head(self):
        for altered in (dict(eye_time_s=500-.12),dict(eye_time_s=0),dict(eye_age_s=.105),
                        dict(eye=-1),dict(eye_age_s=None),dict(eye_age_s=-1)):
            rows = trial()
            rows[1]['eye_time_s'] = rows[2]['eye_time_s']
            rows[3].update(altered)
            models = compare(SESSION, rows)['attempts'][0]['models']
            self.assertTrue(models['B']['valid'])
            self.assertFalse(models['C']['valid'], altered)
            self.assertFalse(models['D']['valid'], altered)
            self.assertIsNone(models['D']['target'])

    def test_final_observation_must_be_fresh_and_continuous(self):
        rows = trial()
        rows[1].update(unity_time_s=1.20,frame=120)
        rows[2].update(unity_time_s=1.30,frame=130)
        self.assertFalse(compare(SESSION,rows)['attempts'][0]['common'])
        rows = trial()
        rows[1]['eye_age_s'] = .12
        rows[2]['eye_age_s'] = .07
        rows[3].update(eye_time_s=rows[2]['eye_time_s'],eye_age_s=.01)
        self.assertFalse(compare(SESSION,rows)['attempts'][0]['models']['C']['valid'])
        rows = trial()
        rows[3].update(eye_time_s=rows[2]['eye_time_s'],eye_age_s=.14)
        self.assertFalse(compare(SESSION,rows)['attempts'][0]['models']['C']['valid'])
        rows = trial()
        rows[3]['wrist_source'] = 'RightController'
        self.assertFalse(compare(SESSION,rows)['attempts'][0]['models']['D']['valid'])

    def test_common_includes_tracked_misses_and_abstentions(self):
        misses = trial()
        for s in misses[1:-1]:
            s.update(eye=0,wrist=3)
        untracked = trial(2)
        untracked[-2].update(eye=-1)
        result = compare(SESSION, misses+untracked+trial(3,0)+trial(4)[:-1])
        self.assertEqual(result['all_trials']['total'],4)
        self.assertEqual(result['all_trials']['unconfirmed'],2)
        self.assertEqual(result['common']['total'],1)
        self.assertEqual(result['common']['models']['D']['abstained'],1)
        self.assertIsNone(result['common']['models']['C']['accuracy_scored'])
        self.assertEqual(result['attempts'][-1]['reason'],'missing_end')

    def test_free_cup_and_pad_share_attempt_but_never_supply_a_cue(self):
        cup = [dict(r,stage='cup') for r in trial(cue=0)]
        cup[-1].update(reason='confirmed',assist='SimulatedMouse')
        pad = [dict(r,stage='pad',attempt=1) for r in trial(2,selected=2,cue=0)]
        pad[-1].update(reason='confirmed',assist='OpenXREye')
        late = dict(cup[1],frame=350,unity_time_s=3.5)
        data = compare(SESSION,cup+pad[:1]+[late]+pad[1:])
        self.assertEqual(data['excluded_late_samples'],1)
        self.assertEqual(data['all_trials']['free_confirmed'],2)
        self.assertEqual(data['all_trials']['wrong_choice'],0)
        self.assertEqual(data['all_trials']['followed_cue'],0)
        self.assertEqual(data['all_trials']['models']['C']['scored'],0)
        self.assertEqual(data['by_stage']['pad']['confirmed'],1)
        self.assertTrue(all(a['compliant'] is None for a in data['attempts']))
        self.assertIn('杯垫 1 次','\n'.join(report(data)))
        with self.assertRaises(ValueError):
            compare(SESSION,pad)
        with self.assertRaises(ValueError):
            compare(SESSION,trial()+pad)

    def test_reject_mixed_ids_and_inverted_clocks(self):
        for altered in (dict(attempt=2),dict(trial_id='wrong'),dict(frame=1),dict(unity_time_s=float('nan'))):
            rows = trial()
            rows[2].update(altered)
            with self.assertRaises(ValueError):
                compare(SESSION,rows)


if __name__ == '__main__':
    unittest.main()
