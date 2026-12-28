"""Synthetic checks for the historical comparison. No empirical outcomes are encoded here."""
import importlib.util
import unittest

READY = all(importlib.util.find_spec(k) for k in ("mne","numpy","scipy","sklearn"))
if READY:
    import numpy as np
    from Tools.R3A.direction_eval import protect_cue, protect_trace, score_cue, ORIGINAL
    from Tools.R3A.direction_features import band_features, DEV, NEW
    from Tools.R3A import direction_models as m
    from Tools.R3A.personal import old


@unittest.skipUnless(READY, "scientific dependencies required")
class Direction(unittest.TestCase):
    def test_no_class_exchange(self):
        src = dict(open_tp=6,close_tp=5,correct=17,cross=5,rest_active=4)
        for bad in (dict(open_tp=5,close_tp=7),dict(open_tp=8,close_tp=4),
                    dict(cross=6),dict(rest_active=5)):
            self.assertFalse(protect_cue(dict(src,**bad),src))
        self.assertTrue(protect_cue(dict(src,open_tp=7),src))

    def test_no_silent_or_latched_success(self):
        src = dict(OPEN_hit=5,CLOSE_hit=7,correct_start=6,opposite=4,entries=5,
                   rest_hops=14,rest_trials_active=7)
        for bad in (dict(OPEN_hit=4,CLOSE_hit=10), dict(CLOSE_hit=6,OPEN_hit=8),
                    dict(correct_start=4),dict(opposite=6),dict(rest_hops=15),
                    dict(rest_trials_active=8)):
            self.assertFalse(protect_trace(dict(src,entries=2,**bad),src))

    def test_no_future(self):
        x = np.random.default_rng(3).dirichlet(np.ones(3),80)
        for mode in ("single","support","weak","double","open_only","close_only"):
            np.testing.assert_array_equal(m.decide(x[:19],.5,mode),m.decide(x,.5,mode)[:19])

    def test_new_run_has_no_old_evidence(self):
        x = np.array([[.25,.65,.10],[.1,.7,.2],[.1,.1,.8]])
        self.assertEqual(m.decide(x,.6,"support").tolist(),[3,1,2])
        self.assertEqual(m.decide(x[1:],.6,"support").tolist(),[3,2])
        with self.assertRaises(ValueError):
            m.decide(np.array([[0.,np.nan,1.]]))

    def test_covariance_inverse(self):
        x = np.random.default_rng(88).normal(size=(12,21,128))
        log,_ = band_features(x)
        recovered = m.covariance(np.column_stack((log,log)))
        xc = x-x.mean(-1,keepdims=True)
        mat = xc @ xc.transpose(0,2,1)
        target = .9*mat/np.trace(mat,axis1=1,axis2=2)[:,None,None]+.1*np.eye(21)/21
        np.testing.assert_allclose(recovered[:,0],target,atol=1e-10)
        proj = m.projection(recovered,np.array(m.LABELS*4))
        self.assertTrue(np.isfinite(m.project(recovered,proj)).all())

    def test_transfer_independent_of_other_rows(self):
        rng = np.random.default_rng(14)
        x = dict(erp=rng.normal(size=(21,168)),power=rng.normal(size=(21,42)))
        np.testing.assert_array_equal(m.invariant(x)[0],m.invariant({k:a[:1] for k,a in x.items()})[0])
        self.assertFalse(set(NEW)&set(DEV))

    def test_pair_respects_rest_and_rejection(self):
        trials = [old.gdf.Trial(str(i),i,"OPEN") for i in range(3)]
        scores = dict(expert=np.array([[.05,.85,.1]]*3),
                      tangent=np.array([[.8,.15,.05],[.1,.1,.8],[.5,.3,.2]]))
        packets = [(trials,scores,None,None,None)]
        self.assertEqual([r["command"] for r in score_cue(packets,ORIGINAL)],["CLOSE","REST","REJECT"])
        self.assertEqual([r["command"] for r in score_cue(packets,("resolve_tangent",.6,"single"))],
                         ["OPEN","REST","REJECT"])

    def test_pooled_rejects_bad_or_stale_direction(self):
        from Tools.R3A.direction_cohort import stable
        rows = np.array([[.46,.24,.30],[.46,.24,.30],[.24,.46,.30],[.05,.80,.15],[.34,.24,.42]])
        self.assertEqual(stable(rows,.45,.55).tolist(), [3,0,3,1,3])
        self.assertEqual(stable(rows[1:],.45,.55)[0],3)
        with self.assertRaises(ValueError):
            stable(rows,.55,.45)

    def test_population_requires_strict_rest_reduction(self):
        from Tools.R3A.direction_cohort import population_gate
        r = dict(OPEN_hit=5,CLOSE_hit=8,correct_start=9,opposite=4,entries=3,rest_hops=14)
        self.assertFalse(population_gate(r,r))
        self.assertTrue(population_gate(dict(r, entries=2),r))
        self.assertFalse(population_gate(dict(r,entries=1,CLOSE_hit=7,OPEN_hit=10),r))

    def test_donor_only_output(self):
        from Tools.R3A.direction_cohort import INITIAL, REPLICATION
        self.assertFalse(set(INITIAL)&set(REPLICATION))
        rng=np.random.default_rng(77)
        train=dict(erp=rng.normal(size=(36,168)),power=rng.normal(size=(36,42)))
        clf=m.logistic(m.invariant(train),np.array(m.LABELS*12))
        z=m.invariant(train)
        np.testing.assert_allclose(clf.predict_proba(z[:1]),clf.predict_proba(z)[:1],atol=1e-12)

    def test_rolling_features_use_no_future_samples(self):
        from Tools.R3A.hop_features import features, CAL, FINAL
        self.assertFalse(set(CAL)&set(FINAL))
        x=np.random.default_rng(152).normal(size=(5,2400))
        full=features(x,np.array([1024,1751,2400]))
        early=features(x[:,:1751],np.array([1024,1751]))
        for key,v in full.items():
            np.testing.assert_allclose(v[:2],early[key],atol=1e-10)

    def test_smoothing_resets_and_preserves_prefix(self):
        from Tools.R3A.hop_eval import smooth
        x=np.array([[1.,0.,0.],[0.,1.,0.],[0.,0.,1.]])
        np.testing.assert_allclose(smooth(x,.45)[:2],smooth(x[:2],.45))
        np.testing.assert_allclose(smooth(x[1:],.45)[0],[0.,.55,0.])
        with self.assertRaises(ValueError):
            smooth(x,np.nan)

    def test_onset_count_includes_previous_decision_context(self):
        from Tools.R3A.hop_eval import stream_rows
        from Tools.R3A.personal import HOP
        trials=[old.gdf.Trial("r",8*HOP,"REST")]
        # Two equal weak scores before the interval support the preceding output.
        z=np.array([[.48,.3,.22]]*11)
        grid=np.arange(8,19)*HOP
        result=stream_rows([(trials,None,grid,dict(z=z),None)],("z",.4,.55))[0]
        self.assertEqual((result["active"],result["entries"],result["carry_in"]),(8,0,True))
        z[1]=[0,0,1]
        changed=stream_rows([(trials,None,grid,dict(z=z),None)],("z",.4,.55))[0]
        self.assertEqual((changed["active"],changed["entries"]),(8,1))

    def test_better_rest_cannot_buy_direction_loss(self):
        from Tools.R3A.hop_eval import passes
        c=dict(open_tp=4,close_tp=5,correct=14,cross=3,rest_active=5,direct=9)
        t=dict(OPEN_hit=5,CLOSE_hit=6,correct_start=8,opposite=3,entries=6,
               rest_hops=7,rest_trials_active=5,clean_hits=8)
        baseline=dict(cue=c,trace=t)
        updated=dict(cue=dict(c,rest_active=4),trace=dict(t,entries=4))
        self.assertTrue(passes(updated,baseline))
        for key in ("OPEN_hit","CLOSE_hit","clean_hits"):
            self.assertFalse(passes(dict(updated,trace=dict(updated["trace"],**{key:0})),baseline))
        for key in ("open_tp","close_tp","direct"):
            self.assertFalse(passes(dict(updated,cue=dict(updated["cue"],**{key:0})),baseline))

    def test_paired_direction_loss_matches_by_trial(self):
        from Tools.R3A.hop_report import changes
        before=dict(subject="2",trial="009-001",actual="OPEN",model="previous",hit="True",
                    opposite="False",commands="OPEN")
        after=dict(before,model="aligned",hit="False",opposite="True",commands="CLOSE")
        result=changes([after,before])
        self.assertEqual((result[0]["change"],result[0]["missed_as"]),("lost","opposite"))
        with self.assertRaises(ValueError):
            changes([before,dict(after,actual="CLOSE")])
