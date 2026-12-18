import unittest
from validate_labels import score

def frame(step, owner=0, **changes):
    row=dict(schema='tracked-training/1',attempt=1,mode=4,step=step,id=610,owner=owner,
             secondHolder=1 if owner==0 else -1,leftPairs=1,rightPairs=1,support=3 if owner==0 else 0,
             observedAt=step*.02,scorePaused=False,fresh=True,trackedLeft=True,trackedRight=True)
    return {**row,**changes}

def label(step, held=1, **changes):
    return dict(attempt=1,mode=4,step=step,id=610,holder=2 if held else -1,held=held,**changes)

class Evaluation(unittest.TestCase):
    def test_proxy_runs_do_not_join_across_hands_objects_or_lost_tracking(self):
        from audit_task import audit
        def sample(k,obj=610,**gaps):
            return frame(k,id=obj,physicsDt=.02,anchorDriftMm=0,**gaps)
        rows=[sample(1,leftGapMm=-1),sample(2,rightGapMm=-2),
              sample(3,611,rightGapMm=-3),sample(4,leftGapMm=-4,leftDigitMm=[-4,-2,9999,9999,9999]),
              sample(5,leftGapMm=-8,trackedLeft=False),sample(6,leftGapMm=-3)]
        trial=audit(rows)['trials'][0]
        self.assertEqual(trial['longest_any_proxy_overlap_ms'],120)
        pairs=trial['proxy_overlaps']
        self.assertEqual([(r['id'],r['side'],r['peak_mm'],r['peak_step']) for r in pairs],
                         [(610,'left',4,4),(610,'right',2,2),(611,'right',3,3)])
        self.assertTrue(all(r['longest_ms']==20 for r in pairs))
        self.assertEqual(pairs[0]['peak_digit_gaps_mm'],[-4,-2,None,None,None])
        self.assertIsNone(pairs[1]['peak_digit_gaps_mm'])
        del rows[0]['physicsDt']
        pairs=audit(rows)['trials'][0]['proxy_overlaps']
        self.assertIsNone(pairs[0]['longest_ms'])
        self.assertEqual(pairs[1]['longest_ms'],20)

    def test_knife_display_and_solve_require_the_same_pose(self):
        from audit_task import audit
        row=frame(7,owner=1,id=605,mode=1,epoch=2,anchorDriftMm=1.,rightGapMm=-6.,
                  rightSequence=9,dynamicSequence=11,support=3)
        solve=dict(schema='tracked-knife/1',attempt=1,id=605,step=7,
                   rightSequence=9,epoch=2,beforeMm=-6.,afterMm=-4.)
        skin=dict(schema='knife-skin/1',attempt=1,id=605,hand=1,epoch=2,frame=15,
                  dynamicSequence=11,sequence=9,lastPhysicsStep=7,vertices=100,bladeMm=5.,handleMm=-.2)
        k=audit([row,solve,skin,dict(skin,frame=16,sequence=10)])['trials'][0]['knife']
        self.assertEqual(k['incoming']['below_minus_4_5_mm'],1)
        self.assertEqual(k['solved']['below_minus_4_5_mm'],0)
        self.assertEqual([x['same_sample_step'] for x in k['visible_vertices']],[7,None])
        for bad in (dict(epoch=1),dict(id=604),dict(rightSequence=12),dict(beforeMm=0),dict(afterMm=float('nan'))):
            with self.assertRaises(ValueError): audit([row,{**solve,**bad}])
        with self.assertRaises(ValueError): audit([row,solve,solve])

    def test_second_holder(self):
        for missing in (dict(secondHolder=-1),dict(rightPairs=0),dict(secondHolder=0)):
            r=score([frame(1,**missing)],[label(1)])
            self.assertEqual(r['counts']['fn'],1)
            self.assertEqual(r['counts']['tp'],0)

    def test_latency(self):
        r=score([frame(1,-1),frame(2),frame(3),frame(4,-1)],
                [label(2,visible_contact_step='1'),label(4,0,visible_release_step='3')])
        self.assertEqual((r['acquire_p95_ms'],r['release_p95_ms']),(20,20))

    def test_loss_is_not_active_release(self):
        for loss in (dict(trackedRight=False),dict(releaseReason='tracking_lost'),dict(fresh=False)):
            r=score([frame(1),frame(2,-1,**loss)],[label(2,0,visible_release_step='2')])
            self.assertEqual(r['missed_releases'],1)
            self.assertIsNone(r['release_p95_ms'])

    def test_opposite_hand_counts_steps_not_objects(self):
        from audit_task import audit
        rows=[frame(i,mode=0,id=obj,anchorDriftMm=0,spilledMl=0) for i in (1,2) for obj in (601,602)]
        self.assertIsNone(audit(rows)['trials'][0]['opposite_hand_blocked_steps'])
        for r in rows:
            r.update(oppositeHandBlocked=r['step']==2,scorePaused=r['step']==2)
        trial=audit(rows)['trials'][0]
        self.assertEqual(trial['opposite_hand_blocked_steps'],1)
        self.assertEqual(trial['violations'],[])
        rows[2].update(spilledMl=4.4)
        rows[3].update(flowing=True)
        self.assertEqual(audit(rows)['trials'][0]['violations'],
                         [['spilledMl',2],['opposite_hand_during_pour',2,602],
                          ['inconsistent_pour_state',2,602]])

    def test_one_fresh_hand_cannot_sustain_or_validate_pour(self):
        from audit_task import audit
        for lost in ('trackedLeft','trackedRight'):
            rows=[frame(i,mode=0,id=obj,anchorDriftMm=0,receivedMl=140.8,flowing=i==1,
                        scorePaused=i==2,**{lost:i!=2}) for i in (1,2,3) for obj in (601,602)]
            trial=audit(rows)['trials'][0]
            self.assertEqual((trial['missing_hand_pour_steps'],trial['violations']),(1,[]))
            for r in rows[2:4]:
                r.update(flowing=True,scorePaused=False)
            for r in rows[4:]:
                r.update(success=True)
            self.assertEqual(audit(rows)['trials'][0]['violations'],
                             [['activity_on_missing_hand',2],['score_after_hand_loss',3]])
            del rows[0][lost]
            self.assertIsNone(audit(rows)['trials'][0]['missing_hand_pour_steps'])

    def test_paused_pour_separates_support_from_scoring(self):
        from audit_task import audit
        rows=[frame(i,h,id=601+h,mode=0,secondHolder=-1,anchorDriftMm=0,scorePaused=True,
                    stale=False,grip='Held',support=3,left=3,right=3,crossLeft=0,crossRight=0)
              for i in range(1,7) for h in (0,1)]
        rows[2]['trackedLeft']=rows[3]['trackedLeft']=False
        rows[5]['rightPairs']=0
        rows[6]['grip']='Recovering'
        rows[6]['support']=0
        rows[7]['crossRight']=1
        rows[8]['fresh']=False
        rows[9]['fresh']=False
        rows.pop()
        trial=audit(rows)['trials'][0]
        self.assertEqual(trial['paused_pour_support'],
                         dict(both=1,jug_only=1,cup_only=1,neither=1,unobserved=2))
        self.assertFalse(trial['task_success'])
        self.assertEqual(trial['violations'],[])
        del rows[0]['leftPairs']
        self.assertIsNone(audit(rows)['trials'][0]['paused_pour_support'])

    def test_stream_guard_is_distinct_from_opposite_hand(self):
        from audit_task import audit
        rows=[frame(i,mode=0,id=obj,anchorDriftMm=0,validFlowSeconds=0,oppositeHandBlocked=False,
                    streamBlocked=i==2,scorePaused=i==2) for i in (1,2) for obj in (601,602)]
        t=audit(rows)['trials'][0]
        self.assertEqual((t['opposite_hand_blocked_steps'],t['stream_blocked_steps'],t['violations']),(0,1,[]))
        rows[2].update(validFlowSeconds=.02)
        rows[3].update(flowing=True)
        self.assertEqual(audit(rows)['trials'][0]['violations'],
                         [['validFlowSeconds',2],['stream_occluded_during_pour',2,602],
                          ['inconsistent_pour_state',2,602]])
        del rows[0]['streamBlocked']
        self.assertIsNone(audit(rows)['trials'][0]['stream_blocked_steps'])

    def test_dynamic_clock_does_not_count_reused_samples_as_new(self):
        from audit_task import audit
        rows=[frame(i,anchorDriftMm=0,dynamicAt=.01,fresh=i==1,
                    stale=i==3,scorePaused=i==3) for i in (1,2,3)]
        t=audit(rows)['trials'][0]
        self.assertEqual((t['stale_steps'],t['dynamic_to_fixed_n'],t['dynamic_to_fixed_ms_p95']),(1,1,10.))
        self.assertEqual(t['violations'],[])
        rows[1].update(fresh=True)
        self.assertEqual(audit(rows)['trials'][0]['dynamic_to_fixed_n'],1)
        rows[1].update(dynamicAt=.005)
        self.assertIn(['dynamic_clock_reversed',2],audit(rows)['trials'][0]['violations'])
        rows[1].update(dynamicAt=.01)
        rows[2].update(scorePaused=False)
        self.assertIn(['activity_on_stale_tracking',3],audit(rows)['trials'][0]['violations'])
        rows[2].update(stale=False)
        self.assertIn(['unmarked_old_tracking',3],audit(rows)['trials'][0]['violations'])
        rows[2].update(dynamicAt=.10)
        self.assertIn(['invalid_dynamic_clock',3],audit(rows)['trials'][0]['violations'])

    def test_interval_samples(self):
        from audit_task import audit
        rows=[frame(i,anchorDriftMm=0) for i in range(4)]
        self.assertIsNone(audit(rows[:1])['trials'][0]['fresh_interval_p95_ms'])
        self.assertEqual(audit(rows)['trials'][0]['fresh_interval_p95_ms'],20)

    def test_unknown_release_and_subsequent_owner_cannot_receive_credit(self):
        for mode,obj in ((0,601),(1,605),(2,607)):
            def sample(k,h,**kw):
                return frame(k,h,mode=mode,id=obj,secondHolder=-1,**kw)
            annotation={**label(3,0,visible_release_step='2'),'mode':mode,'id':obj}
            opened=sample(3,-1,releaseReason='opened')
            for mid in (sample(2,-1),sample(2,-1,releaseReason='unknown'),sample(2,1,support=3),
                        sample(2,-1,releaseReason='opened',stale=True)):
                r=score([sample(1,0),mid,opened],[annotation])
                self.assertEqual((r['missed_releases'],r['release_n']),(1,0))
            r=score([sample(1,0),sample(2,0),opened],[annotation])
            self.assertEqual((r['release_n'],r['release_p95_ms']),(1,20))

    def test_lost_then_fresh(self):
        for why in ('tracking_lost','host_unconfirmed','opposition_lost','spring_drift'):
            result=score([frame(1),frame(2,-1,releaseReason=why),frame(3,-1)],
                         [label(3,0,visible_release_step='2')])
            self.assertEqual(result['missed_releases'],1)

    def test_perf_no_gpu(self):
        from audit_task import audit
        rows=[frame(i,anchorDriftMm=0,physicsDt=.02,leftGapMm=-1 if i!=3 else 1,
                    trackedRight=i!=3) for i in range(1,5)]
        rows.append(dict(schema='training-perf/1',frame=10,wallMs=10,cpuMs=5,
                         gpuMs=-1,contactMs=1,contactTicks=2,gcCollections=0))
        report=audit(rows)
        self.assertIsNone(report['performance']['gpuMs']['p95'])
        self.assertEqual(report['performance']['observed_fps'],100)
        self.assertEqual(report['trials'][0]['longest_any_proxy_overlap_ms'],40)
        self.assertEqual(report['trials'][0]['fresh_step_loss_fraction']['Right'],.25)
        with self.assertRaises(ValueError):
            audit(rows+[rows[-1]])

    def test_rotating_tray_local_displacement(self):
        from inspect_sim import details
        rows=[]
        for step,(z,w,x,y) in enumerate([(0,1,1,2),(2**-.5,2**-.5,2,2)]):
            rows.append(frame(step,physicsDt=.02,success=False,steadySteps=0,trayDrop=False,
                              traySpill=False,position=dict(x=x,y=y,z=0),orientation=dict(x=0,y=0,z=z,w=w)))
            rows.append(dict(step=step,id=611,position=dict(x=x-z*z*.1,y=y+.05-z*z*.1,z=0)))
        result=details(4,rows)
        self.assertAlmostEqual(result['cup_relative_travel_mm'],0)
        self.assertEqual(result['support_s'],[.04,.04])

    def test_clock(self):
        with self.assertRaises(ValueError):
            score([frame(1),frame(2,observedAt=0.)],[label(2,visible_contact_step='1')])
