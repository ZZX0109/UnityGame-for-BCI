"""Generate a de-identified Markdown comparison from local validation/retest JSON."""
from pathlib import Path
import json

from Tools.R3A.contract import obj, write_json

from .search import direction_eligible, trace_guard


def _fmt(value):
    if value is None:
        return "未测"
    if isinstance(value, float):
        return f"{value:.3f}"
    return str(value)


def _table(summary):
    fields = [
        ("cue", "correct"), ("cue", "open_correct"), ("cue", "close_correct"),
        ("cue", "rest_active"), ("cue", "rejected"), ("cue", "direct_correct"),
        ("trace", "rest_entries"), ("trace", "rest_affected"),
        ("trace", "rest_active_s"), ("trace", "open_hit"),
        ("trace", "close_hit"), ("trace", "clean"),
        ("trace", "correct_start"), ("trace", "opposite"),
        ("trace", "latency_median_ms"), ("trace", "latency_p95_ms"),
        ("trace", "step_median_ms"), ("trace", "step_p95_ms"),
    ]
    lines = ["|方法|提示/540|张手/180|握拳/180|静息判动作|拒判|方向/360|静息启动|受影响静息段|静息活动秒|连续张手|连续握拳|无反向|正确启动|反向段|延迟中位ms|延迟P95 ms|单步中位ms|单步P95 ms|",
             "|---|" + "---:|" * len(fields)]
    for method, result in summary.items():
        values = [_fmt(result[group].get(key)) for group, key in fields]
        lines.append("|" + method + "|" + "|".join(values) + "|")
    return "\n".join(lines)


def generate(search_dir, test_dir, out):
    selection = obj(Path(search_dir) / "selection.json")
    summary = obj(Path(test_dir) / "summary.json") if test_dir else None
    intervals = obj(Path(test_dir) / "intervals.json") if test_dir else None
    per_subject = obj(Path(test_dir) / "by-subject.json") if test_dir else None
    primary = selection["primary_method"]
    if summary is None:
        recommendation = "证据不足"
        guard = {"tested": False}
    elif primary == "upstream":
        recommendation = "保留原版"
        guard = {"tested": True, "reason": "验证集没有候选通过全部保护条件"}
    else:
        passed, delay_cost, failures = trace_guard(summary[primary], summary["upstream"])
        recommendation = "建议进入整合评审" if passed else "保留原版"
        guard = {"tested": True, "passed": passed, "delay_cost": delay_cost, "failures": failures}
    lines = [
        "# R3C EEG 算法性能对照", "",
        "> 同一 Ofner2017 历史回放；R09–10 已被历史实验反复查看，仅为冻结回归，不是全新盲测。", "",
        f"**结论：{recommendation}。** 主候选：`{primary}`；方向候选：`{selection['direction_candidate'] or '无'}`；连续候选：`{selection['continuous_candidate'] or '无'}`。", "",
        "## 固定历史回归", "",
        _table(summary) if summary else "未测：尚未提供冻结复测输出。", "",
        "所有提示任务分母为 540（每类 180）；方向诊断分母 360。连续静息为 180 个两秒评分窗，共 360 秒，不能外推为自由静息全天表现。", "",
        "## 验收保护", "", "```json", json.dumps(guard, ensure_ascii=False, indent=2), "```", "",
        "保护条件：首次受影响静息段和总误启动均减少；静息活动、反向和方向翻转不增加；张手、握拳、正确启动及无反向命中不下降。P95 延迟增加超过 250 ms 单独记为代价。", "",
        "## 逐人配对区间与敏感性", "",
    ]
    if intervals:
        lines.extend(["|比较|差值|95%百分位区间|改善人数|退化人数|最大退化|", "|---|---:|---|---:|---:|---:|"])
        for name, value in intervals.items():
            lines.append(f"|{name}|{_fmt(value['difference'])}|[{_fmt(value['ci95'][0])}, {_fmt(value['ci95'][1])}]|{value['improved_subjects']}|{value['worsened_subjects']}|{_fmt(value['max_regression'])}|")
        lines.extend(["", "区间按受试者配对重采样 10,000 次，随机种子 20261222；滑动窗口不作为独立样本。逐人完整结果与逐排除敏感性保存在受控本机 `by-subject.json` 和 `intervals.json`。", ""])
    else:
        lines.extend(["未测。", ""])
    lines.extend([
        "## 结果解释边界", "",
        "分数未经临床或在线概率校准；验证集仅用于冻结选择。没有新受试者、独立日期、快速重复动作或真实连续自由静息数据，因此不作在线泛化、安全性或临床结论。任何候选均未接入 Unity、设备或默认解码器。", "",
    ])
    out = Path(out)
    out.mkdir(parents=True, exist_ok=True)
    (out / "RESULTS.md").write_text("\n".join(lines), encoding="utf8")
    write_json(out / "report.json", {"recommendation": recommendation, "primary": primary,
                                     "guard": guard, "summary": summary})
    return recommendation
