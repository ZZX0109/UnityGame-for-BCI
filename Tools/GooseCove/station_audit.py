"""Offline audit of E50 station tickets, breakfast events and terminal receipts."""

import argparse
from collections import Counter, defaultdict
from html import escape
import json
from pathlib import Path


ORDERS = {5: ("B 单杯", "Clear", "cup", 1), 2: ("K 推盒", "Blocked", "blocked_cup", 1),
          3: ("L 双件", "Side", "cup_toast", 2)}
SOURCES = ("Synthetic", "Mouse", "External")
GROUP = ("source", "level", "layout", "hand", "seed", "platform", "build", "assistance", "permission")
STEPS = ("contact", "stable", "lift", "enter", "release", "settling", "rest", "confirm")
OTHER = ("start", "pause", "resume", "hint", "cancel", "reject", "open", "slide", "recover",
         "view_reset", "touch_box", "push", "cleared", "complete", "aborted")
METRICS = ("durationMs", "activeMs", "goal", "confirmed", "errorCount", "level", "input")


def check(condition, detail):
    if not condition:
        raise ValueError(detail)


def match(row, **expected):
    for key, value in expected.items():
        actual = row.get(key)
        check(type(actual) is type(value) and actual == value,
              f"{key} 应为 {value!r}，读到 {actual!r}")


def objects(path, single=False):
    with path.open(encoding="utf-8-sig") as stream:
        for i, line in enumerate([stream.read()] if single else stream, 1):
            if not line.strip():
                continue
            try:
                data = json.loads(line)
            except ValueError as exc:
                raise ValueError(f"第 {i} 行 JSON 无效") from exc
            check(isinstance(data, dict), f"第 {i} 行缺少 JSON 对象")
            yield data


def identity(row):
    session, epoch = row.get("session"), row.get("epoch")
    check(isinstance(session, str) and session.strip(), "缺少 session")
    check(type(epoch) is int and epoch > 0, "epoch 无效")
    return session, epoch


def sequence(rows, field):
    check(rows and all(type(r.get(field)) is int for r in rows), f"缺少 {field}")
    rows.sort(key=lambda r: r[field])
    for i, row in enumerate(rows, 1):
        check(row[field] == i, f"{field} 重复或缺失，应为 {i}，读到 {row[field]}")


def score(rows, require_metrics):
    """Replay counters from D only. An observed confirm still carries its pre-increment slot."""
    sequence(rows, "seq")
    first, last = rows[0], rows[-1]
    identity(first)
    check(isinstance(first.get("runId"), str) and first["runId"].strip(), "缺少 runId")
    check(first.get("source") in SOURCES, "输入来源无效")
    check(type(first.get("level")) is int and first["level"] in ORDERS, "关卡无效")
    title, layout, task, goal = ORDERS[first["level"]]
    match(first, version="breakfast/1", permission="linked", clock="monotonic-ms", layout=layout,
          goal=goal, action="start", ticket=0, attempt=0, slot=0, ms=0, activeMs=0)
    check(type(first.get("hand")) is int and first["hand"] in (0, 1)
          and type(first.get("seed")) is int and first["seed"] > 0, "手侧或种子无效")
    context = {k: first[k] for k in ("session", "epoch", "runId", "clock", "version", "goal", *GROUP)}
    if "retryOf" in first:
        context["retryOf"] = first["retryOf"]
    check(all(isinstance(v, (str, int)) for v in context.values()), "上下文字段无效")
    check(last.get("action") in ("complete", "aborted"), "缺少终态")
    counted = require_metrics or any("errorCount" in r for r in rows)
    confirmed = errors = 0
    paused = False
    cleared = layout != "Blocked"
    previous = first
    milestones = []
    timeline = []
    for row in rows:
        n, action, why = row["seq"], row.get("action"), row.get("reason") or ""
        match(row, **context)
        check(action in STEPS + OTHER and isinstance(why, str), f"#{n} 未知动作或原因")
        check((action == "start") == (row is first) and
              (action in ("complete", "aborted")) == (row is last), f"#{n} 重复开局、结算或终态后事件")
        check(all(type(row.get(k)) is int for k in ("ms", "activeMs", "attempt", "ticket", "objectId")),
              f"#{n} 缺少有效计时或物品字段")
        ms, active = row["ms"], row["activeMs"]
        delta = active - previous["activeMs"]
        check(delta == (0 if paused else ms - previous["ms"]) and ms >= previous["ms"], f"#{n} 计时错误")
        check(not paused or action in ("resume", "aborted"), f"#{n} 暂停中仍有操作")
        if action in ("pause", "resume"):
            check(goal == 2 and confirmed == 1 and paused == (action == "resume") and not milestones,
                  f"#{n} 暂停恢复不配对或未到双件 1/2")
            paused = action == "pause"
        match(row, slot=confirmed)
        attempt, ticket = row["attempt"], row["ticket"]
        if attempt != previous["attempt"]:
            check(attempt == previous["attempt"] + 1 and action in ("contact", "reject") and
                  not milestones and ticket > previous["ticket"], f"#{n} 尝试或抓取编号错位")
        else:
            check(action != "contact" and ticket == previous["ticket"], f"#{n} 抓取编号复用或改变")
        if action == "cleared":
            check(layout == "Blocked" and row["objectId"] == 603 and row["boxMm"] >= 145,
                  f"#{n} 蓝盒未清障")
            cleared = True
        if action in STEPS:
            check(cleared and confirmed < goal and row["objectId"] == 601 + confirmed,
                  f"#{n} 蓝盒挡住、物品错误或重复确认")
            if action not in ("enter", "rest") or action not in milestones:
                milestones.append(action)
            # A failed grip can release early, but it must never earn credit.
            check(milestones[0] == "contact", f"#{n} 缺少抓取")
            if action == "confirm":
                check(tuple(milestones) == STEPS, f"#{n} 取放顺序错误或缺失")
                confirmed += 1
                milestones.clear()
        if action in ("reject", "cancel"):
            check(why, f"#{n} 缺少错误原因")
            errors += 1
            milestones.clear()
        if counted:
            match(row, errorCount=errors)
        timeline.append(dict(seq=n, ms=ms, activeMs=active, action=action, reason=why, attempt=attempt,
                             ticket=ticket, objectId=row["objectId"], confirmed=confirmed, errorCount=errors))
        previous = row
    complete = last["action"] == "complete"
    check(not milestones and complete == (confirmed == goal), "订单终态和累计件数不符或抓取未结束")
    check((not complete and why) or (complete and why in ("", "placed")), "终态原因错误")
    match(last, objectId=602 if goal == 2 and confirmed else 601)
    return dict(**context, order=title, task=task, confirmed=confirmed, errorCount=errors, timeline=timeline,
                durationMs=last["ms"], activeMs=last["activeMs"], attempt=last["attempt"],
                objectId=last["objectId"], holdId=str(last["ticket"]), metrics=counted,
                status="ended" if complete else "aborted", reason="placed" if complete else why)


def receipt(run, result):
    match(result, source="D", kind="result", mode="linked", simulated=False, seq=1,
          **{k: run[k] for k in ("runId", "session", "epoch", "task", "layout", "seed", "attempt",
                                  "objectId", "status", "reason")})
    if run["source"] == "External":
        # External holds have the hand provider's string ID, independent of the local ticket.
        check(isinstance(result.get("holdId"), str) and (not run["attempt"] or result["holdId"]),
              "缺少外部抓取号")
        run["holdId"] = result["holdId"]
    else:
        match(result, holdId=run["holdId"])
    if run["status"] == "ended":
        match(result, handsFree=True, pending=False)
    if run["metrics"] or any(key in result for key in METRICS):
        check(run["metrics"], "订单缺少逐行 errorCount")
        match(result, input=run["source"], **{k: run[k] for k in METRICS if k != "input"})
    if "retryOf" in run:
        match(result, retryOf=run["retryOf"])
    run["retryOf"] = result.get("retryOf") or ""
    check(isinstance(run["retryOf"], str), "retryOf 无效")


def station(run, rows):
    """C's global sequence is independent of D's event and receipt sequences."""
    check(rows, "缺少 C 许可和终态")
    first = rows[0]
    match(first, kind="enter", reason="D", fresh=True, docked=True, driveLocked=True)
    ends = [r for r in rows if r["kind"] in ("exit", "cancel")]
    check(len(ends) == 1, "C 重复结算或缺少终态")
    end = ends[0]
    complete = run["status"] == "ended"
    match(end, kind="exit" if complete else "cancel")
    locks = 0
    reauthorized = False
    for row in rows:
        match(row, source="C", session=run["session"], epoch=run["epoch"], vehicleId="E50")
        if row is not end and row.get("result"):
            check(isinstance(row["result"], dict) and not row["result"].get("status"), "C 非终态带有结算结果")
        if row["sequence"] > end["sequence"]:
            check(row["kind"] == "reauthorized" or reauthorized and row["kind"] == "first_motion",
                  "C 结束后未重新授权就移动，或有额外操作")
            reauthorized = row["kind"] == "reauthorized"
            continue
        match(row, phase="table", driveLocked=True)
        if row is not first and row is not end:
            match(row, kind="locked")
            locks += 1
        # C may first observe the withdrawal on its final lock sample.
        if complete or row["sequence"] < end["sequence"] - 1:
            match(row, docked=True, fresh=True)
        if row is not end or complete:
            check(all(row.get(k) == first.get(k) for k in ("axle", "heading")), "C 锁定中车位变化")
    check(locks or not complete, "C 完成前没有锁定采样")
    detail = end.get("result") or {}
    check(isinstance(detail, dict), "C 终态内容无效")
    if complete or any(detail.get(k) for k in ("status", "session", "epoch", "task", "reason")):
        match(end, reason="complete" if complete else "aborted")
        match(detail, session=run["session"], epoch=run["epoch"], task="breakfast",
              status="completed" if complete else "aborted", reason=run["reason"], layout=run["layout"],
              attempt=run["attempt"], seed=run["seed"], hand="Right" if run["hand"] else "Left",
              objectId=str(run["objectId"]), holdId=run["holdId"])
        if complete:
            match(detail, handsFree=True, pending=False)
    else:
        match(end, reason=run["reason"])
    run["station"] = dict(enter=first["sequence"], terminal=end["sequence"], kind=end["kind"],
                          reason=end["reason"], locked=locks, resultReason=detail.get("reason") or "")


def audit(orders, stations, *, all_stations=False, require_metrics=False):
    issues, runs, scenarios = [], [], {}
    tickets, ids = Counter(), Counter()
    for path in sorted(orders.rglob("scenario.jsonl")):
        try:
            for row in objects(path):
                key = row["runId"]
                check(isinstance(key, str) and key and key not in scenarios, "场景 runId 缺失或重复")
                check(isinstance(row["scenario"], str) and type(row.get("lateRejected", False)) is bool,
                      "场景标识无效")
                scenarios[key] = row
        except (ValueError, KeyError, OSError, TypeError) as exc:
            issues.append(f"{path} · {exc}")

    for path in sorted(orders.rglob("order-*.result.json")):
        if not path.with_suffix("").with_suffix(".jsonl").is_file():
            issues.append(f"{path} · 缺少订单过程")
    for path in sorted(orders.rglob("order-*.jsonl")):
        try:
            rows = list(objects(path))
            if rows and all(r.get("permission") in ("standalone", "simulated") for r in rows):
                continue
            run = score(rows, require_metrics)
            key = identity(run)
            tickets[key] += 1
            ids[run["runId"]] += 1
            check(tickets[key] == 1 and ids[run["runId"]] == 1, "重复使用 C 许可或 D runId")
            result, = objects(path.with_suffix(".result.json"), single=True)
            receipt(run, result)
            scenario = scenarios.get(run["runId"], {})
            run.update(file=str(path.relative_to(orders)), scenario=scenario.get("scenario", ""),
                       lateRejected=scenario.get("lateRejected", False))
            runs.append(run)
        except (ValueError, KeyError, OSError, TypeError) as exc:
            issues.append(f"{path} · {exc}")
    if not tickets:
        issues.append("没有可对照的 linked 订单")
    for key in scenarios.keys() - ids.keys():
        issues.append(f"{key} · 场景没有对应订单")

    sessions = {session for session, _ in tickets}
    indexes = defaultdict(list)
    indexed = set()
    for path in sorted(stations.rglob("station-index.ndjson")):
        try:
            entries = list(objects(path))
            if not all_stations and not any(r.get("session") in sessions for r in entries):
                continue
            sequence(entries, "sequence")
            session = identity(entries[0])[0]
            check(session not in indexed, "同一会话有多份 C 索引")
            indexed.add(session)
            previous_epoch = 0
            for row in entries:
                match(row, session=session, source="C")
                if "runId" in row:
                    match(row, runId=session)
                key = identity(row)
                check(key[1] >= previous_epoch, "C 序号对应的许可交错或倒退")
                previous_epoch = key[1]
                indexes[key].append(row)
        except (ValueError, KeyError, OSError, TypeError) as exc:
            issues.append(f"{path} · {exc}")
    for key, entries in indexes.items():
        if key not in tickets and any(r.get("kind") == "enter" and r.get("reason") == "D" for r in entries):
            issues.append(f"{key} · C 许可没有对应订单")

    by_id = {run["runId"]: run for run in runs}
    groups = defaultdict(Counter)
    runs.sort(key=identity)
    for run in runs:
        try:
            if run["retryOf"]:
                old = by_id.get(run["retryOf"])
                check(old and old["epoch"] < run["epoch"] and old["status"] == "aborted"
                      and all(old[k] == run[k] for k in ("session", "level", "source")),
                      "retryOf 未指向同会话、来源和关卡中较早的中止订单")
            station(run, indexes.get(identity(run)))
        except (ValueError, KeyError, TypeError) as exc:
            issues.append(f'{run["file"]} · {exc}')
            continue
        group = groups[tuple(run[k] for k in GROUP)]
        group[run["status"]] += 1
        group.update(orders=1, errorCount=run["errorCount"], confirmed=run["confirmed"],
                     lateRejected=int(run["lateRejected"]), retry=int(bool(run["retryOf"])))
    return dict(ok=not issues, issues=issues, runs=runs,
                groups=[dict(zip(GROUP, key), **counts) for key, counts in groups.items()])


LABELS = {
    "start": "接单", "contact": "抓取", "stable": "握稳", "lift": "抬起", "enter": "到垫",
    "release": "松手", "settling": "等待落稳", "rest": "静止", "confirm": "确认",
    "reject": "拒绝", "cancel": "本次失败", "recover": "归位", "aborted": "整单中止",
    "complete": "完成", "pause": "暂停", "resume": "恢复", "push": "推盒", "cleared": "清障",
    "touch_box": "接触蓝盒", "open": "张手", "view_reset": "重置视图", "slide": "滑动", "hint": "提示",
}


def render(report):
    """Self-contained local HTML. Never interpolate unescaped log text into markup."""
    parts = ["""<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>E50 · 早餐订单核对</title>
<style>
body{background:#f4f5ee;color:#183838;font:16px/1.6 system-ui,sans-serif;margin:auto;padding:3vw;max-width:1080px}
article,aside{padding:1em 1.25em;background:white;border-radius:12px;margin:1em 0;overflow-wrap:anywhere}
aside{border-left:5px solid #ba4929}h1,h2,h3{line-height:1.3;margin:.5em 0}
a,summary{color:#076260;cursor:pointer}p{margin:.5em 0}small{color:#52655d}
table{width:100%;border-collapse:collapse;font-variant-numeric:tabular-nums}
td,th{padding:.35em .6em;text-align:left;border-bottom:1px solid #e1e8e1;white-space:nowrap}
th{background:#e3eee7}.scroll{overflow-x:auto}tr.warn{background:#fff0df}tr.good{background:#e6f6ec}
</style><body><header id="top"><b>E50 · 车旁早餐</b>"""]
    runs = report["runs"]
    status = "三份记录一致" if report["ok"] else "发现记录异常"
    parts.append(f'<h1>{status}</h1><p>读取 {len(runs)} 单过程与结果，发现 {len(report["issues"])} 处异常。</p>')
    parts.append("<p>整单中止保留已确认件数。错误次数仅累加拒绝和本次失败。迟到样本由测试夹具单独验证。</p>"
                 "<small>C 按站点序号，D 按订单序号。仅 D 使用从接单起的毫秒数。合成数据只反映软件测试。</small></header>")
    if report["issues"]:
        parts.append("<aside><h2>需复核</h2>" + "".join(f"<p>{escape(e)}</p>" for e in report["issues"]) + "</aside>")
    for source in SOURCES:
        selected = [(i, r) for i, r in enumerate(runs, 1) if r["source"] == source]
        parts.append(f"<h2>{source} · {len(selected)} 单</h2>")
        if not selected:
            continue
        parts.append('<div class="scroll"><table><tr><th>订单</th><th>场景</th><th>结局</th><th>件数</th>'
                     '<th>总用时 / 有效 ms</th><th>错误</th><th>复核</th></tr>')
        for i, run in selected:
            labels = []
            if run["retryOf"]:
                labels.append("重开")
            if run["lateRejected"]:
                labels.append("已拒绝迟到输入")
            if any(e["action"] == "resume" for e in run["timeline"]):
                labels.append("原单恢复")
            labels.append("对齐" if "station" in run else "异常")
            state = "完成" if run["status"] == "ended" else "中止 · " + escape(run["reason"])
            style = ' class="warn"' if run["status"] == "aborted" or "station" not in run else ""
            parts.append(f'<tr{style}><td><a href="#run{i}">{i} · {run["order"]}</a></td>'
                         f'<td>{escape(run["scenario"])}</td><td>{state}</td>'
                         f'<td>{run["confirmed"]}/{run["goal"]}</td>'
                         f'<td>{run["durationMs"]} / {run["activeMs"]}</td><td>{run["errorCount"]}</td>'
                         f'<td>{" · ".join(labels)}</td></tr>')
        parts.append("</table></div>")
    for i, run in enumerate(runs, 1):
        parts.append(f'<article id="run{i}"><h3>{i} · {run["order"]} · {run["source"]} · {escape(run["scenario"])}</h3>')
        parts.append(f'<p>会话 {escape(run["session"])}　许可 {run["epoch"]}　订单 {escape(run["runId"])}</p>')
        if run["retryOf"]:
            parts.append(f'<p>重开自 {escape(run["retryOf"])}</p>')
        if run["lateRejected"]:
            parts.append("<p>夹具断言通过，拒绝上一局迟到样本。</p>")
        if "station" in run:
            c = run["station"]
            parts.append(f'<p>C　#{c["enter"]} 接单 → 驾驶锁定 {c["locked"]} 次采样 → #{c["terminal"]} '
                         f'{escape(c["kind"])} · {escape(c["reason"])} {escape(c["resultReason"])}</p>')
        label = "已核对结果统计" if run["metrics"] else "旧版结果，按过程重新统计"
        parts.append(f'<p>D　{run["status"]} · {escape(run["reason"])}　{run["confirmed"]}/{run["goal"]} 件　'
                     f'{run["attempt"]} 次尝试　{run["errorCount"]} 次错误　{label}</p>')
        parts.append(f'<small>{escape(run["file"])}</small><details><summary>展开操作过程</summary>'
                     '<div class="scroll"><table><tr><th>序号</th><th>总计 / 有效 ms</th><th>抓取号</th>'
                     '<th>物品</th><th>动作</th><th>原因</th><th>累计件数</th><th>累计错误</th></tr>')
        for e in run["timeline"]:
            action = e["action"]
            css = "warn" if action in ("cancel", "reject", "aborted") else "good" if action in ("confirm", "complete") else ""
            item = {601: "杯", 602: "吐司", 603: "蓝盒"}.get(e["objectId"], e["objectId"])
            parts.append(f'<tr class="{css}"><td>{e["seq"]}</td><td>{e["ms"]} / {e["activeMs"]}</td>'
                         f'<td>{e["ticket"]}</td><td>{item}</td><td>{LABELS[action]} · {action}</td>'
                         f'<td>{escape(e["reason"])}</td><td>{e["confirmed"]}</td><td>{e["errorCount"]}</td></tr>')
        parts.append('</table></div></details><a href="#top">返回概览</a></article>')
    return "\n".join(parts + ["</body></html>"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("orders", "stations", "out"):
        parser.add_argument("--" + name, required=True, type=Path)
    parser.add_argument("--all-stations", action="store_true", help="Include C sessions without any D order")
    parser.add_argument("--require-metrics", action="store_true", help="Require per-event and receipt counters")
    args = parser.parse_args()
    if not args.orders.is_dir() or not args.stations.is_dir():
        parser.error("Both log roots must be directories")
    report = audit(args.orders, args.stations, all_stations=args.all_stations,
                   require_metrics=args.require_metrics)
    args.out.mkdir(parents=True, exist_ok=True)
    (args.out / "audit.html").write_text(render(report), encoding="utf-8")
    (args.out / "audit.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f'{len(report["runs"])} orders, {len(report["issues"])} issues')
    return int(not report["ok"])


if __name__ == "__main__":
    raise SystemExit(main())
