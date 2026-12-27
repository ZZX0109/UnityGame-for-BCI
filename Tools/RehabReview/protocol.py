"""Offline protocol builder and fail-closed rehearsal for one anonymous operator and setup."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import math
from pathlib import Path
import random
import re

from review import require, read

SIDES = ("Left", "Right")
CODES = ("subject", "device", "build", "mount", "room")
FAULTS = ("wrong_side", "lost", "timeout", "duplicate", "drop", "delay", "reconnect",
          "old_session", "stop", "pause", "untracked", "out_of_reach", "exit", "unknown")


def token(value):
    require(isinstance(value, str) and re.fullmatch("[A-Za-z0-9][A-Za-z0-9_-]{0,39}", value),
            "仅使用匿名短代号")
    return value


def scalar(value, low, high, integer=False):
    require(type(value) in ((int,) if integer else (int, float)) and math.isfinite(value)
            and low <= value <= high, f"参数应在 {low} 至 {high} 之间")
    return value


def stamp(text):
    value = datetime.fromisoformat(text)
    require(value.utcoffset() is not None, "时间必须含时区")
    return value


def point(v):
    require(isinstance(v, list) and len(v) == 3, "坐标必须为三维毫米值")
    return [scalar(x, -2000, 2000) for x in v]


def inside(cal, p):
    lo, hi = cal["workspace_mm"]
    return all(a <= x <= b for a, x, b in zip(lo, point(p), hi))


def digest(d):
    return hashlib.sha256(json.dumps(d, sort_keys=True, allow_nan=False,
                                     separators=(",", ":")).encode()).hexdigest()


def identity(setup):
    require(set(setup) == set(CODES) | {"side"} and setup["side"] in SIDES, "配置字段或手侧错误")
    require(isinstance(setup["build"],str) and re.fullmatch("[a-zA-Z0-9][a-zA-Z0-9._-]{0,99}", setup["build"])
            and setup["build"].lower() not in ("unknown","none","na"), "构建号未确认")
    return {key: value if key=="build" else token(value) for key, value in setup.items()}


def verify(cal, setup, now):
    fields = {"schema", "setup", "at", "expires", "palm_mm", "upper_mm",
              "forearm_mm", "workspace_mm", "source"}
    require(cal["schema"] in ("reach-cal/1","reach-cal/2") and cal["source"] in ("synthetic", "local"), "标定协议错误")
    if cal["schema"] == "reach-cal/2":
        fields.update(("tip_mm", "table_mm", "axes"))
        require(cal.get("axes") == "desk-front" and isinstance(cal.get("tip_mm"),list)
                and len(cal["tip_mm"])==5, "请记录桌前缘坐标系和五指指腹半径")
        for value in cal["tip_mm"]:
            scalar(value,.1,50)
        scalar(cal["table_mm"],1,2000)
    require(set(cal)==fields, "标定字段不全或存在额外字段")
    require(identity(cal["setup"]) == identity(setup), "人、手侧、设备、佩戴或环境已变，请重新标定")
    require(stamp(cal["at"]) <= now < stamp(cal["expires"]), "标定过期或时间不匹配，请重标")
    for k in ("palm_mm", "upper_mm", "forearm_mm"):
        scalar(cal[k], 1, 1000)
    lo, hi = cal["workspace_mm"]
    require(all(a < b for a, b in zip(point(lo), point(hi))), "工作区上下界错误")
    return digest(cal)


def redon(previous, current):
    for cal in (previous, current):
        verify(cal, cal["setup"], stamp(cal["at"]))
    require(previous["source"] == current["source"], "不可混合来源")
    require(all(previous["setup"][k] == current["setup"][k] for k in CODES + ("side",) if k != "mount")
            and previous["setup"]["mount"] != current["setup"]["mount"]
            and stamp(previous["at"]) < stamp(current["at"]), "需要同侧、同设置的先后两次佩戴")
    require(previous["schema"] == current["schema"], "请按同一版标定协议比较两次佩戴")
    extra = {}
    if current["schema"] == "reach-cal/2":
        extra = dict(table_delta_mm=current["table_mm"]-previous["table_mm"],
                     tip_delta_mm=[b-a for a,b in zip(previous["tip_mm"], current["tip_mm"])])
    return dict(before=digest(previous), after=digest(current), **extra,
                delta_mm={k: current[k]-previous[k] for k in ("palm_mm", "upper_mm", "forearm_mm")},
                bounds_delta_mm=[[b-a for a, b in zip(x, y)] for x, y in
                                 zip(previous["workspace_mm"], current["workspace_mm"])])


def plan(cal, cfg, now):
    require(set(cfg) == {"schema", "setup", "scene", "mode", "session", "seed", "repeat_pairs",
                         "rest_ms", "limit_ms", "gap_ms", "hints", "targets_mm", "guards"},
            "任务缺少必需字段或含额外字段")
    key = verify(cal, cfg["setup"], now)
    require(cfg["schema"] == "trial-plan/1" and cfg["mode"] in ("assessment", "practice"))
    require(type(cfg["hints"]) is bool and (not cfg["hints"] or cfg["mode"] == "practice"),
            "评估不能开启提示")
    require(cfg["scene"] in ("w02-pour", "w02-cup", "goose"), "未知场景")
    guard = cfg["guards"]
    require(set(guard) == {"schema", "scene", "false_grabs_max", "broken_fraction_max",
                          "release_ms_max", "missing_fraction_max", "penetration_mm_max"} and
            guard["schema"] == "review-guard/1" and guard["scene"] == cfg["scene"], "回归配置与场景不符")
    scalar(guard["false_grabs_max"], 0, 10000, True)
    scalar(guard["broken_fraction_max"], 0, 1)
    scalar(guard["missing_fraction_max"], 0, 1)
    scalar(guard["release_ms_max"], 1, 60000)
    scalar(guard["penetration_mm_max"], 0, 100)
    scalar(cfg["gap_ms"], 1, 1000, True)
    scalar(cfg["limit_ms"], cfg["gap_ms"], 3600000, True)
    scalar(cfg["rest_ms"], 0, 3600000, True)
    scalar(cfg["session"], 1, 2**31-1, True)
    pairs = scalar(cfg["repeat_pairs"], 2, 100, True)
    require(pairs % 2 == 0, "平衡 AB 和 BA 需要偶数对")
    targets = cfg["targets_mm"]
    require(isinstance(targets, list) and 1 <= len(targets) <= 50)
    rng = random.Random(scalar(cfg["seed"], 0, 2**31-1, True))
    trials = []
    for index, target in enumerate(targets):
        require(inside(cal, target), "目标超出标定范围")
        trials.extend((index, order) for order in ["AB", "BA"] * (pairs//2))
    rng.shuffle(trials)
    steps = []
    for i, (target, order) in enumerate(trials):
        for condition in order:
            steps.append(dict(attempt=len(steps)+1, pair=i+1, target=target, condition=condition))
    require((4*max(1,cfg["gap_ms"]//3)) <= cfg["limit_ms"], "时限不足以演练一次取放")
    body = dict(schema="locked-plan/1", calibration=key, protocol=cfg, trials=steps)
    return dict(body, fingerprint=digest(body))


def simulator(locked, fault=None):
    """Event script in model time. Never writes commands to a driver."""
    require(fault is None or fault in FAULTS)
    cfg = locked["protocol"]
    gap = cfg["gap_ms"]
    seq = 0
    t = 0
    for task in locked["trials"]:
        seq += 1
        for kind in ("start", "contact", "hold", "release", "finish"):
            t += max(1, gap//3)
            pkt = dict(seq=seq, session=cfg["session"], t_ms=t, received_ms=t, event=kind,
                       side=cfg["setup"]["side"], pos_mm=cfg["targets_mm"][task["target"]])
            if kind == "hold" and fault:
                if fault == "drop":
                    seq += 1
                    continue
                if fault in ("delay", "timeout"):
                    if fault == "delay":
                        pkt["received_ms"] += gap+1
                    else:
                        pkt["received_ms"] = pkt["t_ms"] = t+gap+1
                elif fault == "wrong_side":
                    pkt["side"] = SIDES[1-SIDES.index(pkt["side"])]
                elif fault == "duplicate":
                    pkt["seq"] -= 1
                elif fault == "old_session":
                    pkt["session"] -= 1
                elif fault == "out_of_reach":
                    pkt["pos_mm"] = [2500, 0, 0]
                else:
                    pkt["event"] = fault
            yield pkt
            if kind == "hold" and fault:
                return
            if kind != "finish":
                seq += 1
        t += cfg["rest_ms"]


def replay(cal, locked, setup, now, stream, source):
    require(source in ("synthetic", "file", "read_only"))
    require((source == "synthetic") == (cal["source"] == "synthetic"), "禁止混合实测与合成")
    cfg = locked["protocol"]
    verify(cal, setup, now)
    require(digest(locked) == digest(plan(cal, cfg, now)), "计划或标定已改动")
    transitions = {"idle": "start", "start": "contact", "contact": "hold",
                   "hold": "release", "release": "finish"}
    rows, state, reason, latest, received, start = [], "idle", None, None, None, None
    for index, pkt in enumerate(stream, 1):
        if not isinstance(pkt, dict):
            reason = "invalid"
            break
        k = pkt.get("event")
        if k in ("stop", "exit", "pause", "reconnect", "lost", "untracked"):
            reason = k
            break
        if len(rows) == len(locked["trials"]):
            reason = "after_end"
            break
        if set(pkt) != {"seq", "session", "t_ms", "received_ms", "event", "side", "pos_mm"}:
            reason = "invalid"
            break
        if any(type(pkt[key]) is not int or pkt[key] < 0 for key in ("seq","session","t_ms","received_ms")):
            reason = "invalid"
            break
        t, receive = pkt["t_ms"], pkt["received_ms"]
        if pkt["session"] != cfg["session"]:
            reason = "old_session"
        elif pkt["seq"] != index:
            reason = "sequence"
        elif pkt["side"] != setup["side"]:
            reason = "wrong_side"
        elif k != transitions[state]:
            reason = "transition"
        elif not 0 <= receive-t <= cfg["gap_ms"] or (received is not None and receive < received):
            reason = "clock"
        elif latest is not None and (t <= latest or (state != "idle" and t-latest > cfg["gap_ms"])):
            reason = "timeout"
        elif state == "idle" and received is not None and receive-received < cfg["rest_ms"]:
            reason = "rest"
        elif start is not None and receive-start > cfg["limit_ms"]:
            reason = "limit"
        elif (stamp(cal["expires"])-now).total_seconds()*1000 <= receive:
            reason = "expired"
        else:
            try:
                if not inside(cal, pkt["pos_mm"]):
                    reason = "out_of_reach"
            except (ValueError, TypeError):
                reason = "out_of_reach"
        if reason:
            break
        state, latest, received = k, t, receive
        if k == "start":
            start = receive
        if k == "finish":
            rows.append(dict(locked["trials"][len(rows)], outcome="sequence_complete", elapsed_ms=receive-start))
            state, start = "idle", None
    if len(rows) < len(locked["trials"]):
        reason = reason or "incomplete"
        rows.append(dict(locked["trials"][len(rows)], outcome="aborted", elapsed_ms=None))
    return dict(schema="rehearsal/1", plan=locked["fingerprint"], session=cfg["session"], source=source, reason=reason,
                attempts=rows, active_hold=False, timer_running=False, commands_written=0,
                needs_new_session=reason is not None)


def examples():
    setup = dict(subject="S01", device="RigA", build="example", room="station1", mount="m1", side="Left")
    cal = dict(schema="reach-cal/1", source="synthetic", setup=setup, at="2026-01-01T09:00:00Z",
               expires="2026-01-01T10:00:00Z", palm_mm=70, upper_mm=300, forearm_mm=260,
               workspace_mm=[[-300, 0, 140], [300, 300, 600]])
    guards = dict(schema="review-guard/1", scene="w02-pour", false_grabs_max=0,
                  broken_fraction_max=.1, release_ms_max=120, missing_fraction_max=.05, penetration_mm_max=2)
    cfg = dict(schema="trial-plan/1", setup=setup, scene="w02-pour", mode="assessment", session=71, seed=107,
               repeat_pairs=2, rest_ms=1000, limit_ms=30000, gap_ms=45, hints=False,
               targets_mm=[[-120, 100, 260], [0, 150, 340]], guards=guards)
    return cal, cfg


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--out", required=True, type=Path)
    p.add_argument("--config", type=Path, help="JSON with calibration, protocol, and current setup")
    p.add_argument("--events", type=Path)
    p.add_argument("--locked", type=Path)
    p.add_argument("--seed", type=int, help="Only for the built-in simulation")
    p.add_argument("--previous", type=Path)
    a = p.parse_args()
    if a.config:
        require(a.seed is None, "外部试验须使用计划种子")
        doc = read(a.config)
        cal, cfg, current = doc["calibration"], doc["protocol"], doc["current"]
        now = datetime.now(timezone.utc)
    else:
        cal, cfg = examples()
        if a.seed is not None:
            cfg["seed"] = a.seed
        current = cfg["setup"]
        now = stamp(cal["at"])
    verify(cal, current, now)
    locked = plan(cal, cfg, now)
    output = {"plan": locked}
    if a.previous:
        output["remount"] = redon(read(a.previous)["calibration"], cal)
    if not a.config:
        require(not a.events and not a.locked, "示例不能导入实际事件")
        output["example"] = dict(calibration=cal, protocol=cfg, current=current)
        output["replay"] = {key or "nominal": replay(cal, locked, current, now,
                            simulator(locked, key), "synthetic") for key in (None, *FAULTS)}
    elif a.events or a.locked:
        require(a.events and a.locked and digest(locked) == digest(read(a.locked)), "回放需配套冻结计划")
        with a.events.open(encoding="utf-8-sig") as stream:
            output["replay"] = replay(cal, locked, current, now, map(json.loads, stream), "file")
    a.out.mkdir(parents=True, exist_ok=False)
    if not a.config:
        for key in (None, *FAULTS):
            with (a.out/((key or "nominal")+".ndjson")).open("x",encoding="utf-8") as f:
                for pkt in simulator(locked,key):
                    print(json.dumps(pkt,allow_nan=False), file=f)
    for name, content in output.items():
        (a.out/(name+".json")).write_text(json.dumps(content, indent=2, allow_nan=False), encoding="utf-8")


if __name__ == "__main__":
    main()
