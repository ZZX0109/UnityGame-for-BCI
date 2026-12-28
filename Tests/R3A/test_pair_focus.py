"""Focused synthetic invariants, independent of the published files."""
import importlib.util
import unittest

READY=all(importlib.util.find_spec(k) for k in ("mne","numpy","scipy","sklearn"))
if READY:
    import numpy as np
    from Tools.R3A import pair_eval as pe
    from Tools.R3A import pair_models as m
    from Tools.R3A import pair_signals as signals
    from Tools.R3A import pair_grid as grid
    from Tools.R3A import pair_policy as pol


@unittest.skipUnless(READY,"scientific dependencies required")
class Focus(unittest.TestCase):
    def test_only_repeat_after_ambiguous_gap_is_blocked(self):
        from Tools.R3A.pair_repeat import one_shot
        raw=np.array([0,3,0,0,1,2,1,3,3,1])
        rest=np.array([.1,.28,.1,.1,.1,.7,.1,.2,.2,.1])
        self.assertEqual(one_shot(raw,rest).tolist(),[0,3,3,3,1,2,1,3,3,1])
        np.testing.assert_array_equal(raw,[0,3,0,0,1,2,1,3,3,1])
        np.testing.assert_array_equal(one_shot(raw[:4],rest[:4]),one_shot(raw,rest)[:4])
        rest[1]=.3
        np.testing.assert_array_equal(one_shot(raw,rest),raw)
        rest[1]=np.nan
        with self.assertRaises(ValueError):
            one_shot(raw,rest)

    def test_no_future_sample(self):
        x=np.random.default_rng(212).normal(size=(61,2300))
        before=signals.extract(x[:,:1800],np.array([1024,1800]))
        x[:,1800:]*=100
        after=signals.extract(x,np.array([1024,1800,2300]))
        for name in before:
            np.testing.assert_allclose(before[name],after[name][:2],rtol=1e-5,atol=1e-7)

    def test_stack_excludes_early_control(self):
        rng=np.random.default_rng(14)
        x=rng.normal(size=(90,m.N,2))
        f=m.Stack(x,np.tile([0,1,2],30))
        pred=f.predict(x)["stack"]
        x[:,m.BASE.index("onset")]*=-100
        np.testing.assert_allclose(pred,f.predict(x)["stack"])
        np.testing.assert_allclose(pred.sum(1),1)

    def test_donor_rejects_self(self):
        rng=np.random.default_rng(150)
        templates=(rng.normal(size=(3,5,8)),rng.normal(size=(3,5,8)),np.eye(5))
        a=m.Donor({1:[templates],2:[templates]},1)
        b=m.Donor({1:[tuple(x*100 for x in templates)],2:[templates]},1)
        for left,right in zip(a.models,b.models):
            np.testing.assert_array_equal(left,right)

    def test_training_only_center(self):
        rng=np.random.default_rng(25)
        x=rng.normal(size=(10,7))
        y=rng.normal(size=(5,7))
        _,f=m.centered(x,y,True)
        y[-1]*=100
        _,g=m.centered(x,y,True)
        np.testing.assert_array_equal(f[:-1],g[:-1])

    def test_no_activity_invention(self):
        rng=np.random.default_rng(13)
        scores={k:rng.dirichlet([1,1,1],200) for k in ("aligned","old_spatial","late")}
        base=pol.baseline(scores)
        new=pol.fused_stream(scores)
        self.assertTrue(np.all(new[base>=2]==base[base>=2]))
        np.testing.assert_array_equal(pol.fused_stream({k:v[:80] for k,v in scores.items()}),new[:80])
        np.testing.assert_array_equal(pol.fused_stream(scores,False,False),base)

    def test_hold_is_not_an_entry(self):
        y=np.array([2,2,1,0])
        cmd=np.array([[0]*9,[2]+[0]*8,[2,1,0]+[2]*6,[2,0]+[2]*7])
        stats=grid.trace(y,cmd)
        self.assertEqual((stats["entries"],stats["hops"],stats["clean"],stats["opposite"]),(1,16,1,1))

    def test_movement_guard(self):
        t=dict(OPEN_hit=8,CLOSE_hit=7,correct_start=12,opposite=3,entries=5,rest_hops=15,
               rest_trials_active=4,OPEN_clean=6,CLOSE_clean=4)
        c=dict(correct=25,open_tp=6,close_tp=8,cross=7,direct=14,rest_active=6)
        base=dict(cue=c,trace=t)
        new=dict(cue=dict(c,cross=5,rest_active=4),trace=dict(t,entries=4))
        self.assertTrue(all(pe.protect(new,base).values()))
        for mode,keys in [("cue",("open_tp","close_tp","direct")),
                          ("trace",("OPEN_clean","CLOSE_clean","OPEN_hit","CLOSE_hit","correct_start"))]:
            for k in keys:
                bad={**new,mode:{**new[mode],k:0}}
                self.assertFalse(pe.protect(bad,base)[mode])
