import unittest
from dataclasses import replace
from .b_assist import step_comparison, trial_input, TimedPatient, script, pose
from .b_fit import dynamic, nominal, cell, MECH, configurations, POSES, GRID
from .common import freeze


class StudyTests(unittest.TestCase):
    def test_actual_time(self):
        events=step_comparison()
        self.assertEqual([r['first_ms'] for r in events if r['policy']=='need_time'],[50,50,60])
        self.assertEqual([r['first_ms'] for r in events if r['policy']=='need'],[25,50,None])

    def test_input_not_repeated(self):
        hashes={freeze(tuple(trial_input('cup',.55,s,False)))['hash'] for s in range(301,311)}
        self.assertEqual(len(hashes),10)

    def test_withdraw_and_fault_cancel(self):
        for changes in [dict(command='OPEN'),dict(valid=False),dict(conflict=True),
                        dict(decision=False),dict(confirmed=False)]:
            p=TimedPatient([0.,0.,0.],.35)
            f=replace(next(script()),wrist=(.01,0,0),controls=pose(.7),command='CLOSE')
            for i in range(9):
                cmd=p.step(f,.01)
            self.assertGreater(max(cmd[3]),0)
            self.assertEqual(p.step(replace(f,**changes),.01)[3],[0.]*8)

    def test_adaptive_and_extreme(self):
        self.assertEqual(len(GRID)*len(POSES)*len(list(configurations()))*len(MECH),2106)
        for m in configurations():
            self.assertTrue(cell(replace(m,mount=(0.,0.,0.)),'link',pose(.5))['clash'])
        data,report=dynamic(nominal(m,'tendon'),'tendon','turn',True)
        self.assertGreater(len(data),9)
        self.assertEqual(min(r['clearance_mm'] for r in data),report['clearance_mm'])
        self.assertEqual(report['refined_min_mm'],sorted(report['refined_min_mm'],reverse=True))


    def test_rate_counterexample_and_held_losses(self):
        from .experiment import run
        for strength,kind,seed,expected in [(.35,'cup',1721,True),(.55,'cup',3101,True),
                                            (1.,'soft',4213,False),(1.,'soft',4216,False)]:
            frames=tuple(trial_input(kind,strength,seed,kind=='soft'))
            def evaluate(policy):
                return run(frames,'R',policy,strength,kind,seed=seed,grip='opposed')['summary']
            ref=evaluate('need_time')
            obs=evaluate('need_observed')
            for k in ('reason','first_ms','completed','input_hash'):
                self.assertEqual(ref[k],obs[k])
            self.assertEqual(obs['completed'],expected)
            if not expected:
                self.assertEqual((obs['first_ms'],obs['reason']),(2550,'lost_support'))
            if strength==.55:self.assertLess(obs['assist_ms'],ref['assist_ms'])
            if strength==.35:self.assertEqual(evaluate('need_economy')['reason'],'early_release')

    def test_observation_clears_on_withdrawal(self):
        f=replace(next(script()),wrist=(.01,0,0),controls=pose(.5),command='CLOSE')
        model=TimedPatient([0.,0.,0.],.35,observe=True)
        for dt in (.005,.01,.02,.005,.01,.01):
            sample=model.step(f,dt)
        self.assertGreater(max(sample[3]),0.)
        self.assertEqual(model.step(replace(f,command='OPEN'),.01)[3],[0.]*8)
