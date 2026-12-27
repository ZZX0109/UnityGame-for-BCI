"""Produce a silent 25 fps engineering replay from the live DIRECT solver.

Requires Pillow, Noto Sans CJK SC, and ffmpeg with libx264. No model images,
recorded footage or hardware data are loaded.
"""
import argparse
from functools import lru_cache
from pathlib import Path
import subprocess

import pybullet as pb
from PIL import Image, ImageDraw, ImageFont

from dynamics import HZ, simulate
from task import generate, route

FPS = 25
NAVY, GRAY, TEAL, RED = "#132c41", "#476275", "#00766f", "#b63046"
ORANGE = "#d57315"
W, H = 1280, 720
LABELS = {
    "approach": "接近圆柱", "close": "双侧接触确认", "lift": "垂直提升",
    "outbound": "移入运输段", "detour": "绕过运动障碍", "transfer": "抵达放置区",
    "lower": "缓慢下放", "release": "打开夹爪", "retract": "撤回工具",
    "settle": "检查桌面支撑", "fall": "失握后停止推进",
}


class Display:
    def __init__(self, sink, font, plan, weak):
        self.sink = sink
        self.font = font
        self.weak = weak
        self.plan = plan
        self.samples = []
        self.tick = 0
        self.view = pb.computeViewMatrix([1.07, -.78, .70], [.231, -.003, .212], [0., 0., 1.])
        self.project = pb.computeProjectionMatrixFOV(37, 1.39, .02, 3.)
        self.reduce_time = next(m.start_time for m in plan.moves if m.phase == "outbound")

    @lru_cache(maxsize=24)
    def face(self, px):
        return ImageFont.truetype(str(self.font), px, index=2 if self.font.suffix == ".ttc" else 0)

    def send(self, frames):
        pixels = self.image.tobytes()
        for _ in range(frames):
            self.sink.write(pixels)
            self.tick += 1

    def text(self, x, y, word, px=20, color=NAVY, anchor="lm"):
        self.draw.text((x, y), word, font=self.face(px), fill=color, anchor=anchor)

    def sample(self, time, phase, tcp, obj, left, right, state, obstacle):
        if round(time*HZ) % (HZ//FPS):
            return
        self.samples.append((time, obj[2]*1000, left, right))
        self.image = Image.new("RGB", (W, H), "#edf3f5")
        self.draw = ImageDraw.Draw(self.image)
        d = self.draw
        d.rectangle((0, 0, W, 83), NAVY)
        self.text(34, 40, "M08    /    六轴机械臂", 29, "white")
        self.text(395, 42, "02    夹持力不足" if self.weak else "01    搬运与动态避障", 25, "#83e2d5")
        self.text(1244, 42, "合成输入    ·    离线刚体仿真", 19, "#d5e6ed", "rm")

        width, height = 750, 540
        frame = pb.getCameraImage(width, height, self.view, self.project,
            lightDirection=[-2., -3., 5.], lightDistance=3., shadow=1,
            lightAmbientCoeff=.54, lightDiffuseCoeff=.58, lightSpecularCoeff=.08,
            renderer=pb.ER_TINY_RENDERER)[2]
        self.image.paste(Image.fromarray(frame, "RGBA").convert("RGB"), (26, 106))
        self.text(47, 134, "通用六轴模型    /    自由刚体", 17, GRAY)
        self.text(754, 134, f"{time:.2f} s", 18, GRAY, "rm")
        self.text(47, 167, "圆柱质量 204.4 g    ·    直径 65.9 mm", 16, GRAY)

        weak = self.weak and time >= self.reduce_time
        accent = RED if weak else TEAL
        d.rectangle((797, 106, 1254, 645), fill="white")
        d.rectangle((822, 132, 829, 165), fill=accent)
        title = "降低夹持力" if weak and phase != "fall" else LABELS[phase]
        self.text(846, 146, title, 26, accent)
        self.text(824, 203, "圆柱中心高度", 19, GRAY)
        self.text(1227, 203, f"{obj[2]*1000:.1f} mm", 25, NAVY, "rm")
        self.text(824, 255, "每侧驱动力上限", 19, GRAY)
        self.text(1227, 255, "0.16 N" if weak else "9.00 N", 25, accent, "rm")
        self.text(824, 310, "夹指法向接触载荷", 19, GRAY)
        for y, value, color, side in ((357, left, TEAL, "−X"), (404, right, ORANGE, "+X")):
            self.text(825, y, side, 17, color)
            d.rectangle((873, y-6, 1115, y+6), "#e7eff1")
            if value > .01:
                d.rectangle((873, y-6, 873+int(242*min(value/13., 1.)), y+6), color)
            self.text(1228, y, f"{value:.2f} N", 18, NAVY, "rm")
        self.text(824, 466, "高度随时间变化", 18, GRAY)
        for y in (501, 551, 601):
            d.line((824, y, 1227, y), "#d7e4e9", width=1)
        duration = 3. if self.weak else self.plan.total_time
        trail = [(824+403*t/duration, 601-h/4) for t, h, _, _ in self.samples]
        if len(trail)>1:
            d.line(trail, TEAL, width=4)
        x, y = trail[-1]
        d.ellipse((x-5, y-5, x+5, y+5), fill=accent)
        self.text(824, 621, "0 s", 14, GRAY)
        self.text(1227, 621, f"{duration:.2f} s", 14, GRAY, "rm")
        for x, label, color in ((35, "目标圆柱", ORANGE), (184, "相邻物体", TEAL), (337, "运动障碍", RED)):
            d.ellipse((x, 678, x+14, 692), fill=color)
            self.text(x+23, 684, label, 17, GRAY)
        self.text(1246, 684, "求解 400 Hz    /    种子 10001    /    "+
                  ("0.5 倍慢放" if weak else "实时比例"), 17, GRAY, "rm")
        self.send(2 if weak else 1)
        if len(self.samples) == 1:
            self.send(17)

    def end(self, result):
        if not result["expected"]:
            raise RuntimeError(result)
        if self.weak:
            title = "失握后已落桌" if result["landedAfterSlip"] else "检测到失握"
            note = f"首次检出    {result['lostMs']/1000:.3f} s"
        else:
            title = "桌面支撑稳定"
            note = f"中心误差    {result['goalErrorMm']:.3f} mm"
        color = RED if self.weak else TEAL
        self.draw.rounded_rectangle((49, 538, 406, 623), radius=10, fill=color)
        self.text(68, 562, title, 23, "white")
        self.text(68, 598, note, 18, "white")
        self.send(38)


def run(destination, font):
    command = ["ffmpeg", "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24",
               "-s", f"{W}x{H}", "-framerate", str(FPS), "-i", "-", "-an", "-c:v", "libx264",
               "-threads", "1", "-preset", "veryfast", "-crf", "17", "-pix_fmt", "yuv420p",
               "-movflags", "+faststart", str(destination)]
    plan = route(generate(10001))
    client = pb.connect(pb.DIRECT)
    try:
        with subprocess.Popen(command, stdin=subprocess.PIPE) as enc:
            for fault in (False, True):
                display = Display(enc.stdin, font, plan, fault)
                result = simulate(plan, "weak" if fault else "normal", observe=display.sample)
                display.end(result)
                print(result["event"], "frames", display.tick, flush=True)
            enc.stdin.close()
            if enc.wait():
                raise RuntimeError("ffmpeg")
    finally:
        pb.disconnect(client)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", type=Path)
    parser.add_argument("--font", type=Path,
                        default=Path("/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc"))
    args = parser.parse_args()
    run(args.destination, args.font)
