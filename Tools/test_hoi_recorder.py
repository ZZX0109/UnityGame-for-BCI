"""Counterexamples for the measured HOI recorder. No hardware data."""
import json
import tempfile
import unittest
from pathlib import Path
from hoi_metrics import paired_command_costs,run,skin_intervals,step_costs,render_intervals
from hoi_task_events import inspect


class RecorderTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.path=Path(tmp.name)

    def test_overrun_uses_local_budget_and_keeps_ties(self):
        rows=[dict(kind='step_cost',step=i,armMs=a,manualMs=b,observerMs=c)
              for i,(a,b,c) in enumerate([(18,2,0),(10,11,1),(8,8,0),(22,7,0)])]
        m=step_costs(rows,{0:.02,1:.02,2:.01,3:None})
        self.assertEqual(m['overrun_largest_phase'],{'manual':1,'arm+manual':1})
        self.assertEqual(m['worst_overrun']['step'],2)
        self.assertEqual(m['worst_overrun']['over_ms'],6)
        self.assertEqual(m['over_dt_steps'],2)

    def test_commands_aligned_with_unequal_dwell(self):
        def trial(commands):
            for i,cmd in enumerate(commands):
                yield dict(kind='input',step=i,source='fixture',targets=[404],origin={},left=True,right=True,
                           dt=.02,input=dict(target=cmd,savedAtUtc=i))
                yield dict(kind='step_cost',step=i,armMs=i,manualMs=2,observerMs=0)
        a=list(trial([1,1,2,1]))
        b=list(trial([1,2,2,1]))
        p=paired_command_costs(a,b)
        self.assertEqual(p['before']['timed_steps'],3)
        self.assertEqual(p['after']['unmatched_steps'],1)
        with self.assertRaises(ValueError): paired_command_costs(a,b[:-1])
        with self.assertRaises(ValueError): paired_command_costs(a,trial([5]))
        with self.assertRaises(ValueError): paired_command_costs(a,b+[b[-1]])

    def emit(self,*records):
        with (self.path/'events.ndjson').open('w',encoding='utf8') as stream:
            for rec in records:
                stream.write(json.dumps(rec,separators=(',',':'))+'\n')

    def test_render_gaps_are_not_hitches(self):
        a=dict(kind="render",frame=5,t=1.,step=10)
        b=dict(a,frame=6,t=1.01)
        c=dict(a,frame=7,t=1.04,step=12)
        d=dict(a,frame=9,t=1.30,step=14)
        out=render_intervals([a,b,c,d])
        self.assertEqual(out['late_intervals'],2)
        self.assertEqual(out['missing_render_frames'],1)
        self.assertEqual(out['late_with_physics_n'],1)
        self.assertEqual(out['late_with_physics_ms_p95'],30)
        self.assertEqual(out['late_over_20ms_wall_pct'],75)
        self.assertEqual(render_intervals([])['late_ms_p95'],'N/A')
        for invalid in (a,dict(b,t=.1),dict(b,t=float('nan')),dict(b,step=9)):
            with self.assertRaises(ValueError): render_intervals([a,invalid])

    def test_capture_cost_does_not_count_as_an_extra_render(self):
        a=dict(kind="render",frame=1,t=1,step=3)
        shot=dict(kind="capture_cost",begin=1.002,end=1.04,meshMs=6)
        b=dict(a,frame=2,t=1.05,step=4)
        c=dict(a,frame=3,t=1.09,step=6)
        stats=render_intervals([a,shot,b,c])
        self.assertEqual(stats['single_step_ms_p95'],50)
        self.assertEqual(stats['catchup_ms_p95'],40)
        self.assertEqual(stats['capture_images_ms_p95'],32)
        self.assertEqual(stats['capture_count'],1)
        self.assertEqual(render_intervals([a,b])['capture_ms_p95'],'N/A')
        for bad in (dict(shot,end=0),dict(shot,meshMs=40),dict(shot,begin=float('nan'))):
            with self.assertRaises(ValueError): render_intervals([bad])

    def test_costs_pair_only_same_physics_step(self):
        dt={7:.020,8:.015,9:.020}
        a=dict(kind="step_cost",step=7,armMs=2,manualMs=15,observerMs=1)
        b=dict(a,step=8,armMs=7,manualMs=6,observerMs=3)
        costs=step_costs([a,b],dt)
        self.assertEqual(costs["active_ms_p95"],18)
        self.assertEqual(costs["untimed_steps"],1)
        self.assertEqual(costs["over_dt_steps"],1)
        self.assertEqual(step_costs([],dt)["active_ms_p95"],"N/A")
        for bad in (a,dict(a,step=6),dict(b,armMs=-1),dict(b,observerMs=float("nan"))):
            with self.assertRaises(ValueError): step_costs([a,bad],dt)

    def test_host_age(self):
        skin=dict(kind='skin',id=612,hand=0,source='SyntheticDesktop',valid=False)
        event=dict(RecordKind='grasp_transition',Hand=0,ObjectId=612,SourceType='MANUAL',
                   HasSourceObservation=True,GraspTransition='GraspCancelled',FixedStepIndex=12,
                   SourceTimestamp=10.0,DecisionTime=10.253)
        self.emit(skin,event,dict(event,FixedStepIndex=13,DecisionTime=10.25),
                  dict(event,FixedStepIndex=14,SourceType='REPLAY'))
        row=next(run(self.path))
        self.assertEqual(row['decision_n'],2)
        self.assertEqual(row['decision_ms_max'],253)
        self.assertEqual(row['cancellations_over_250ms'],'[12]')
        self.assertEqual(row['manual_ms_p95'],'N/A')
        self.emit(skin,dict(event,DecisionTime=9.0))
        with self.assertRaises(ValueError): next(run(self.path))

    def test_held_metrics_exclude_unowned_partial_and_missing_angles(self):
        rows=[dict(epoch=1,step=i,digit=d,gap=0,valid=True,minimumFullSkinM=-i*.00025,
                   held=i!=3,angularErrorDeg=i*.5)
              for i in (1,2,3,4) for d in range(5)]
        metrics=skin_intervals(rows[:-1])
        self.assertEqual(metrics["held_complete_steps"],2)
        self.assertEqual(metrics["held_depth_mm_max"],.5)
        self.assertEqual(metrics["held_over_035mm_steps"],1)
        self.assertEqual(metrics["held_angle_deg_p95"],1)
        for row in rows: del row["angularErrorDeg"]
        self.assertEqual(skin_intervals(rows)["held_angle_deg_max"],"N/A")

    def test_held_depth_episode_splits_on_release_epoch_and_bad_sample(self):
        rows=[dict(epoch=int(i>=6),step=i,digit=d,gap=0.,valid=i!=3,held=i!=7,
                   minimumFullSkinM=-.0008 if i!=8 else -.0003)
              for i in range(12) for d in range(5)]
        result=skin_intervals(rows)
        self.assertEqual(result['held_over_035mm_steps'],9)
        self.assertEqual(result['longest_held_over_035mm'],dict(epoch=0,first=0,last=2,steps=3))
        rows[1]['held']=False
        with self.assertRaisesRegex(ValueError,'inconsistent held'): skin_intervals(rows)

    def test_palm_can_cross_while_digits_are_clear(self):
        rows=[dict(epoch=epoch,step=step,digit=d,gap=.01,valid=True,minimumFullSkinM=-.0015)
              for epoch,step in [(1,2),(1,3),(1,5),(2,6),(2,7),(2,8)] for d in range(5)]
        rows[1]["gap"]=-.0005
        rows[20]["valid"]=False
        result=skin_intervals(rows)
        self.assertEqual(result["intersecting_steps"],5)
        self.assertEqual(result["intersecting_fixed_s"],"N/A")
        self.assertEqual(skin_intervals(rows,{2:.02,3:.01,5:.01,6:.02,8:.02})["intersecting_fixed_s"],.08)
        self.assertEqual(result["without_digit_proximity_steps"],4)
        self.assertEqual(result["longest_intersection_steps"],2)
        self.assertEqual(result["incomplete_skin_steps"],1)
        self.assertEqual(result["closest_digit_at_peak_mm"],-.5)
        self.assertEqual(skin_intervals(rows[:4])["intersecting_steps"],"N/A")
        with self.assertRaisesRegex(ValueError,"duplicate"): skin_intervals(rows+rows[:1])
        rows[2]["minimumFullSkinM"]=0
        with self.assertRaisesRegex(ValueError,"inconsistent"): skin_intervals(rows)

    def test_measure_blocked_volume_and_score_without_backfilling_history(self):
        row=dict(kind="task",task="PourMilk",step=20,poured=False,receivedL=0,spillL=0,
                 twoSupports=False,turns=0,depthM=0,status="empty")
        self.emit(row)
        self.assertEqual(inspect(self.path)["pour_blocked_steps"],"N/A")
        first=dict(row,pourBlocked=False)
        self.emit(first,dict(first,step=21,pourBlocked=True,receivedL=.01),
                  dict(first,step=22,pourBlocked=True,receivedL=.01,poured=True),
                  dict(first,step=23,pourBlocked=True,receivedL=.01,poured=True))
        self.assertEqual(inspect(self.path)["pour_blocked_steps"],3)
        self.assertEqual(inspect(self.path)["flow_or_credit_when_blocked"],2)
        self.assertEqual(inspect(self.path)["stream_blocked_steps"],"N/A")
        self.emit(dict(first,streamBlocked=False),dict(first,step=21,pourBlocked=True,streamBlocked=True))
        self.assertEqual(inspect(self.path)["stream_blocked_steps"],1)
        self.assertEqual(inspect(self.path)["flow_or_credit_when_blocked"],0)

    def test_cancellation_witness_matches_hand_object_and_step(self):
        skin=dict(kind='skin',id=602,hand=1,source='SyntheticDesktop',valid=False)
        loss=dict(RecordKind='grasp_transition',Hand=1,ObjectId=602,
                  GraspTransition='GraspCancelled',FixedStepIndex=2011)
        refusal=dict(loss,RecordKind='geometry',SubmissionAccepted=False,Finger=1,
                     InvalidReason='finger_without_opposing_support')
        self.emit(skin,loss,refusal,dict(refusal,Hand=0),dict(refusal,ObjectId=601),
                  dict(refusal,FixedStepIndex=2010))
        row=next(run(self.path))
        self.assertEqual(json.loads(row['cancellations_and_same_step_refusals']),
                         [[2011,[[1,'finger_without_opposing_support']]]])

    def test_discontinuous_task(self):
        self.emit(dict(kind='task',step=42),dict(kind='task',step=44))
        with self.assertRaisesRegex(ValueError,'discontinuous'): inspect(self.path)

    def test_mixed_input_sources(self):
        row=dict(kind='skin',digit=0,hand=1,id=612,step=1,held=False)
        self.emit(dict(kind='task',step=1,task='CapPen',inserted=False,twoSupports=False),
                  dict(row,source='SyntheticDesktop'),dict(row,source='XR'))
        with self.assertRaisesRegex(ValueError,'mixed sources'): inspect(self.path)


if __name__=='__main__':
    unittest.main()
