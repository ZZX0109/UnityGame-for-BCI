"""Offline engineering study bundle. No device control or physiological recordings."""

import argparse
from html import escape
import json
from pathlib import Path

from cue_review import BUDGET_PER_MIN, GRID, compare_sessions, cost, gaze_baseline, review_phase
from design_tasks import design, physics_cases
from fit_replay import FIXTURES, cylinder_matrix, lower_demo, try_on
from hand_evidence import dimensions, finger_identity, wrist_benchmark
from lab import json_text
from interface_review import decide
from sync_trials import LIMITS, STEP_S
from synthetic_study import fixtures


def evaluate(doc):
    if doc["schema"] != "engineering-study/1" or doc["origin"] != "synthetic":
        raise ValueError("synthetic engineering-study/1 only")
    fit = try_on()
    return dict(
        schema="engineering-results/1",
        origin="synthetic",
        control_enabled=False,
        protocol=dict(
            sync_limits=LIMITS, threshold_grid=GRID, window_s=STEP_S, rest_budget_per_min=BUDGET_PER_MIN
        ),
        geometry=design(doc),
        multimodal=compare_sessions(doc["sessions"]),
        gaze=gaze_baseline(doc["gaze"]),
        phases=[review_phase(row) for row in doc["phases"]],
        cost=cost(doc["costs"]),
        wrist=wrist_benchmark(doc["wrist"]),
        fingers=finger_identity(doc["prompts"]),
        gloves=dimensions(doc["gloves"]),
        fit=fit,
        fit_matrix=dimensions(fit["rows"]),
        pinch=cylinder_matrix(),
        lower=lower_demo(),
        interfaces=decide(doc["interfaces"]),
        physics=None,
    )


def fmt(value):
    if value is None:
        return "—"
    if isinstance(value, bool):
        return "是" if value else "否"
    if isinstance(value, float):
        return f"{value:.4g}"
    if isinstance(value, (tuple, list)):
        return " / ".join(map(fmt, value))
    return escape(str(value))


def table(captions, rows):
    header = "".join("<th>" + escape(cell) + "</th>" for cell in captions.split("|"))
    body = "".join("<tr>" + "".join("<td>" + fmt(v) + "</td>" for v in row) + "</tr>" for row in rows)
    return f"<div class='scroll'><table><thead><tr>{header}</tr></thead><tbody>{body}</tbody></table></div>"


def seat_plot(rows, side):
    points = [r for r in rows if r["side"] == side]
    labels = dict(joystick="操纵杆", armrest="扶手", cup1="杯一", cup2="杯二", cup3="杯三")
    colors = dict(reachable="#08766b", outside_radius="#be4335", solver_unresolved="#9c6e09")

    def xy(p):
        return 180 + p[2] * 285, 229 - p[0] * 255

    x, y = xy(points[0]["shoulder_m"])
    shapes = [
        f'<circle cx="{x}" cy="{y}" r="6" fill="#31496b"/><text x="{x + 10}" y="{y + 5}">肩</text>'
    ]
    for r in points:
        a, b = xy(r["target_m"])
        color = colors[r["state"]]
        shapes.append(
            f'<line x1="{x}" y1="{y}" x2="{a}" y2="{b}" stroke="#d2dce4"/>'
            f'<circle cx="{a}" cy="{b}" r="6" fill="{color}"/>'
            f'<text x="{a + 10}" y="{b + 4}" fill="{color}">{labels[r["name"]]}</text>'
        )
    return (
        '<svg viewBox="0 0 360 260" aria-label="座位俯视图"><text x="12" y="22">'
        + ("左侧" if side == 1 else "右侧")
        + " · 上方为前</text>"
        + "".join(shapes)
        + "</svg>"
    )


def curve(values, caption):
    scale = max(values) or 1.0
    path = " ".join(
        f"{14 + i * 330 / max(1, len(values) - 1):.1f},{136 - 98 * v / scale:.2f}"
        for i, v in enumerate(values)
    )
    return (
        f'<svg viewBox="0 0 360 160"><text x="14" y="21">{escape(caption)}　峰值 {scale:.3g}</text>'
        f'<path d="M14 38V136H344" fill="none" stroke="#a4b7c3"/>'
        f'<polyline fill="none" stroke="#08766b" stroke-width="2" points="{path}"/></svg>'
    )


def html(report):
    modes = {
        "gaze_motion": "眼动＋动作",
        "plus_emg": "再加肌电",
        "plus_eeg": "再加脑电",
        "eeg_only": "仅脑电",
    }
    states = {
        "unknown": "证据缺失",
        "emg_without_motion": "有肌电事件，未见运动",
        "no_motion_seen": "未见运动",
        "motion_after_command": "命令后运动",
        "motion_seen": "观察到运动",
    }
    phases = {"bare": "裸手", "worn": "穿戴", "assisted": "辅助", "withdrawn": "撤辅助"}
    m = report["multimodal"]
    geometry = report["geometry"]
    body = [
        """<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
<title>上肢实验记录</title>
<style>
body{margin:0;background:#f2f6f7;color:#1d3544;font:15px/1.65 system-ui,sans-serif;font-variant-numeric:tabular-nums}
main{max-width:1100px;margin:auto;padding:24px 3vw}h1{margin:8px 0}h2{font-size:19px;margin:0}
article,header{padding:22px;border-radius:15px;background:white;margin-bottom:16px;border:1px solid #d9e5e9}
header{background:#0f3445;color:white}header b{letter-spacing:.09em;color:#85e0d2}
nav a{color:white;margin-right:22px}details{margin-top:14px}summary{cursor:pointer;color:#086754}
.scroll{overflow:auto}table{width:100%;font-size:14px;white-space:nowrap;border-collapse:collapse}
th,td{text-align:left;padding:7px 12px;border-bottom:1px solid #dee7ea}th{background:#e8f3f1}
svg{width:48%;background:#f6f9fa;border-radius:12px;font-size:13px;margin:1%}
@media(max-width:650px){svg{width:100%}article,header{padding:14px}h1{font-size:24px}}
</style><main><header><b>BIOMECHANICS LAB　 ·　离线合成实验</b><h1>上肢负载与训练复盘</h1>
<p>使用模拟轨迹与构造的信号特征。破折号表示未测或不适用，不能解释为零。禁止用这些数值判断个人能力或控制设备。</p>
<nav><a href="#session">时钟与动作</a><a href="#fit">佩戴与抓放</a><a href="#reach">支撑和可达性</a><a href="#physics">物理对照</a></nav></header>
<article id="session"><h2>01　时钟质量与跨日对照</h2>
<p>四路特征共享时间窗。若某路校时失败，整段停止融合。调参日和留出日分开，静息误启动预算为每分钟 1 次，负例不允许启动。</p>"""
    ]
    accepted = sum(r["accepted"] for r in m["audit"].values())
    body.append(f"<p>时钟合格 {accepted} / {len(m['audit'])} 段，排除 {len(m['excluded'])} 组。</p>")
    body.append(
        table(
            "任务|侧别|配对人数|预算超限|平衡召回差|95% 区间|退化人数",
            [
                (
                    r["condition"],
                    r["side"],
                    r["people"],
                    r["outside_budget"],
                    r["mean_delta"],
                    r["ci95"],
                    r["worse"],
                )
                for r in m["groups"]
            ],
        )
    )
    body.append(
        "<p>差值为再加脑电减去再加肌电。仅为程序自检，不能据此采用脑电。按时间顺序记录第一次启动，拒判和反向都不算命中。</p>"
    )
    body.append(
        "<details><summary>核对时钟偏差与缺包</summary>"
        + table(
            "会话|信号|偏移 s|漂移 ppm|验证误差 ms|丢失率|拒绝原因",
            [
                (
                    sid,
                    k,
                    r.get("offset_s"),
                    r.get("drift_ppm"),
                    r.get("holdout_error_ms"),
                    r.get("missing_fraction"),
                    r["rejected"] or None,
                )
                for sid, a in m["audit"].items()
                for k, r in a["streams"].items()
            ],
        )
        + "</details>"
    )
    body.append(
        "<details><summary>按试次条件检查阈值和误启动</summary>"
        + table(
            "组别|方案|阈值|误启动/分|张手召回|握合召回|拒判|反向|命中 P95 秒",
            [
                (
                    (subject["subject"], subject["condition"]),
                    modes[k],
                    r["threshold"],
                    r["false_per_min"],
                    r["recall"]["open"],
                    r["recall"]["close"],
                    len(r["rejected"]),
                    len(r["reversed"]),
                    r["latency_p95_s"],
                )
                for subject in m["people"]
                for k, r in subject["methods"].items()
            ],
        )
        + "</details></article>"
    )
    body.append(
        "<article><h2>02　尝试、辅助、运动与结果</h2><p>时间单位为秒。否表示观察期内未见该事件。先后关系不能证明主观意图或辅助导致运动。</p>"
    )
    body.append(
        table(
            "阶段|肌电事件|辅助命令|动作回读|记录|任务完成",
            [
                (phases[r["stage"]], *r["events"].values(), states[r["state"]], r["completed"])
                for r in report["phases"]
            ],
        )
    )
    body.append(
        "<details><summary>同批有效试次和准备开销</summary>"
        + table(
            "组别|方案|准备秒数|重校|有效|与基线配对|新增命中",
            [
                (
                    r["group"],
                    modes[r["method"]],
                    r["setup_s"],
                    r["recalibrations"],
                    r["valid"],
                    r["paired"],
                    r["extra_hits"],
                )
                for r in report["cost"]
            ],
        )
        + "</details></article>"
    )
    body.append(
        '<article id="fit"><h2>03　腕指、尺寸与抓放</h2><p>外部抓力误差单位为 N。独立留出物体和手型，缺指尖通道的试次不参与拟合。</p>'
    )
    body.append(
        table(
            "侧别|训练|留出|排除|经验基线 MAE|肌腱特征 MAE",
            [
                (
                    r["side"],
                    r["train"],
                    r["test"],
                    len(r["excluded"]),
                    (r["mae_n"] or {}).get("empirical"),
                    (r["mae_n"] or {}).get("tendon"),
                )
                for r in report["wrist"]
            ],
        )
    )
    body.append(
        "<p>五指提示随机化，按新对象报告平衡准确率。比较提示前、视觉线索和想象窗口，控制输出始终关闭。</p>"
    )
    body.append(
        table(
            "编号|提示前|视觉|想象|想象对最强对照的差值区间",
            [
                (r["subject"], *r["balanced_accuracy"].values(), r["delta_vs_best_control_ci95"])
                for r in report["fingers"]["subjects"]
            ],
        )
    )
    body.append(
        "<details><summary>分尺码间隙与复测</summary>"
        + table(
            "侧别 / 尺码 / 样机 / 部位 / 姿势 / 来源|干涉|缺测|复核",
            [
                (r["key"], r["interference"], r["missing"], r["review"])
                for r in report["gloves"] + report["fit_matrix"]
            ],
        )
        + "</details>"
    )
    tests = []
    for model in FIXTURES:
        for preset in (False, True):
            for assist in (False, True):
                runs = [
                    r
                    for r in report["pinch"]
                    if (r["model"], r["preset"], r["assist"]) == (model, preset, assist)
                ]
                tests.append(
                    (
                        model,
                        preset,
                        assist,
                        len(runs),
                        *(
                            sum(r[k] is not None for r in runs)
                            for k in ("contact_s", "stable_s", "lifted_s", "released_s")
                        ),
                    )
                )
    body.append(
        "<details><summary>三类代理夹具 · 38 mm 圆柱</summary>"
        + table("夹具|预摆|辅助|次数|接触|持稳|抬起|释放", tests)
        + "</details></article>"
    )
    body.append(
        '<article id="reach"><h2>04　座椅与支撑点</h2><p>绿色为找到位置解，红色为超出最大伸距，黄色为求解未收敛。俯视图按前后、左右位置绘制，求解时使用三维坐标。</p>'
    )
    for rows in geometry["seats"]:
        body.extend(seat_plot(rows, side) for side in (1, 2))
    body.append(
        "<details><summary>肘部负载比较</summary>"
        + table(
            "腕目标 m|可达|反力 N|支点比例|净力矩 N·m|出现排序翻转的支点对数",
            [
                (
                    r["target_m"],
                    r["reachable"],
                    r.get("reaction_n"),
                    r.get("fractions"),
                    r["required_nm"],
                    sum(p["observed_reversal"] for p in r["pairs"]) if "pairs" in r else None,
                )
                for r in geometry["matrix"]
            ],
        )
        + "</details></article>"
    )
    body.append('<article id="physics"><h2>05　机械臂与双指物理对照</h2>')
    body.append(
        curve(
            [r["jacobian_error_m_rad"] for r in geometry["error_curve"]], "角度扫描 · 雅可比误差 m/rad"
        )
    )
    if report["physics"]:
        sim = report["physics"]
        body.append(curve([p[2] for p in sim["pd"]["samples_t_q_error"]], "时间扫描 · 末端误差 m"))
        body.append(
            table(
                "摩擦|双侧接触 s|首次失去双侧接触 s|首次重新接触 s|抬升至释放间不足双垫的步数|达到 25 mm|保持窗峰差 m|双侧接触时峰差 m|提前掉落",
                [
                    (
                        r["friction"],
                        r["first_dual_contact_s"],
                        r["first_loss_after_lift_start_s"],
                        r["first_dual_recontact_s"],
                        r["nondual_steps_lift_to_release"],
                        r["raised_25mm"],
                        r["peak_hold_slip_m"],
                        r["peak_dual_hold_slip_m"],
                        r["drop_before_release"],
                    )
                    for r in sim["contacts"]
                ],
            )
        )
        if sim["paired"] is not None:
            body.append(
                table(
                    "摩擦|排除原因|首次单垫或双垫差 s|双侧接触差 s|失握差 s|保持窗峰差变化 m|双侧接触时峰差变化 m|双引擎接触数分歧步数|Unity 重叠与接触分歧步数|事件分歧",
                    [
                        (
                            r.get("friction"),
                            r.get("excluded"),
                            r.get("delta_first_pad_s"),
                            r.get("delta_first_contact_s"),
                            r.get("delta_first_loss_s"),
                            r.get("delta_peak_slip_m"),
                            r.get("delta_peak_dual_slip_m"),
                            r.get("pad_count_difference_steps"),
                            r.get("unity", {}).get("overlap_disagreement_steps"),
                            r.get("event_discrepancies"),
                        )
                        for r in sim["paired"]
                    ],
                )
            )
        else:
            body.append("<p>无 Unity 导出文件，跨引擎对照未测。</p>")
    else:
        body.append("<p>未运行 MuJoCo。需要物理依赖和 --physics 参数。</p>")
    body.append(
        "<h2>06　仿真接口评审</h2><p>仅比较相同场景、帧数和故障集合的离线记录。没有明确新增需求或缺测时保留原方案。</p>"
    )
    body.append(
        table(
            "方案|部署工时|延迟 P95 毫秒|最慢恢复毫秒|新增能力|原因",
            [
                (
                    k,
                    (r["summary"] or {}).get("deployment_h"),
                    (r["summary"] or {}).get("latency_p95_ms"),
                    (r["summary"] or {}).get("worst_recovery_ms"),
                    r["demonstrated_gain"],
                    r["reason"],
                )
                for k, r in report["interfaces"]["candidates"].items()
            ],
        )
    )
    return "".join(body) + "</article></main></html>"


def main(args=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--input", type=Path, help="synthetic engineering-study/1 JSON")
    parser.add_argument("--physics", action="store_true")
    parser.add_argument("--unity", type=Path, help="optional synthetic pinch/1 Unity export")
    opt = parser.parse_args(args)
    if opt.out.exists() or opt.unity and not opt.physics:
        parser.error("choose new directory and use --physics with --unity")
    try:
        doc = json.loads(opt.input.read_text(encoding="utf-8-sig")) if opt.input else fixtures()
        result = evaluate(doc)
        unity = json.loads(opt.unity.read_text(encoding="utf-8-sig")) if opt.unity else None
        opt.out.mkdir(parents=True)
        if opt.physics:
            result["physics"] = physics_cases(opt.out, unity)
        if not opt.input:
            (opt.out / "fixture.json").write_text(json_text(doc), encoding="utf-8")
        (opt.out / "study.json").write_text(json_text(result), encoding="utf-8")
        (opt.out / "index.html").write_text(html(result), encoding="utf-8")
    except (KeyError, ValueError, TypeError, ImportError, OSError, ArithmeticError) as exc:
        parser.error(str(exc))
    print(opt.out / "index.html")
    if opt.unity and any("excluded" in r for r in result["physics"]["paired"]):
        raise SystemExit(2)


if __name__ == "__main__":
    main()
