"""Build the offline handoff page. Only Python's standard library is needed."""
import json
import argparse
import random
import statistics
import unittest
from pathlib import Path
import grip
import signals
import motion

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
REFS = json.loads((HERE / "refs.json").read_text(encoding="utf8"))
BASE = "https://github.com/ZZX0109/UnityGame-for-BCI/blob/"
TITLE = "ResearchHub.html"


def catalog():
    entries = []

    def add(i, code, name, entry, check):
        ref = REFS[i]
        entries.append(dict(code=code, name=name, entry=entry, check=check,
                            branch=ref["branch"], sha=ref["sha"], cmd=ref["cmd"],
                            url=BASE+ref["sha"]+"/Docs/"+ref["docs"], separate=i<2))

    for code, label, test in [
        ("D", "三维抓握与掌内换姿", "Key roll 切换 Manual 和 Plan，丢食指，观察接触与滑移。"),
        ("B", "机械结构与工具", "Key 或 Driver，检查偏心重试、反转及失去接触。"),
        ("C", "柔性物体", "切换毛巾 5、7、9 网格，测试提前松手与失追。"),
        ("A", "表面肌电开合", "区分合成与记录回放，注入断流，重开后检查旧动作。"),
        ("E", "全身重建", "切换头腕、骨盆、双踝输入，分别看实测和估计。"),
        ("F", "虚拟外骨骼", "同一输入对照辅助策略，记录到达误差与辅助功。"),
    ]:
        add(3, code, label, "Neuralife/R6/Open Lab → "+code, test)
    for code, label, test in [
        ("Unlock","坐姿取钥匙并开锁","先看合成整段，再中途松手。连续实录完整链仍未通过。"),
        ("X01","肌电开门","静息不触发，预设腕轨迹单独标记。"),
        ("X02","换姿与插锁","故意偏位，同一对象不应瞬移。"),
        ("X03","剪纸与穿扣","刀背不应计分，检查布孔支撑。"),
        ("X04","坐姿辅助伸手","轴偏、不可达与取消分别复现。"),
        ("X05","坐姿取放","过早闭合不得延迟自动执行。"),
    ]:
        add(3, code, label, "Neuralife/R6/Open Lab → "+code, test)
    for n, (name, check) in enumerate([
        ("坐姿踩踏与步态","左右相位与丢帧"),("镜像与双侧协同","手侧与镜像"),
        ("躯干与伸手轨迹","相同终点、不同躯干位移"),("左右空间搜索","左右目标与漏选"),
        ("隐藏手与位置再现","隐藏后的位置偏差"),("虚拟轮椅路线记忆","偏航与返回"),
        ("辅助交流板","停留、撤销和误选"),("双杯选择与共享控制","切换目标与取消"),
        ("模拟卧室控制","错误目标与重复动作"),("面部动作反馈","失效输入"),
        ("虚拟末端迁移","人手与夹爪映射"),("观察与运动想象","意图时序和静息误触"),
    ],1):
        code = f"M{n:02d}"
        add(2,code,name,"Neuralife/R5/"+code,check+"。先复核离线样例。")
    add(0,"R4·BCI","脑电协议与模拟终端","Project Dashboard · 三手联动 / BCIMotorLab","复核重复抓握与停止时序，不连接设备。")
    add(1,"R4·OTH","通用抓放、工具与触觉","Neuralife/R4/Open Interaction Lab","按独立来源复查双杯脱落、重新接取与反馈。")
    return entries


def preflight(root=ROOT):
    # No remote requests, checkouts or writes.
    checks = []
    for file in ["ProjectSettings/ProjectVersion.txt", "Tools/R6/r61.py",
                 "Assets/VirtualHand/Experiments/R6/Editor/OpenLab.cs",
                 "Tools/R5Rehab12/cloud_check.py", "Tools/R4Interaction/check.py",
                 "Tools/BCIMotorLab/run_csharp.py"]:
        checks.append([file, (root/file).is_file()])
    return checks


def noise_probe(case):
    """Matched synthetic position errors. Never modify the clean or dropout traces."""
    keys = ("路径效率 (%)", "SPARC (无量纲)", "平滑度 (无量纲)")
    seeds = (17, 42, 91)
    rows = []
    for sigma in (0.1, 0.5):
        samples = []
        for seed in seeds:
            rng = random.Random(seed)
            noisy = [dict(r, **{k: r[k] + rng.gauss(0, sigma)
                                for k in ("x_mm", "y_mm", "z_mm")})
                     for r in case["series"]]
            scores = motion.metrics(noisy)
            samples.append({k: scores.get(k) for k in keys})
        for k in keys:
            clean = case["metrics"].get(k)
            values = [s[k] for s in samples if s[k] is not None]
            errors = [] if clean is None else [abs(v - clean) for v in values]
            rows.append(dict(sigma_mm=sigma, metric=k, clean=clean, n=len(errors),
                             median_abs_delta=round(statistics.median(errors), 4) if errors else None,
                             max_abs_delta=round(max(errors), 4) if errors else None))
    return dict(seeds=list(seeds), rows=rows)


def conflict_replay():
    """Interleaved synthetic requests with per-source sequence and time."""
    gate = signals.Gate("A1", controls=("EEG", "EMG"), confirm_ms=50, timeout_ms=150)
    events = [(0, "EEG", 0, "CLOSE"), (20, "EMG", 0, "OPEN"),
              (50, "EEG", 1, "CLOSE"), (70, "EMG", 1, "REST"),
              (80, "EEG", 2, "CLOSE"), (130, "EEG", 3, "CLOSE")]
    rows = []
    for t, source, seq, action in events:
        result = gate.step(t, [signals.Packet("A1", source, seq, t, action)])
        rows.append(dict(result, request=action))
    rows.append(dict(gate.tick(221), request="—"))
    return rows


def payload(path=None):
    frames = grip.read_jsonl(path) if path else grip.demo_frames()
    result = grip.analyze(frames)
    if not any(any(row[k] is not None for k in ("contacts","slip_mm","penetration_mm"))
               for row in result["series"]):
        raise ValueError("没有可辨识的抓握字段，请检查输入格式")
    cases = motion.demo_cases()
    # Identical synthetic dropout across cases. Never infer a path through the gap.
    for case in cases:
        kept = [r for r in case["series"] if not 700 < r["t_ms"] < 900]
        case["dropout"] = motion.segmented_metrics(kept)
        case["noise_probe"] = noise_probe(case)
    return dict(catalog=catalog(), grip=result, custom=bool(path),
                motion=cases, signals=signals.demo_cases(),
                confirmed=signals.confirmation_cases(), conflict=conflict_replay())


def build(data):
    raw = json.dumps(data, ensure_ascii=False, allow_nan=False, separators=(",",":"))
    return (HERE/"view.html").read_text(encoding="utf8").replace("__PAYLOAD__",raw.replace("<","\\u003c"))


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--trial",type=Path,help="One local R6 JSONL trial for the grip panel")
    p.add_argument("--out",type=Path,help="New directory for local HTML and JSON reports")
    p.add_argument("--check",action="store_true",help="Run tests and inventory without modifying the project")
    args = p.parse_args()
    if args.check:
        for file, present in preflight():
            print("PRESENT" if present else "NOT IN THIS CHECKOUT", file)
        suite = unittest.defaultTestLoader.discover(str(HERE))
        result = unittest.TextTestRunner(verbosity=2).run(suite)
        if not result.wasSuccessful() or not result.testsRun or result.skipped:
            raise SystemExit(1)
        if not args.out and not args.trial:
            return
    if args.trial and not args.out:
        p.error("本地试次需通过 --out 指定工程外新目录")
    data = payload(args.trial)
    if args.out:
        out = args.out.resolve()
        if args.trial and (out == ROOT or ROOT in out.parents):
            p.error("含试次的报告须放在工程外")
        out.mkdir(parents=True,exist_ok=False)
        (out/"metrics.json").write_text(json.dumps(data,ensure_ascii=False,allow_nan=False,indent=2),encoding="utf8")
    else:
        out = HERE
    f = out/TITLE
    f.write_text(build(data),encoding="utf8")
    print(f)


if __name__ == "__main__":
    main()
