"""离线仲裁器。只接收已解码意图、眼动候选和手部观测，无设备或网络输出。

同一虚拟时刻调用一次 Gate.step 提交整批输入（包含停止事件），无输入时可调用
Gate.tick。没有后台看门狗。时效与置信度是演示参数。每次只授权一个模拟步。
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
    """控制通道按源独立计时。只接受连续序号的已解码 EEG/EMG 开合意图。

    confirm_ms 是同源同方向连续达到进入阈值的采样时间跨度（含边界）。
    已确认后可维持至 hold_threshold，低于它、静息或冲突则撤销。
    跨步保留各控制源最近的有效方向至 ttl_ms，仅用于否决相反请求。
    冲突清空持续确认。需消除分歧后，以新包重新确认，不能重用缓存动作。
    timeout_ms 默认等于 ttl_ms。每个已启用且已出现的控制源独立监测，
    超过末次采样 + timeout_ms 时锁止，不允许迟到包补救。
    首包之前不监测断流。重开用 reset(新会话号)，不会继承确认或时钟。
    """

    def __init__(self, session, controls=("EMG",), ttl_ms=250, threshold=0.6,
                 *, confirm_ms=0, hold_threshold=None, timeout_ms=None):
        self.controls = frozenset(controls)
        if not self.controls <= {"EEG", "EMG"}:
            raise ValueError("只允许 EEG/EMG 控制")
        if not (_number(ttl_ms) and _number(threshold) and threshold <= 1):
            raise ValueError("参数无效")
        self.ttl, self.threshold = ttl_ms, threshold
        self.hold_threshold = threshold if hold_threshold is None else hold_threshold
        self.timeout_ms = ttl_ms if timeout_ms is None else timeout_ms
        if not (_number(confirm_ms) and _number(self.hold_threshold)
                and self.hold_threshold <= threshold and _number(self.timeout_ms)):
            raise ValueError("确认时间、维持阈值或断流时限无效")
        self.confirm_ms = confirm_ms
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

        self.intent = {}  # source -> (action, first_sample_ms, confirmed)
        self.directions = {}  # source -> most recent directional veto, never an authorization
        self.stop_reason = ""

    def tick(self, t_ms):
        """仅推进虚拟时钟，不累积确认证据或重放上一步动作。"""
        return self.step(t_ms, ())

    def _latch(self, reason):
        self.stop_reason = self.stop_reason or reason
        self.intent.clear()
        self.directions.clear()
        self.stopped = True

    def _observe(self, p):
        """返回当前包是否支持其方向、是否已确认以及拒判理由。"""
        previous, since, confirmed = self.intent.get(p.source, (None, None, False))
        if p.action not in ("CLOSE", "OPEN"):
            self.intent.pop(p.source, None)
            return False, False, "无开合意图，撤销确认"
        if p.action != previous:
            since, confirmed = p.sample_ms, False
        if p.confidence < (self.hold_threshold if confirmed else self.threshold):
            self.intent.pop(p.source, None)
            return False, False, "低于维持阈值" if confirmed else "低于进入阈值"
        span = p.sample_ms - since
        confirmed = span >= self.confirm_ms
        self.intent[p.source] = (p.action, since, confirmed)
        return True, confirmed, f"持续确认中 {span:g}/{self.confirm_ms:g} ms"

    def step(self, t_ms, packets):
        batch = list(packets)
        if not _number(t_ms):
            self._latch("时间无效")
            raise ValueError("时间无效，已锁止")
        if not all(isinstance(p, Packet) for p in batch):
            self._latch("需要 Packet")
            raise TypeError("需要 Packet，已锁止")
        current = [p for p in batch if p.session == self.session]

        def out(result, reason, action="NONE", used=None):
            sources = (current or batch) if used is None else used
            return dict(t_ms=t_ms, source=" + ".join(f"{p.source}·{p.origin}"
                        for p in sources) or "无输入", action=action,
                        result=result, reason=reason, session=self.session)

        def stop(reason):
            self._latch(reason)
            return out("锁止", reason, "STOP")

        if self.stopped:
            return out("拒绝", f"已锁止，需新会话（{self.stop_reason}）")
        if any(p.action in ("STOP", "cancel") for p in current):
            return stop("停止优先，同步动作全部撤销")
        # 使用调用端虚拟时钟检查断流。旧包不能用自己的时间戳刷新或屏蔽它。
        for source in sorted(self.controls):
            if source in self.latest and t_ms - self.latest[source][1] > self.timeout_ms:
                return stop(f"{source} 断流，超过 {self.timeout_ms:g} ms")
        if batch and not current:
            return out("拒绝", "旧会话")
        if t_ms <= self.clock:
            return stop("时钟回退或重复提交同一步")
        self.clock = t_ms
        # 当断流上限比时效长时，过期证据不能维持迟滞或累计确认时间。
        for source in tuple(self.directions):
            if t_ms - self.latest[source][1] > self.ttl:
                del self.directions[source]
                self.intent.pop(source, None)
        if not current:
            return out("拒绝", "无输入，时钟已推进")
        votes, accepted, reasons = set(), {}, {}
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
            if p.source in self.controls:
                if seq >= 0 and p.seq != seq + 1:
                    return stop(f"{p.source} 控制序号缺失")
                if t_ms - p.sample_ms > self.timeout_ms:
                    return stop(f"{p.source} 控制样本已超过断流时限")
                supported, ready, reasons[p.source] = self._observe(p)
                if supported:
                    votes.add(p.action)
                    self.directions[p.source] = p.action
                else:
                    self.directions.pop(p.source, None)
                # 同源批内最后一条静息或低可信包撤销本批较早意图。
                if ready:
                    accepted[p.source] = p
                else:
                    accepted.pop(p.source, None)
            self.latest[p.source] = p.seq, p.sample_ms
        opposing = len(set(self.directions.values())) > 1
        if len(votes) > 1 or (reasons and opposing):
            self.intent.clear()
            detail = "、".join(f"{s}={a}" for s, a in sorted(self.directions.items()))
            return out("拒绝", "握放意图冲突，等待新证据" +
                       (f"（{detail}）" if opposing else ""))
        if accepted:
            return out("模拟执行", "仅授权此步，无硬件输出",
                       next(iter(accepted.values())).action, accepted.values())
        if not reasons:
            return out("仅观察", "来源无执行权限")
        return out("拒绝", "、".join(f"{s} {r}" for s, r in reasons.items()))


def replay_r6(rows, source="EMG", **timing):
    """输入单条 r6.trial/1 试次的已解析行。source 由调用者根据记录指定。
    accepted_action 仅将开合映射到演示指令。静息、腕部动作、标签不可触发开合。
    仅重评仲裁，不重做识别、轨迹、抓握判定或原试次评分。可传 Gate 的时间参数。
    回放只读取已接受的开合动作，置信度按 1 处理，不拿上游原始预测替代。
    """
    if source not in ("EEG", "EMG", "GAZE", "HAND"):
        raise ValueError("需明确输入类型")
    gate = Gate("replay", controls=[source] if source in ("EMG", "EEG") else [], **timing)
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
        gate.step(80, [p("EEG", 2, 80, "REST"), p("EMG", 1, 80, "CLOSE")]),
        gate.step(100, [p("EEG", 3, 100, "OPEN"), p("HAND", 1, 100, "STOP")]),
        gate.step(120, [p("EMG", 2, 120, "CLOSE")]),
    ]
    gate.reset("S2")
    rows.append(gate.step(140, [p("EMG", 3, 140, "CLOSE")]))
    rows.append(gate.step(160, [Packet("S2", "EEG", 0, 160, "OPEN")]))
    rows.append(gate.step(500, [Packet("S2", "EMG", 0, 200, "CLOSE")]))
    return rows


def confirmation_cases():
    """合成对照，展示持续确认、迟滞、超时边界、拒绝补包与重开。"""
    g = Gate("T1", threshold=.65, hold_threshold=.45, confirm_ms=100, timeout_ms=120)

    def sample(t, seq, confidence):
        return g.step(t, [Packet(g.session, "EMG", seq, t, "CLOSE", confidence)])

    rows = [sample(0, 0, .8), sample(50, 1, .68), sample(100, 2, .65),
            sample(150, 3, .45), sample(200, 4, .44), sample(250, 5, .59),
            g.tick(370), g.tick(371), sample(380, 6, .9)]
    g.reset("T2")
    rows.extend([sample(400, 0, .9), sample(450, 1, .9), sample(500, 2, .9),
                 sample(550, 4, .9)])
    return rows


if __name__ == "__main__":
    print(json.dumps(demo_cases(), ensure_ascii=False, indent=2))
