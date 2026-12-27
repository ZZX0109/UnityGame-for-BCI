"""Join summaries without joining subjects, clocks, frames or trials. Standard library only."""
import argparse
import csv
import json
import math
import re
from collections import defaultdict
from pathlib import Path
from statistics import median

SOURCES = {"synthetic/test": "合成", "Unity/batch-simulation": "仿真", "XRHands/inferred": "设备输入"}
TASKS = ("倒奶", "切土豆", "开盖", "套笔帽", "端托盘", "掌内转骰子", "掌内移笔")
GRIP = {None: "策略未注明", "baseline": "基线", "pour_guard_1": "防误解除候选"}
SIDES = {"Left": "左", "Right": "右", "Either": "不限"}
POLICIES = {"Classic": "经典", "Fixed": "固定", "Adaptive": "自适应"}
MODES = {"Mouse": "鼠标", "PinchPractice": "捏合练习", "ControllerRay": "手柄射线",
         "ExternalHold": "外部持有", "W02": "W02 抓取"}
JOINTS = ("肩屈", "肩外展", "肩内旋", "肘屈", "前臂旋前", "腕屈", "腕偏")
SUITES = ("抓取复盘", "标注窗口", "鹅湾收纳社", "肌骨模型", "自动化回归")


def require(ok, msg="数据与导出格式不符"):
    if not ok:
        raise ValueError(msg)


def check_number(v):
    require(type(v) in (float, int) and math.isfinite(v), "需要有限数值")
    return v


def count(v):
    if isinstance(v, str) and v.isascii() and v.isdigit():
        v = int(v)
    require(type(v) is int and v >= 0, "计数必须为非负整数")
    return v


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def metric(label, value, unit="", denominator=None):
    if denominator is not None:
        require(0 <= value <= denominator, "分子超过分母")
        return dict(label=label, value=round(100*value/denominator, 2) if denominator else None,
                    unit="%", n=value, total=denominator)
    return dict(label=label, value=None if value is None else round(check_number(value), 4), unit=unit)


def group(kind, title, source, values, note):
    return dict(domain=SUITES[kind], title=title, origin=source, values=values, note=note)


def first_release(path):
    rows = read(path)
    require(isinstance(rows, list) and rows)
    buckets, seen = defaultdict(list), set()
    for r in rows:
        source, mode = r["source"], r["mode"]
        require(source in SOURCES and type(mode) is int and mode in range(7))
        key = (r["session"], source, r["attempt"], mode, r["id"])
        require(key not in seen, "首次解除分组重复")
        seen.add(key)
        state = r["status"]
        require(state in ("observed", "never_held", "release_not_observed"))
        require(isinstance(r["warnings"], list))
        if state == "observed":
            require(isinstance(r["firstRelease"], dict))
            count(r["firstRelease"]["step"])
        else:
            require(r["firstRelease"] is None)
        policy = GRIP[r.get("gripPolicy")]
        buckets[source, mode, policy].append(r)
    for (source, mode, policy), entries in sorted(buckets.items()):
        states = [r["status"] for r in entries]
        yield group(0, TASKS[mode] + " · " + policy, SOURCES[source], [
            metric("试次物体组合", len(entries)), metric("观察到首次解除", states.count("observed")),
            metric("曾持有且未见解除", states.count("release_not_observed")),
            metric("未观察到持有", states.count("never_held")),
            metric("缺步组", sum("missing_steps" in r["warnings"] for r in entries)),
            metric("有质量警告的组", sum(bool(r["warnings"]) for r in entries))],
            "同一试次可含多个物体。程序解除无法证明掉落或主动松手。")


def stability(path):
    doc = read(path)
    require(doc["schema"] == "grip-stability/1" and doc["source"] in SOURCES)
    require(doc["policy"] in ("baseline", "pour_guard_1") and doc["labels"] in ("observer", "synthetic"))
    require(doc["hands"] and doc["lateThresholdMs"] == 120)
    if doc["source"] == "synthetic/test":
        require(doc["labels"] == "synthetic")
    if doc["source"] == "XRHands/inferred":
        require(doc["labels"] == "observer")
    seen = set()
    for h in doc["hands"]:
        side = h["hand"]
        require(type(side) is int and side in (0, 1) and side not in seen)
        seen.add(side)
        d = {k: count(h[k]) for k in ("windows", "unknown", "unscorable", "carry", "broken",
             "missedAcquire", "avoid", "falseGrab", "open", "late", "neverReleased")}
        require(d["broken"] + d["missedAcquire"] <= d["carry"])
        require(d["carry"] + d["avoid"] + d["open"] + d["unknown"] + d["unscorable"] == d["windows"])
        require(d["neverReleased"] <= d["late"])
        delay = h["openP95Ms"]
        require((delay is None) == (d["open"] == d["neverReleased"]))
        require(delay is None or (check_number(delay) >= 0 and d["open"] > 0))
        origin = SOURCES[doc["source"]] + (" · 人工标注" if doc["labels"] == "observer" else " · 合成标注")
        yield group(1, ("左手", "右手")[side] + " · " + GRIP[doc["policy"]], origin, [
            metric("搬运中失去持有", d["broken"], denominator=d["carry"]),
            metric("未建立持有", d["missedAcquire"], denominator=d["carry"]),
            metric("负例误抓", d["falseGrab"], denominator=d["avoid"]),
            metric("松手超过 120 ms", d["late"], denominator=d["open"]),
            metric("窗口内未松开", d["neverReleased"]),
            metric("已松开延迟 P95", delay, "ms"), metric("未知意图", d["unknown"]),
            metric("无法评分", d["unscorable"]), metric("标注窗口", d["windows"])],
            "搬运分母含未抓住的窗口。未知和不可评分窗口另列。零分母显示为未测。")


def game(path, origin):
    require(origin in ("synthetic", "editor", "device"), "必须声明游戏记录来源")
    source_name = dict(synthetic="合成", editor="编辑器", device="设备输入")[origin]
    purposes = {"Legacy":"旧版未标用途","Practice":"练习","Assessment":"独立评测"}
    buckets, seen = defaultdict(list), set()
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for r in csv.DictReader(stream):
            require(None not in r and None not in r.values(), "游戏 CSV 字段数不匹配")
            require(r["round"] and r["round"] not in seen, "游戏轮次为空或重复")
            seen.add(r["round"])
            source = r.get("source", r["input"])
            side, policy = r.get("side", "Either"), r.get("policy", "Classic")
            require(source in MODES and side in SIDES and policy in POLICIES and r["input"] != "W02")
            require(source == r["input"] or (source == "W02" and r["input"] == "ExternalHold"))
            level, goal = count(r.get("level", 0)), count(r.get("goal", 6))
            require((level == 0 and policy == "Classic" and goal == 6) or (
                level in (1, 2, 3) and policy != "Classic" and goal == 2*level))
            require(r["outcome"] in ("won", "reset", "unfinished", "blocked"))
            elapsed = check_number(float(r["elapsed_s"]))
            require(elapsed >= 0 and count(r["groups"]) <= goal)
            require(r["outcome"] != "won" or count(r["groups"]) == goal)
            if r["outcome"] == "blocked":
                require(count(r["groups"]) == count(r["attempts"]) == 0)
            retry = r.get("assisted_retry", "absent")
            require(retry in ("True","False","absent"))
            purpose, end = r.get("purpose","Legacy"), r.get("end_reason","")
            build = r.get("build_guid","").lower()
            require(purpose in purposes and re.fullmatch("[a-f0-9]{32}|",build), "用途或构建标识无效")
            if purpose=="Legacy":
                require(not end and not build, "旧记录含新版标识")
            else:
                if origin=="device":
                    require(build and int(build,16), "缺少实际设备构建标识")
                require(end in ("","quit","reset","destroyed","center","paused","focus_lost",
                                "disabled","tray_full","won"), "结束原因未知")
                require((end=="won")== (r["outcome"]=="won"), "通关记录缺少结束证据")
                if r["outcome"] in ("reset","unfinished"):
                    require(bool(end)==(r["outcome"]=="reset"), "未结束和已封局状态冲突")
                if end=="tray_full":
                    require(purpose=="Assessment" and r["outcome"]=="reset" and count(r["attempts"])>=7
                            and count(r["groups"])<goal, "满槽证据错误")
                if purpose=="Assessment":
                    require(retry=="False" and all(count(r.get(k,0))==0 for k in
                            ("hints","undos","near_retry")), "辅助记录不得进入独立评测")
                    if count(r["attempts"]):
                        require(side!="Either" and policy=="Fixed" and r["input"] in
                                ("ControllerRay","ExternalHold"), "评测手侧或输入配置无效")
            buckets[source, side, policy, level, retry, purpose, build].append(r)
    require(seen, "没有游戏轮次")
    for (source, side, policy, level, retry, purpose, build), rounds in sorted(buckets.items()):
        durations = [float(r["elapsed_s"]) for r in rounds if r["outcome"] == "won"]
        blocked = sum(r["outcome"] == "blocked" for r in rounds)
        name = f"{MODES[source]} · {SIDES[side]} · {POLICIES[policy]}" + (f" L{level}" if level else "")
        name += {"True": " · 近处重试开启", "False": " · 近处重试关闭", "absent": " · 重试设置未记录"}[retry]
        name = purposes[purpose]+" · "+name
        if build:
            name += " · "+build
        yield group(2, name, source_name, [
            metric("通关", len(durations), denominator=len(rounds)-blocked),
            metric("配置阻止开局", blocked),
            metric("通关用时中位数", median(durations) if durations else None, "s"),
            metric("未结束", sum(r["outcome"] == "unfinished" for r in rounds)),
            metric("重置或中止", sum(r["outcome"] == "reset" and r.get("end_reason")!="tray_full" for r in rounds)),
            metric("满槽未通过", sum(r.get("end_reason")=="tray_full" for r in rounds) if purpose!="Legacy" else None),
            *[metric(label, sum(count(r[k]) for r in rounds)) for k, label in
              [("hints", "提示"), ("undos", "撤回"), ("tracking_lost", "失追"), ("auto_return", "自动返回")]],
            *[metric(label, sum(count(r[k]) for r in rounds)) for k,label in
              [("opening_observed","记录到张开"),("support_lost","支撑丢失"),("near_retry","近处重试")]
              if all(k in r for r in rounds)]],
            "配置阻止开局单列，其余开局均计入分母。用时只统计通关局。练习、评测、旧记录按构建分开。中断局不作设备验证凭据。")


def transfer(path):
    doc = read(path)
    require(doc["schema"] == "goose-cup-comparison/1")
    side = doc["settings"]["side"]
    require(side in ("Left", "Right") and doc["settings"]["source"] == "XRHands/inferred")
    require(side == doc["training"]["side"] and doc["training"]["source"] == "W02")
    outcomes = {"transported": "完成搬运", "unassessable": "无法判断", "not_transported": "未完成搬运"}
    values = []
    for field, label in [("before", "训练前"), ("after", "训练后")]:
        trial = doc[field]
        t = trial.get("first_s", {}).get("transport")
        require((t is not None) == (trial["outcome"] == "transported"))
        if t is not None:
            require(check_number(t) >= 0)
        values.append(metric(label + " · " + outcomes[trial["outcome"]], t, "s"))
    delta = doc["transport_after_minus_before_s"]
    if all(doc[key]["outcome"] == "transported" for key in ("before", "after")):
        require(math.isclose(check_number(delta), doc["after"]["first_s"]["transport"] -
                             doc["before"]["first_s"]["transport"], abs_tol=1e-9))
    else:
        require(delta is None)
    values.append(metric("完成时间差", delta, "s"))
    yield group(2, "独立取杯 · " + SIDES[side], "导入配对", values,
                "仅当两次均完成搬运才计算后减前。单对记录不能证明训练疗效。")


def arm(path):
    doc = read(path)
    require(doc["model"] == "arm7/1" and doc["origin"] in ("synthetic", "recording"))
    require(type(doc["side"]) is int and doc["side"] in (1, 2))
    rows = doc["rows"]
    require(rows, "无上肢帧")
    last, residuals = None, []
    for r in rows:
        t = check_number(r["t_s"])
        require(last is None or t > last, "上肢时间戳必须递增")
        last = t
        for k in ("unassisted_nm", "required_nm", "residual_nm"):
            require(len(r[k]) == 7)
            for v in r[k]:
                check_number(v)
        residuals.append(max(map(abs, r["residual_nm"])))
        require(r["balanced"] is (residuals[-1] <= .05), "模型残差标记不一致")
        require(type(r["feasible"]) is bool)
    source = "合成" if doc["origin"] == "synthetic" else "导入轨迹"
    mode = doc.get("mode", "causal")
    require(mode in ("preview", "causal") and (mode == "causal" or doc["origin"] == "synthetic"))
    side = ("左侧", "右侧")[doc["side"]-1] + (" · 离线前馈" if mode == "preview" else " · 因果模型")
    yield group(3, side + " · 七自由度", source, [
        metric("残差超限帧", sum(not r["balanced"] for r in rows), denominator=len(rows)),
        metric("静态分配不可行帧", sum(not r["feasible"] for r in rows), denominator=len(rows)),
        metric("最大绝对残差", max(residuals), "N·m"),
        metric("最大支撑力", max(check_number(r["support_n"]) for r in rows), "N")],
        "0.05 N·m 为模型残差阈值。静态可行也可能有动态残差。")
    diff = [median(abs(r["required_nm"][i])-abs(r["unassisted_nm"][i]) for r in rows) for i in range(7)]
    yield group(3, side + " · 支撑前后", source,
                [metric(k, d, "N·m") for k, d in zip(JOINTS, diff)],
                "逐帧计算有支撑与无支撑的力矩绝对值之差，再取中位数。负值表示模型需求下降。")


def checks(path):
    doc = read(path)
    require(doc["schema"] == "rehab-checks/1" and doc["results"])
    for item in doc["results"]:
        require(item["status"] in ("passed", "failed", "incomplete"))
        name = item["name"]
        require(isinstance(name, str) and name.isascii() and name.replace("-", "").isalnum())
        result = {"passed": "通过", "failed": "失败", "incomplete": "未完整执行"}[item["status"]]
        yield group(4, name, "离线", [metric("用时", item["seconds"], "s")], result)


def export(dest, groups):
    require(groups, "至少需要一项输入")
    out = {"schema": "rehab-review/1", "groups": groups}
    payload = json.dumps(out, allow_nan=False, ensure_ascii=False, indent=2)
    template = Path(__file__).with_name("review.html").read_text(encoding="utf-8")
    dest.mkdir(parents=True, exist_ok=False)
    (dest/"summary.json").write_text(payload, encoding="utf-8")
    (dest/"index.html").write_text(template.replace("__SUMMARY__", payload.replace("<", "\\u003c")), encoding="utf-8")
    with (dest/"metrics.csv").open("x", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(["模块", "条件", "来源", "指标", "值", "单位", "分子", "分母"])
        for g in groups:
            for m in g["values"]:
                writer.writerow([g["domain"], g["title"], g["origin"], m["label"], m["value"],
                                 m["unit"], m.get("n"), m.get("total")])


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for k in ("grip", "stability", "game", "transfer", "arm", "checks"):
        p.add_argument("--"+k, type=Path)
    p.add_argument("--game-origin", choices=("synthetic", "editor", "device"))
    p.add_argument("--out", type=Path, required=True)
    a = p.parse_args()
    try:
        groups = []
        if a.grip:
            groups.extend(first_release(a.grip))
        if a.stability:
            groups.extend(stability(a.stability))
        if a.game:
            groups.extend(game(a.game, a.game_origin))
        if a.transfer:
            groups.extend(transfer(a.transfer))
        if a.arm:
            groups.extend(arm(a.arm))
        if a.checks:
            groups.extend(checks(a.checks))
        export(a.out, groups)
    except (OSError, KeyError, ValueError, OverflowError, TypeError, csv.Error) as e:
        p.error(str(e))


if __name__ == "__main__":
    main()
