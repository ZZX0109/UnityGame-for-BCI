"""离线复盘 R3/W02 TrackedDesk 日志。只读取指定文件，无网络或硬件依赖。"""
import argparse
import csv
from collections import Counter, defaultdict
import json
import math
from pathlib import Path
import re
import sys

SCHEMA = "tracked-training/1"
HANDS = {0: "左", 1: "右"}
REASONS = {
    "opened": "系统判为张开，意图待核",
    "tracking_lost": "追踪或输入有效性丢失",
    "crossed_solid": "系统判为穿过实体",
    "opposition_lost": "失去相向支撑",
    "support_timeout": "弱支撑恢复超时",
    "host_unconfirmed": "持有未获连续确认",
    "spring_drift": "刚体跟随偏差过大",
}
SOURCES = {"Unity/batch-simulation", "XRHands/inferred", "synthetic/test"}
KEYS = ["场次", "来源", "尝试", "任务", "物体"]
MAIN = ["事件号"] + KEYS + ["物理步", "原持有手", "仍持有手", "事件", "解除帧原因", "解释", "边界", "输入行"]
EXTRA = ("observedAt dynamicAt dynamicSequence leftSequence rightSequence epoch owner secondHolder "
         "fresh stale trackedLeft trackedRight scorePaused grip support leftPairs rightPairs "
         "crossLeft crossRight leftGapMm rightGapMm anchorDriftMm leftDigitMm rightDigitMm "
         "releaseReason success trayDrop gripPolicy recoveryKind").split()


def validate_optional(row, line):
    # Keep free text (e.g. a user's annotation in a future schema) out of exports.
    for key in ("grip", "releaseReason", "gripPolicy", "recoveryKind"):
        code = row.get(key)
        if code is not None and (not isinstance(code, str) or not re.fullmatch(r"[A-Za-z0-9_-]{0,64}", code)):
            raise ValueError(f"第 {line} 行 {key} 需为状态代码")
    for key in ("fresh", "success", "trayDrop"):
        if row.get(key) is not None and type(row[key]) is not bool:
            raise ValueError(f"第 {line} 行 {key} 需为布尔值")
    for key in ("dynamicSequence", "leftSequence", "rightSequence", "support",
                "leftPairs", "rightPairs", "crossLeft", "crossRight"):
        if row.get(key) is not None and type(row[key]) is not int:
            raise ValueError(f"第 {line} 行 {key} 需为整数")
    for key in ("leftDigitMm", "rightDigitMm", "leftGapMm", "rightGapMm",
                "observedAt", "dynamicAt", "physicsDt", "anchorDriftMm"):
        value = row.get(key)
        if value is None:
            continue
        values = value if key.endswith("DigitMm") else [value]
        if not isinstance(values, list) or any(type(x) not in (float, int) or not math.isfinite(x)
                                               for x in values):
            raise ValueError(f"第 {line} 行 {key} 需为有限数值")


def parse(path):
    """每个文件是一场。顺序处理，避免把旧版本或破损日志误报成零次掉落。"""
    groups = defaultdict(list)
    counts = Counter()
    with path.open(encoding="utf-8-sig") as stream:
        for line, raw in enumerate(stream, 1):
            if not raw.strip():
                continue
            try:
                row = json.loads(raw)
            except ValueError:
                raise ValueError(f"第 {line} 行不是完整 JSON，请检查日志是否截断") from None
            if not isinstance(row, dict):
                raise ValueError(f"第 {line} 行需为 JSON 对象")
            if row.get("schema") != SCHEMA:
                if str(row.get("schema", "")).startswith("tracked-training"):
                    raise ValueError(f"第 {line} 行训练日志版本不兼容")
                counts["ignored"] += 1
                continue
            for k in ("step", "attempt", "mode", "id", "epoch", "owner", "secondHolder"):
                if type(row.get(k)) is not int:
                    raise ValueError(f"第 {line} 行缺少有效 {k}，请使用 R3/W02 训练日志")
            if not isinstance(row.get("source"), str) or row["source"] not in SOURCES or not all(
                type(row.get(k)) is bool for k in ("stale", "scorePaused", "trackedLeft", "trackedRight")
            ):
                raise ValueError(f"第 {line} 行来源或字段不兼容，拒绝旧版日志")
            a, b = row["owner"], row["secondHolder"]
            if (a not in (-1, 0, 1) or b not in (-1, 0, 1)
                    or (b >= 0 and (a == b or a < 0)) or row["mode"] not in range(7)):
                raise ValueError(f"第 {line} 行持有手或任务编号无效")
            validate_optional(row, line)
            k = row["source"], row["attempt"], row["mode"], row["id"]
            rows = groups[k]
            if rows and row["step"] <= rows[-1][1]["step"]:
                if row == rows[-1][1]:
                    counts["duplicate"] += 1
                    continue
                raise ValueError(f"第 {line} 行出现倒序或同一步冲突，请拆开场次并检查日志")
            rows.append((line, row))
            counts["valid"] += 1
    if not groups:
        raise ValueError("无可用 R3/W02 训练记录。旧单杯、桌面评估和其他日志不适用")
    return groups, counts


def holders(row):
    return {row["owner"], row["secondHolder"]} - {-1}


def clean(value):
    if value is None or (isinstance(value, float) and not math.isfinite(value)):
        return ""
    if isinstance(value, list):
        return "|".join("" if x == 9999 else str(clean(x)) for x in value)
    if isinstance(value, str) and value.lstrip().startswith(("=", "+", "-", "@")):
        return "'" + value
    return value


def diagnostic(row, name):
    value = row.get(name)
    if name in ("leftGapMm", "rightGapMm") and value == 9999:
        return ""
    return clean(value)


def row_warnings(row):
    result = set()
    if row["stale"]:
        result.add("stale")
    if row["scorePaused"]:
        result.add("score_paused")
    for side in ("Left", "Right"):
        if not row["tracked" + side]:
            result.add(side.lower() + "_untracked")
    return result


def review(groups, session, radius, events, context, stats, counts):
    summaries = []
    for key, rows in groups.items():
        base = [session, *key]
        warnings = row_warnings(rows[0][1])
        first = None
        for i in range(1, len(rows)):
            _, before = rows[i - 1]
            line, after = rows[i]
            flags = row_warnings(after) | row_warnings(before)
            if before["epoch"] != after["epoch"]:
                flags.add("epoch_change")
            warnings.update(flags)
            if after["step"] != before["step"] + 1:
                counts["gaps"] += 1
                warnings.add("missing_steps")
                continue
            old, new = holders(before), holders(after)
            if not old or not old - new:
                continue
            boundary = "追踪坐标系或代次变化" if before["epoch"] != after["epoch"] else ""
            # 一个物体只记一行。双手同时失去一件物体不能成为两次掉落。
            prior = "".join(HANDS[h] for h in sorted(old))
            remain = "".join(HANDS[h] for h in sorted(new))
            kind = "解除持有" if not new else "仍有手持有"
            reason = after.get("releaseReason") if not new else None
            if not isinstance(reason, str):
                reason = ""
            desc = REASONS.get(reason, "未识别的代码" if reason else "")
            number = len(events) + 1
            events.append([number, *base, after["step"], prior, remain, kind,
                           clean(reason), desc, boundary, line])
            stats[tuple(base + [prior, kind, clean(reason), boundary])] += 1
            if not new and first is None:
                if "missing_steps" in warnings:
                    flags.add("earlier_gap")
                first = dict(step=after["step"], line=line, contextEvent=number,
                             owner=before["owner"], secondHolder=before["secondHolder"],
                             epoch=after["epoch"], releaseReason=reason or None,
                             observedAt=after.get("observedAt"), dynamicAt=after.get("dynamicAt"),
                             anchorDriftMm=after.get("anchorDriftMm"), warnings=sorted(flags))
            # 缺步不插值，剔除跨缺口的上下文；同一步的重复行在读入时已去除。
            for j in range(max(0, i - radius), min(len(rows), i + radius + 1)):
                lineno, r = rows[j]
                if r["step"] - after["step"] != j - i:
                    continue
                context.append([number, j - i, *base, r["step"], lineno,
                                *[diagnostic(r, k) for k in EXTRA]])
        status = "observed" if first else (
            "release_not_observed" if any(holders(r) for _, r in rows) else "never_held")
        summary = dict(zip(("session", "source", "attempt", "mode", "id"), base))
        policies = {r.get("gripPolicy") for _, r in rows}
        if len(policies) != 1:
            raise ValueError("同一物体试次出现多个抓取策略，请拆分记录")
        policy = policies.pop()
        # Only disclose supported policy codes. Older logs did not identify their policy.
        if policy not in ("baseline", "pour_guard_1"):
            policy = None
        summary.update(status=status, firstRelease=first, warnings=sorted(warnings), gripPolicy=policy)
        summaries.append(summary)
    return summaries


def write_csv(path, header, values):
    with path.open("x", encoding="utf-8-sig", newline="") as handle:
        writer = csv.writer(handle)
        writer.writerow(header)
        writer.writerows(values)


def run(inputs, out, radius=4):
    if not 1 <= radius <= 50:
        raise ValueError("上下文窗口需为 1 至 50 步")
    if len(set(p.resolve() for p in inputs)) != len(inputs):
        raise ValueError("请勿重复传入同一文件")
    events, context, stats, audits, first = [], [], Counter(), [], []
    for n, path in enumerate(inputs, 1):
        session = f"S{n:03d}"
        try:
            groups, counts = parse(path)
        except ValueError as exc:
            raise ValueError(f"{session} {exc}") from None
        start = len(events)
        first.extend(review(groups, session, radius, events, context, stats, counts))
        audits.append([session, counts["valid"], counts["ignored"], counts["duplicate"],
                       counts["gaps"], len(groups), len(events) - start])
    out.mkdir(parents=True, exist_ok=False)
    write_csv(out / "events.csv", MAIN, events)
    write_csv(out / "context.csv", ["事件号", "相对步", *KEYS, "物理步", "输入行", *EXTRA], context)
    write_csv(out / "summary.csv", [*KEYS, "原持有手", "事件", "解除帧原因", "边界", "次数"],
              [list(k) + [v] for k, v in stats.items()])
    write_csv(out / "quality.csv", ["场次", "有效记录", "其他格式行", "去重行", "缺步边界",
                                    "分组数", "事件总数含仍有手持有"], audits)
    with (out / "first-release.json").open("x", encoding="utf-8") as handle:
        json.dump(first, handle, indent=2, allow_nan=False)
        handle.write("\n")
    return len(events), sum(r[4] for r in audits)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inputs", nargs="+", type=Path, help="一个或多个已脱敏的 NDJSON 训练文件，每文件一场")
    parser.add_argument("--out", required=True, type=Path, help="新输出目录，必须尚不存在")
    parser.add_argument("--window", type=int, default=4, help="前后文物理步数，默认各 4 步")
    args = parser.parse_args()
    try:
        total, gaps = run(args.inputs, args.out, args.window)
    except FileExistsError:
        sys.exit("输出目录已存在，请换新目录以免覆盖")
    except (OSError, ValueError) as exc:
        sys.exit("无法复盘：" + str(exc))
    print(f"共 {total} 条持有变化记录（包含仍有手持有）。缺步边界 {gaps} 处，未跨缺步推断。")
    print("首个解除帧的系统记录不等于本人意图，也不证明物体落地。请结合录像复核。")


if __name__ == "__main__":
    main()
