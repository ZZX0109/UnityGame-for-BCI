"""Cross-check offline MotorReport v1 JSON, CSV and HTML without running the HTML."""
import argparse
import csv
from html import unescape
import json
from math import isclose, isfinite
from pathlib import Path
import re

LANES = ("Elena", "ZRH300", "RH5DG2")
META = "session origin task model feedback assisted falseTriggers rejects".split()
TICK = "ms seq sourceMs target prediction score command decision reason quality dispatchMs gazeConfirmed wristRequestMm deviation".split()
FIELDS = "state actual closure responseMs completeMs grip released dropped geometry penetrationMm wristMm".split()


def check(ok, message):
    if not ok:
        raise ValueError(message)


def same(text, value):
    if value is None:
        return text == ""
    if type(value) in (int, float):
        return isfinite(value) and isclose(float(text), value, rel_tol=1e-6, abs_tol=1e-8)
    if isinstance(value, list):
        return len(text.split()) == len(value) and all(same(t,v) for t,v in zip(text.split(),value))
    if isinstance(value, str) and value and value[0] in "=+-@\t\r\n":
        value = "'"+value
    return text == str(value)


def validate(doc, rows, html):
    s, frames = doc["summary"], doc["frames"]
    check(s["version"] == "neuralife.motor.results/1" and s["hardwareFeedback"] is None, "version or hardware")
    check(frames and frames[-1]["command"]=="STOP" and len(rows)==3*len(frames), "stop or lane count")
    counts = dict(decisions=0,rejects=0,falseTriggers=None)
    prev, events = None, []
    for i,f in enumerate(frames):
        cmd, lanes = f["command"],f["lanes"]
        check(type(f["decision"]) is bool and type(f["ms"]) is int and f["ms"]>=0 and
              (not i or f["ms"]>frames[i-1]["ms"]), "invalid clock or decision")
        if cmd=="STOP":
            check(i==len(frames)-1 and not f["decision"] and lanes is None and
                  all(f[k] is None for k in ("wristRequestMm","prediction","score","dispatchMs")), "STOP output")
        else:
            check(isinstance(lanes,list) and len(lanes)==3, "missing lanes")
        if f["decision"]:
            counts["decisions"]+=1
            counts["rejects"]+=int(cmd=="REJECT")
            if f["target"] is not None:
                counts["falseTriggers"]=(counts["falseTriggers"] or 0)+int(
                    cmd in ("OPEN","CLOSE") and cmd != f["target"])
        if cmd!=prev or f["decision"] or any(l[k] is not None for l in (lanes or [])
                                             for k in ("completeMs","responseMs")):
            events.append((str(f["ms"]),cmd))
        prev=cmd
        for j,name in enumerate(LANES):
            lane = lanes[j] if lanes else {}
            row = rows[3*i+j]
            expected = dict(lane=name,hardware=None,request=lane.get("requested"),
                            dropCount=s["drops"][j],graspRate=s["graspRate"][j])
            expected.update({k:s[k] for k in META})
            expected.update({k:f[k] for k in TICK})
            expected.update({k:lane.get(k) for k in FIELDS})
            check(set(row)==set(expected), "CSV header")
            for k,v in expected.items():
                check(same(row[k],v), f"CSV row {3*i+j+2}: {k}")
    check(all(s[k]==v for k,v in counts.items()), "summary counts")
    check(s["session"] in html, "HTML session")
    show=lambda v: "—" if v is None else str(v)
    tags=re.findall(r"<b>([^<]*)</b>",html)
    check(tags==[show(v) for v in counts.values()],"HTML decisions")
    tables=re.findall(r"<table>(.*?)</table>",html,re.S)
    check(len(tables) in (2,3),"HTML tables")
    def cells(table):
        return [[unescape(x.partition("<")[0]) for x in row.split("<td>")[1:]]
                for row in table.split("<tr>")[2:]]
    summary=cells(tables[0])
    check(len(summary)==3,"HTML lanes")
    for j,line in enumerate(summary):
        n,h=s["attempts"][j],s["successes"][j]
        rate=s["graspRate"][j]
        check(type(n) is int and type(h) is int and 0<=h<=n,"attempts")
        check(rate is None if not n else rate is not None and isclose(rate,h/n,rel_tol=1e-6),"grasp rate")
        check(len(line)==5 and line[0]==LANES[j] and line[1]==(f"{h} / {n}" if n else "—")
              and line[3]==show(s["drops"][j]), "HTML attempts and drops")
        if rate is None:
            check(line[2]=="—","unobserved rate")
        else:
            check(line[2].endswith("%") and
                  abs(float(line[2][:-1].replace(",","."))-100*rate)<=.050001,"HTML rate")
    actual=cells(tables[-1])
    check(all(len(row)==11 for row in actual) and [(r[0],r[3]) for r in actual]==events,"HTML events")
    return dict(schema="motor-reconciliation/1",frames=len(frames),csvRows=len(rows),htmlEvents=len(events),
                attempts=s["attempts"],successes=s["successes"],drops=s["drops"],**counts)


def audit(folder):
    with (folder/"frames.csv").open(encoding="utf-8-sig",newline="") as stream:
        reader=csv.DictReader(stream)
        check(reader.fieldnames and len(reader.fieldnames)==len(set(reader.fieldnames)), "duplicate header")
        return validate(json.loads((folder/"results.json").read_bytes()),list(reader),
                        (folder/"report.html").read_text(encoding="utf-8-sig"))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path)
    print(json.dumps(audit(parser.parse_args().directory),indent=2))
