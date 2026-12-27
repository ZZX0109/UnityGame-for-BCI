"""Offline evaluation invariants. Synthetic trajectories and gaze only."""
import copy
import pytest

from .decoder import train_sim
from .evaluate import decisions, evaluate, fixture, preview


@pytest.fixture(scope="module")
def streams():
    model=train_sim()
    return fixture(model,42),fixture(model,43)


def test_label_isolation_and_calibration(streams):
    (packets,labels),cal = streams
    original=copy.deepcopy(packets)
    gaze=[(t,310) for t in range(0,36000,100)]
    scored=evaluate(packets,labels,gaze,label_source="synthetic",calibration=cal)
    changed=evaluate(packets,[(0,"OPEN")],gaze,label_source="plan")
    unlabelled=evaluate(packets)
    assert packets==original
    assert scored["decision_count"]==176 and scored["calibrated"]["fit_decisions"]==176
    assert scored["baseline"]["confusion"]!=changed["baseline"]["confusion"]
    assert scored["preview"] and scored["preview"]==changed["preview"]
    assert all(p["preview_only"] for p in scored["preview"])
    assert unlabelled["baseline"]["confusion"] is None and unlabelled["top_score"]["ece"] is None
    assert unlabelled["baseline"]["rejected"]==scored["baseline"]["rejected"]
    assert all(a["accepted"]>=b["accepted"] for a,b in zip(scored["thresholds"],scored["thresholds"][1:]))
    assert sum(sum(row.values()) for row in scored["baseline"]["confusion"].values())==176
    assert len(decisions(packets))==sum(p["decision"] for p in packets)


@pytest.mark.parametrize("key,value", [("seq",False),("side","left"),("channels",61),("hz",512),
                                        ("tMs",1),("target","CLOSE"),("decision",True),("quality","lost")])
def test_packet_corruption(streams,key,value):
    packets=copy.deepcopy(streams[0][0])
    packets[0][key]=value
    with pytest.raises(ValueError):
        evaluate(packets)


def test_session_and_annotation_boundaries(streams):
    packets,labels=streams[0]
    for cal in ((packets,labels),([dict(p,session="renamed") for p in packets],labels)):
        with pytest.raises(ValueError):
            evaluate(packets,labels,label_source="synthetic",calibration=cal)
    with pytest.raises(ValueError):
        evaluate(packets,labels,label_source="annotation")
    for targets in ([(10,"REST"),(10,"OPEN")],[(0,"HOLD")],[(50000,"CLOSE")]):
        with pytest.raises(ValueError):
            evaluate(packets,targets,label_source="plan")
    with pytest.raises(ValueError):
        evaluate(packets[:-1])
    with pytest.raises(ValueError):
        evaluate(packets+packets)
    assert evaluate(packets,[(3000,"REST")],label_source="plan")["aligned_count"]==166


def test_gaze_freshness_dwell_repeat_and_recovery():
    cmd=[(i,"CLOSE",.8) for i in (600,800,1000,1200)]
    gaze=[(i,310) for i in range(0,1300,100)]
    result=preview(cmd,gaze)
    assert [item["tMs"] for item in result]==[800]
    assert result==preview(cmd,gaze+[(1500,311)])
    assert preview(cmd,gaze[:7])==[]
    assert preview(cmd,gaze[:5]+gaze[8:])==[]
    assert preview(cmd,gaze[:6]+[(600,None)]+gaze[7:])==[]
    assert preview(cmd,gaze[:6]+[(600,311)]+gaze[7:])==[]
    assert not preview([(600,"CLOSE",.5),(800,"CLOSE",.9)],gaze)
    assert not preview([(600,"CLOSE",.9),(800,"OPEN",.9),(1000,"CLOSE",.9)],gaze)
    with pytest.raises(ValueError):
        preview(cmd,[(100,310),(90,310)])
