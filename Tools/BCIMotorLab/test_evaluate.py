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


def test_explicit_label_gaps_and_endpoints(streams):
    packets, _ = streams[0]
    gaze = [(t,310) for t in range(0,36000,100)]
    refs = [(1000,"OPEN"),(1400,None),(2000,"REST"),(2200,None)]
    output = evaluate(packets,refs,gaze,label_source="plan")
    assert output["aligned_count"]==3 and output["unlabelled_count"]==173
    assert output["label_coverage"]==pytest.approx(3/176)
    assert output["preview"]==evaluate(packets,gaze=gaze)["preview"]
    assert sum(output["baseline"]["confusion"]["OPEN"].values())==2
    assert sum(output["baseline"]["confusion"]["REST"].values())==1
    empty = evaluate(packets,[(0,None)],label_source="plan")
    assert empty["top_score"]["ece"] is None and empty["baseline"]["confusion"] is None
    assert empty["label_coverage"]==0
    stop = packets[-1]["tMs"]
    assert evaluate(packets,[(0,"OPEN"),(stop,None)],label_source="plan")["aligned_count"]==176
    for bad in [(stop,"REST"),(stop+1,None)]:
        with pytest.raises(ValueError):
            evaluate(packets,[(0,"OPEN"),bad],label_source="plan")
    with pytest.raises(ValueError):
        evaluate(packets,[(0,None)],label_source="plan",calibration=streams[1])


def test_prefix_and_offset_calibration_replay(streams):
    (packets, labels), (other, targets) = streams
    cropped = [dict(p,session="renamed") for p in packets[:-100]]
    cropped.append(dict(packets[-1],session="renamed",seq=len(cropped),tMs=cropped[-1]["tMs"]+1))
    cropped_targets = [(t,y) for t,y in labels if t<cropped[-1]["tMs"]]
    with pytest.raises(ValueError,match="replay"):
        evaluate(packets,labels,label_source="synthetic",calibration=(cropped,cropped_targets))
    edited = copy.deepcopy(other)
    for i in range(70,110):
        for key in ("command","prediction","reason","score"):
            edited[i][key] = packets[i-30][key]
    with pytest.raises(ValueError,match="replay"):
        evaluate(packets,labels,label_source="synthetic",calibration=(edited,targets))
    with pytest.raises(ValueError,match="session"):
        padded = [dict(p,session=packets[0]["session"]+" ") for p in other]
        evaluate(packets,labels,label_source="synthetic",calibration=(padded,targets))


def test_calibration_mask_cannot_fit_unlabelled_decisions(streams):
    (packets,labels),(other,targets) = streams
    mask = [(t,y) for t,y in targets if t<20000]+[(20000,None)]
    report = evaluate(packets,labels,label_source="synthetic",calibration=(other,mask))
    assert report["calibrated"]["fit_decisions"]==95
    with pytest.raises(ValueError,match="insufficient"):
        evaluate(packets,labels,label_source="synthetic",calibration=(other,[(0,"REST"),(1400,None)]))


@pytest.mark.parametrize("label,value", [(True,"OPEN"),(False,"310")])
def test_reference_files_bind_each_row_to_session(tmp_path,label,value):
    from .evaluate import read_reference
    path = tmp_path/"table.csv"
    path.write_text(f"s1,100,{value}\ns1,300,\n")
    expected = [(100,value if label else 310),(300,None)]
    assert read_reference(path,label,"s1")== (expected,"session")
    for second in ("s2,300,", "300,", ",300,"):
        path.write_text(f"s1,100,{value}\n{second}\n")
        with pytest.raises(ValueError,match="session"):
            read_reference(path,label,"s1")
    path.write_text(f"100,{value}\n300,\n")
    assert read_reference(path,label,"s1")== (expected,"time_only")


def test_cli_discloses_time_only_and_never_writes_mixed_session(streams,tmp_path,monkeypatch):
    import json
    import sys
    from .evaluate import main
    def export(name,rows,labels):
        packets,table = tmp_path/(name+".jsonl"),tmp_path/(name+".csv")
        packets.write_text("".join(json.dumps(r)+"\n" for r in rows))
        table.write_text("".join(f"{rows[0]['session']},{t},{v}\n" for t,v in labels))
        return str(packets),str(table)
    stream,table = export("eval",*streams[0])
    cal,targets = export("fit",*streams[1])
    gaze = tmp_path/"gaze.csv"
    gaze.write_text("0,310\n200,\n")
    out = tmp_path/"report.json"
    argv = ["evaluate","--input",stream,"--targets",table,"--label-source","synthetic",
            "--gaze",str(gaze),"--calibration",cal,targets,"--out",str(out)]
    monkeypatch.setattr(sys,"argv",argv)
    main()
    report = json.loads(out.read_text())
    assert report["reference_binding"]==dict(targets="session",gaze="time_only",calibration="session")
    assert report["label_coverage"]==1 and "offline-42" not in out.read_text()
    failed = tmp_path/"invalid.json"
    argv[-1] = str(failed)
    gaze.write_text("offline-43,100,310\n")
    with pytest.raises(ValueError,match="session"):
        main()
    assert not failed.exists()
