"""Anonymous, deterministic contract cases. Task cues and outcomes never enter the gate."""
from .contract import FIXTURES,lines
from .fusion import outcome

TARGETS={"cupA":[.28,.05,.04],"cupB":[.28,.17,.04],"bottle":[.28,-.07,.04]}


def cases():
    normal=lines(FIXTURES/"03_eg_ok.ndjson")
    switch=lines(FIXTURES/"04_eg_switch.ndjson")
    gaze=[r for r in normal if r["kind"]=="gaze"]
    close=normal[16]
    early=normal[:17]
    def edge(cmd):
        return dict(close,t_us=790000,seq=1,command=cmd)
    yield "accept",normal,1,"same_target"
    yield "switch",switch,0,"target_changed"
    yield "no_next_sample",early,0,"stream_ended"
    yield "late",early+[dict(gaze[16],t_us=931000)],0,"expired"
    yield "duplicate",early+[edge("CLOSE")]+normal[17:],1,"same_target"
    yield "watch_only",gaze,0,"no_close"
    for cmd in ("REJECT","STOP","OPEN","REST"):
        yield cmd,early+[edge(cmd)]+normal[17:],0,cmd.lower()
    yield "hold",early+[edge("HOLD")]+normal[17:],1,"same_target"
    yield "no_target",[dict(r,target_id=None) for r in normal],0,"no_target"
    yield "rollback",early+[dict(gaze[16],t_us=700000)],0,"clock_backwards"
    yield "session",early+[dict(gaze[16],session="new")],0,"session_changed"
    for what in ("restart","focus_lost","lost","disconnect","clock_jump"):
        yield what,early+[dict(close,kind="event",stream="system",name=what,t_us=790000)]+normal[17:],0,what
    yield "no_clock",early+[dict(gaze[16],clock="unknown")],0,"clock_unmapped"
    yield "lost_gaze",early+[dict(gaze[16],valid=False)],0,"invalid_sample"
    yield "conflict",gaze[:16]+[dict(close,target_id="cupB")]+gaze[16:],0,"target_conflict"


def rule_table():
    report=[]
    for name,rows,n,why in cases():
        actual=outcome(rows)
        ok=actual["confirmed_count"]==n and actual["reason"]==why
        report.append(dict(case=name,expected=n,expected_reason=why,**actual,passed=ok))
    if any(not r["passed"] for r in report):
        raise ValueError([r for r in report if not r["passed"]])
    return report


def demo(task="Cup",trial="cup-ok",fault=None):
    rows=[]
    item={"Cup":"cupA","Touch":"pad","PourMilk":"jug","Cylinder":"cylinder"}[task]
    targets=TARGETS if task=="Cup" else {item:TARGETS["cupA"]}
    def emit(ms,stream,kind,hand="R",**kw):
        rows.append(dict(v="r3/1",session="fixture-lab",trial=trial,task=task,stream=stream,
            seq=0,t_us=ms*1000,clock="fixture_us",source="sim",nature="preset",assist="none",
            hand=hand,valid=True,ref=None,kind=kind,raw_time=ms,raw_unit="ms",raw_clock="fixture_ms",
            alignment="same_clock",retry=0,**kw))
    def event(ms,name,**kw):
        emit(ms,"stage","event",name=name,**kw)
    event(0,"cue")
    event(200,"reach_start")
    for ms in range(0,1001,50):
        emit(ms,"eye","gaze","none",target_id="cupB" if fault=="switch" and ms>=800 else item)
    emit(780,"pred","intent",command="CLOSE",score=.83,model="fixture_only")
    if task=="PourMilk":
        for hand,offset in [("L",0),("R",1000)]:
            emit(offset,"support"+hand,"event",hand,name="support_start")
            emit(offset+2000,"support"+hand,"event",hand,name="support_end")
    if fault=="switch":
        event(900,"End",outcome="Fail",reason="cancelled")
    else:
        event(1000,"first_contact",object_id=item)
        if task=="Touch":
            event(1800,"Return")
        else:
            event(1200,"stable_grip",object_id=item)
            event(1400,"lift",object_id=item)
            if fault=="drop":
                event(1550,"drop",object_id=item)
            else:
                event(1900,"release",object_id=item)
                event(2050,"placed",object_id=item)
        event(3000,"End",outcome="Fail" if fault=="drop" else "Pass")
    last=900 if fault=="switch" else 1800 if task=="Touch" else 1000
    for ms in range(200,last+1,50):
        if fault=="missing":
            continue
        portion=(ms-200)/800
        if portion>1:
            portion=2-portion
        smooth=portion*portion*(3-2*portion)
        emit(ms,"wrist","motion",point="wrist",frame="desk_v1",hz=20,targets_m=targets,
             p_m=[.28*smooth,.05*smooth+.035*4*smooth*(1-smooth),.04*smooth])
    if task!="Touch" and fault not in ("switch","missing"):
        for ms in range(1200,1551 if fault=="drop" else 1901,50):
            emit(ms,"relative","motion",point="object",frame="palm",object_id=item,hz=20,
                 object_in_hand_m=[(ms-1200)/100000,0.,0.],depth_mm=.8 if 1300<=ms<=1400 else 0.)
    rows.sort(key=lambda r:r["t_us"])
    seq={}
    for r in rows:
        k=r["stream"]
        r["seq"]=seq.get(k,0)
        seq[k]=r["seq"]+1
    return rows


def examples():
    for task,trial,fault in (("Cup","cup-ok",None),("Cup","cup-switch","switch"),
                             ("Cylinder","cylinder-drop","drop"),("Touch","touch-return",None),
                             ("PourMilk","pour-support",None),("Cup","no-wrist","missing")):
        yield demo(task,trial,fault)
    for f in sorted(FIXTURES.glob("*.ndjson")):
        yield lines(f)
