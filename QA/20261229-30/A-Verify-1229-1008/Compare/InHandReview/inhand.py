"""Read the previous and current trials separately. Never infer a functional pass from a survey."""
from pathlib import Path
import xml.etree.ElementTree as ET
import csv
import json
import math
import argparse
import re

HERE=Path(__file__).resolve().parent
RUNS=HERE.parents[1]
LEGACY=RUNS.parent/"优化复测-1228"


def save(target,records):
    rows=list(records)
    if not rows:
        return
    with target.open("x",encoding="utf-8-sig",newline="")as out:
        w=csv.DictWriter(out,fieldnames=list(dict.fromkeys(k for r in rows for k in r)))
        w.writeheader()
        w.writerows(rows)


def xml(path):
    if not path.is_file():return {}
    tests={}
    for case in ET.parse(path).iter("test-case"):
        key=case.get("fullname")
        if not key or not any(t in key for t in ("InHand","ContinuousDieRoll","ContinuousPenWalk","DieLiveTripod","PenLiveSupport","DieScoring","PenScoring","PadFit","ActiveTraining")):
            continue
        if key in tests:raise ValueError(f"duplicate {key}")
        tests[key]={"状态":case.get("result"),"种子":case.get("seed"),"原因":(case.findtext("failure/message") or case.findtext("reason/message") or "").strip(),
                    "时长秒":case.get("duration")}
    return tests


def movement(rows):
    # These are replay records, often four physics ticks apart.
    active=[r for r in rows if r["manipulation_counted"]]
    settled=[r for r in rows if r["phase"].endswith("_settle")]
    valid=[r for r in rows if r["has_owner"] and r["active_binding_count"]==1 and r["constraint_active"] and r["binding_joint_instance_id"]!=0]
    bad=[r for r in rows if not r["whole_skin_clear"]]
    def peak(records,key,mult=1.0):
        return round(max(float(r[key])*mult for r in records),5) if records else None
    return {
        "总记录":len(rows),"唯一持续约束记录":len(valid),"首个持有记录":valid[0]["fixed_step_index"] if valid else None,
        "计入主动记录":len(active),"计入缺约束":sum(r not in valid for r in active),
        "多约束":sum(r["active_binding_count"]>1 for r in rows),
        "物体直接写入":sum(r["direct_object_transform_write"] for r in rows),
        "忽略桌面碰撞":sum(r["support_collision_ignored"] for r in rows),
        "重力补偿记录":sum(r["gravity_compensated"] for r in rows),
        "有效阶段掌内位移峰值mm":peak(active,"relative_displacement_norm_m",1000),
        "有效阶段掌内转角峰值度":peak(active,"relative_rotation_rad",180/math.pi),
        "有效阶段腕位移峰值mm":peak(active,"wrist_translation_from_reference_m",1000),
        "有效阶段腕转角峰值度":peak(active,"wrist_rotation_from_reference_rad",180/math.pi),
        "稳定段末位移mm":peak(settled[-1:],"relative_displacement_norm_m",1000),
        "稳定段末转角度":peak(settled[-1:],"relative_rotation_rad",180/math.pi),
        "稳定段失去持有":sum(r not in valid for r in settled),
        "皮肤未确认分离":len(bad),
        "首个未确认记录":bad[0]["fixed_step_index"] if bad else None,
        "未确认阶段":"|".join(dict.fromkeys(r["phase"] for r in bad)),
        "终止记录":"|".join(str(r["fixed_step_index"])+"/"+r["phase"]+"/"+r["terminal"] for r in rows if r["terminal"])
    }


def summary(folder,output):
    for path in sorted(folder.glob("*.ndjson")):
        if path.name.endswith((".palm.ndjson",".contacts.ndjson",".executor.ndjson")):continue
        rows=[json.loads(line) for line in path.open(encoding="utf-8-sig")if line.strip()]
        if not rows or "fixed_step_index" not in rows[0]:continue
        tag=rows[0]["scenario_id"]
        records=movement(rows)
        entry={"场景":tag,"来源":str(path),**records}
        output[tag]=entry


def surveys(folder):
    for path in sorted(folder.glob("*.steps.csv")):
        # The CSV is streamed while the replay runs. Skip partial records until final export exists.
        if not path.with_name(path.name.split(".")[0]+".ndjson").is_file():
            print("Pending",path.name)
            continue
        raw=path.read_bytes()
        if not raw.endswith(b"\n"):
            print("Pending",path.name)
            continue
        rows=list(csv.DictReader(raw.decode("utf-8-sig").splitlines()))
        if not rows:continue
        issues=[]
        for row in rows:
            for key in ("vertexGapMm","faceGapMm","tableGapMm","cylinderFaceInside","tableOverlapMm","tablePairIgnored"):
                raw=row[key]
                if not raw:continue
                bad=raw=="True" if raw in {"True","False"} else (not math.isfinite(float(raw)) or (float(raw)>0 if key=="tableOverlapMm" else float(raw)<0))
                if bad:issues.append((row,key))
        def minimum(key):
            return min((float(x[key]) for x in rows if x[key]),default=None)
        yield {"场景":path.name.split(".")[0],"物理步":len(rows),"末记录号":rows[-1]["record"],
               "实际有权有约束步":sum(x["owned"]=="True" and x["bound"]=="True"for x in rows),
               "最小顶点间隙mm":minimum("vertexGapMm"),"最小球面间隙mm":minimum("faceGapMm"),
               "最小桌面间隙mm":minimum("tableGapMm"),
               "最大桌面重叠mm":max((float(x["tableOverlapMm"]) for x in rows if x["tableOverlapMm"]),default=None),
               "忽略碰撞步":sum(x["tablePairIgnored"]=="True" for x in rows),
               "圆柱面穿入步":sum(x["cylinderFaceInside"]=="True"for x in rows),
               "异常物理步数":len({x["step"]for x,k in issues}),
               "首异常物理步":issues[0][0]["step"] if issues else "",
               "首异常记录":issues[0][0]["record"] if issues else "",
               "首异常阶段":issues[0][0]["phase"] if issues else "",
               "首异常字段":issues[0][1] if issues else "",
               "失去支撑步和阶段":"|".join(x["step"]+"/"+x["phase"]for x in rows if x["supportLost"]=="True"),
               "来源":str(path)}


def main():
    ap=argparse.ArgumentParser()
    ap.add_argument("run",help="A-Verify-1229-1008 内的批次名")
    ap.add_argument("out",help="InHandReview 内的新分析名")
    a=ap.parse_args()
    if any(not re.fullmatch(r"[\w-]+",x)for x in (a.run,a.out)):ap.error("需要单一目录名")
    run=RUNS/a.run
    dest=HERE/a.out
    if not run.is_dir():raise FileNotFoundError(run)
    dest.mkdir()
    actual=xml(run/"tests.xml")
    ordered={}
    refs=["rollU","optO-coreNext","dieBW","handMeasureF"]
    for stem in refs:ordered[stem]=xml(LEGACY/(stem+".xml"))
    ordered[a.run]=actual
    full_names=sorted({key for group in ordered.values() for key in group})
    paired=[]
    for key in full_names:
        row={"用例全名及参数":key}
        for stem,tests in ordered.items():
            data=tests.get(key,{"状态":"未列入" if tests else "缺少XML"})
            row.update({stem+field:value for field,value in data.items()})
        paired.append(row)
    save(dest/"按完整名称.csv",paired)
    old,cur,survey={},{},{}
    summary(LEGACY/"rollU-trace",old)
    summary(run/"trace",cur)
    summary(run/"survey",survey)
    save(dest/"原rollU.csv",old.values())
    save(dest/"候选验收轨迹.csv",cur.values())
    save(dest/"候选采集轨迹.csv",survey.values())
    save(dest/"独立网格.csv",surveys(run/"survey"))
    changed=[]
    for key in old.keys() & cur.keys():
        for k,v in cur[key].items():
            if k in ("来源","场景")or v==old[key][k]:continue
            changed.append({"场景":key,"字段":k,"rollU":old[key][k],a.run:v})
    save(dest/"验收轨迹变化.csv",sorted(changed,key=lambda r:(r["场景"],r["字段"])))
    print(f"{len(actual)} XML cases, {len(cur)} acceptance traces, {len(survey)} survey traces, {len(changed)} changed metrics.")
    print("Not exported",sorted(old.keys()-cur.keys()))
    for k,v in actual.items():
        if v["状态"]!="Passed":print(k,v["状态"],v["原因"][:200])


if __name__=="__main__":main()
