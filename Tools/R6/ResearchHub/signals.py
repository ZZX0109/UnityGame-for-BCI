"""离线仲裁器。只接收已解码意图、眼动候选和手部观测，无设备或网络输出。

同一虚拟时刻的输入须一次提交给 Gate.step，包含停止事件。超时仅检查已提交的
样本，不提供实时看门狗。时效与置信度是演示参数。每次控制只授权一个模拟步。
"""
from dataclasses import dataclass
import math
import json


@dataclass(frozen=True)
class Packet:
    session: str
    source: str               # EEG / EMG / GAZE / HAND
    seq: int
    sample_ms: float
    action: str
    confidence: float = 1.0
    valid: bool = True
    origin: str = "合成"


def _number(x):
    return type(x) in (float, int) and 0 <= x <= 2**53 and math.isfinite(x)


class Gate:
    """每批数据共用时钟。只有明确启用的 EEG/EMG 意图可驱动模拟手。"""

    def __init__(self, session, controls=("EMG",), ttl_ms=250, threshold=0.6):
        self.controls = frozenset(controls)
        if not self.controls <= {"EEG", "EMG"}:
            raise ValueError("只允许 EEG/EMG 控制")
        if not (_number(ttl_ms) and _number(threshold) and threshold <= 1):
            raise ValueError("参数无效")
        self.ttl, self.threshold = ttl_ms, threshold
        self.used = set()
        self.reset(session)

    def reset(self, session):
        if not isinstance(session, str) or not session.strip() or session in self.used:
            raise ValueError("重开必须使用新的会话号")
        self.used.add(session)
        self.session = session
        self.latest = {}
        self.clock = -1
        self.stopped = False

    def step(self, t_ms, packets):
        batch = list(packets)
        if not _number(t_ms):
            self.stopped = True
            raise ValueError("时间无效，已锁止")
        if not all(isinstance(p, Packet) for p in batch):
            self.stopped = True
            raise TypeError("需要 Packet，已锁止")
        current = [p for p in batch if p.session == self.session]

        def out(result, reason, action="NONE", used=None):
            sources = current or batch if used is None else used
            return dict(t_ms=t_ms, source=" + ".join(f"{p.source}·{p.origin}"
                        for p in sources) or "无输入", action=action,
                        result=result, reason=reason, session=self.session)

        def stop(reason):
            self.stopped = True
            return out("锁止", reason, "STOP")

        if self.stopped:
            return out("拒绝", "已锁止，需新会话")
        if any(p.action in ("STOP", "cancel") for p in current):
            return stop("停止优先，同步动作全部撤销")
        if not current:
            return out("拒绝", "旧会话" if batch else "无输入")
        if t_ms <= self.clock:
            return stop("时钟回退或重复提交同一步")
        self.clock = t_ms
        accepted = []
        for p in current:
            if p.source not in ("EEG", "EMG", "GAZE", "HAND"):
                return stop("未知来源")
            if p.valid is not True or not _number(p.confidence) or p.confidence > 1:
                return stop("输入失效或置信度异常")
            if not _number(p.sample_ms) or not 0 <= t_ms - p.sample_ms <= self.ttl:
                return stop("输入过期或来自未来")
            seq, sample = self.latest.get(p.source, (-1, -1))
            if type(p.seq) is not int or p.seq <= seq or p.sample_ms <= sample:
                return stop("重复或乱序输入")
            self.latest[p.source] = p.seq, p.sample_ms
            if p.source in self.controls and p.confidence >= self.threshold:
                if p.action in ("CLOSE", "OPEN"):
                    accepted.append(p)
        if len({p.action for p in accepted}) > 1:
            return out("拒绝", "握放意图冲突，等待新证据")
        if accepted:
            return out("模拟执行", "仅授权此步，无硬件输出", accepted[0].action, accepted)
        if not any(p.source in self.controls for p in current):
            return out("仅观察", "来源无执行权限")
        return out("拒绝", "未确认开合意图或置信度不足")


def replay_r6(rows, source="EMG"):
    """输入单条 r6.trial/1 试次的已解析行。source 由调用者根据记录指定。
    accepted_action 仅将开合映射到演示指令。静息、腕部动作、标签不可触发开合。
    仅重评仲裁，不重做识别、轨迹、抓握判定或原试次评分。
    """
    if source not in ("EEG", "EMG", "GAZE", "HAND"):
        raise ValueError("需明确输入类型")
    gate = Gate("replay", controls=[source] if source in ("EMG", "EEG") else [])
    identity_keys = ("run_id", "trial_id", "module", "source", "source_version",
                     "condition", "side", "clock_id", "sha")
    result = []
    previous_ms = -1
    previous_applied = -1
    terminal = False
    for index, r in enumerate(rows):
        info = tuple(r[k] for k in identity_keys)
        if index == 0:
            identity = info
        if (terminal or r["schema"] != "r6.trial/1" or info != identity
                or type(r["sample_index"]) is not int or r["sample_index"] != index):
            raise ValueError("试次身份、序号或终态不连续")
        ms, arrival, applied = r["sample_ms"], r["arrival_ms"], r["applied_ms"]
        if (not all(_number(x) for x in (ms, arrival, applied))
                or not previous_ms < ms <= arrival <= applied or applied < previous_applied):
            raise ValueError("时钟不连续")
        previous_ms, previous_applied = ms, applied
        stopped = r["event"] in ("STOP", "cancel")
        terminal = r["outcome"] != "running"
        if (r.get("terminal", terminal) is not terminal or r["valid"] is not (not stopped)
                or stopped and (not terminal or r["accepted_action"] is not None
                                or r.get("assist") is not None)):
            raise ValueError("终态或停止数据冲突")
        label = r["accepted_action"]
        action = "STOP" if stopped else (
            "CLOSE" if label in ("fist", "CLOSE") else
            "OPEN" if label in ("palm", "OPEN") else "NONE")
        p = Packet(gate.session, source, index, ms, action, origin="回放/" + str(r["source"]))
        # R6 允许相同 applied_ms。到同一执行时刻的停止包必须能撤销动作。
        if not result or result[-1][0] != applied:
            result.append((applied, []))
        result[-1][1].append(p)
    return [gate.step(t, packets) for t, packets in result]


def demo_cases():
    gate = Gate("S1", controls=("EEG", "EMG"))

    def p(src, seq, ms, action, **kw):
        return Packet("S1", src, seq, ms, action, **kw)

    rows = [
        gate.step(0, [p("GAZE", 0, 0, "CLOSE")]),
        gate.step(20, [p("HAND", 0, 20, "POSE")]),
        gate.step(40, [p("EEG", 0, 40, "CLOSE", confidence=0.4)]),
        gate.step(60, [p("EEG", 1, 60, "OPEN"), p("EMG", 0, 60, "CLOSE")]),
        gate.step(80, [p("EMG", 1, 80, "CLOSE")]),
        gate.step(100, [p("EEG", 2, 100, "OPEN"), p("HAND", 1, 100, "STOP")]),
        gate.step(120, [p("EMG", 2, 120, "CLOSE")]),
    ]
    gate.reset("S2")
    rows.append(gate.step(140, [p("EMG", 3, 140, "CLOSE")]))
    rows.append(gate.step(160, [Packet("S2", "EEG", 0, 160, "OPEN")]))
    rows.append(gate.step(500, [Packet("S2", "EMG", 0, 200, "CLOSE")]))
    return rows


if __name__ == "__main__":
    print(json.dumps(demo_cases(), ensure_ascii=False, indent=2))
