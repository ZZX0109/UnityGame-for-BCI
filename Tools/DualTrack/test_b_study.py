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

    def test_transport_changes_only_synthetic_horizontal_command(self):
        from .b_assist import transport
        frames=tuple(trial_input('soft',1.,4213,True))
        changed=transport(frames)
        self.assertNotEqual(freeze(frames)['hash'],freeze(changed)['hash'])
        for f,g in zip(frames,changed):
            self.assertEqual(f,replace(g,wrist=(f.wrist[0],*g.wrist[1:])))
            if f.ms<=2000 or f.ms>=2925:self.assertEqual(f,g)
        self.assertGreater(changed[85].wrist[0],frames[85].wrist[0])
        self.assertLess(changed[112].wrist[0],frames[112].wrist[0])
        for bad in (frames[:-1],(replace(frames[0],origin='manual-replay'),*frames[1:])):
            with self.assertRaises(ValueError):transport(bad)

    def test_observed_slip_happened_without_assistance_or_missing_pads(self):
        from .experiment import run
        for seed in (4213,4216):
            frames=tuple(trial_input('soft',1.,seed,True))
            data=run(frames,'R','need_observed',1.,'soft',seed=seed,grip='opposed')
            self.assertEqual(data['summary']['assist_ms'],0)
            penultimate,last=data['frames'][-2:]
            self.assertEqual((last['ms'],last['pads'],last['fault']),(2550,31,'lost_support'))
            self.assertLess(penultimate['slip_m'],.004)
            self.assertGreater(last['slip_m'],.004)
