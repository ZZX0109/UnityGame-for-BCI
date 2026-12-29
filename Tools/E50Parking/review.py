"""Build the offline E50 C review page from the validated reports in one Release folder."""
import csv
import json
import sys
from html import escape
from pathlib import Path


def generate(out):
    reach = out / "Evidence/Reach"
    with (reach / "summary.csv").open(encoding="utf-8-sig") as f:
        rows = list(csv.DictReader(f))
    trials = {(r["group"], int(r["steps"]), int(r["visit"])): r for r in rows}
    grid = json.loads((reach / "workspace-summary.json").read_text(encoding="utf-8"))
    sha, = {r["source_sha"] for r in rows}
    data, table, variants = {}, [], []
    for n in range(385, 389):
        single, batch = [trials[group, n, 1] for group in ("single", "batch")]
        again = trials.get(("retry", n, 2))
        label = {"lower": "放低超距", "transport": "搬运超距", "grasp": "抓取超距", "lift": "抬起超距",
                 "": "已完成" if batch["completed"] == "True" else "未完成"}[batch["failure_stage"]]
        margin = float(batch["min_mm"])
        single_mm = float(single["min_mm"])
        outcome = "完成" if single["completed"] == "True" else "未完成"
        issue = "" if batch["completed"] == "True" else ' class="bad"'
        change = "未重停"
        if again:
            before = trials["retry", n, 1]
            with (reach / f"retry-{n}/adjustment.csv").open(encoding="utf-8-sig") as f:
                adjustment, = list(csv.DictReader(f))
            if before["min_mm"] != batch["min_mm"] or before["placed"] != batch["placed"]:
                raise ValueError("First attempt differs from reference")
            angle = float(adjustment["delta_yaw_deg"])
            change = f'{"左转" if angle<0 else "右转"} {abs(angle):.2f}° · {float(again["min_mm"]):+.2f} mm'
            change += " · 完成" if again["completed"] == "True" else " · 未完成"
        table.append(f'<tr><th>{n}</th><td>{outcome} · {single_mm:+.2f}</td><td{issue}>{label} · {margin:+.2f}</td>'
                     f'<td>{int(batch["placed"])}/3</td><td>{change}</td></tr>')
        files = ["off", "on", "locked"] + (["retry-before", "retry-after"] if again else [])
        for key in files:
            if not (reach / f"Views/{key}-{n}.png").is_file():
                raise FileNotFoundError(f"{key}-{n}.png")
        data[n] = dict(label=label, margin=f"{margin:+.2f}", z=f'{float(batch["z_m"]):.4f}',
                       change=change, retry=bool(again))
    for seat in (49, 53):
        cells = []
        for height in (72, 76, 80):
            row = trials[f"seat{seat}-table{height}", 387, 1]
            status = "完成" if row["completed"] == "True" else '<span class="bad">未完成</span>'
            cells.append(f'<td>{status} · {float(row["min_mm"]):+.2f}</td>')
        variants.append(f'<tr><th>座高 {seat} cm</th>{"".join(cells)}</tr>')
    out.joinpath("Review.html").write_text(f"""<!doctype html>
<html lang="zh-CN"><meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>E50 · 从停车到取物</title>
<style>
*{{box-sizing:border-box}}body{{margin:0;background:#f2f5f4;color:#193634;font:16px/1.65 "Microsoft YaHei UI",sans-serif;font-variant-numeric:tabular-nums}}
main{{max-width:1140px;margin:auto;padding:34px 18px 78px}}header{{padding:20px 0 22px;border-top:4px solid #006c62}}
small,b{{color:#07695d;font-weight:650}}h1{{font-size:clamp(28px,4vw,43px);margin:8px 0;line-height:1.35}}
h2{{font-size:21px;margin:0 0 15px}}p,figure{{margin:0}}p,figcaption{{color:#506865}}
section{{background:white;padding:clamp(14px,3vw,28px);border:1px solid #dbe6e2;border-radius:15px;margin-bottom:18px}}
nav,.controls{{display:flex;flex-wrap:wrap;gap:9px}}nav{{margin-top:16px}}
button,nav a{{color:#145e57;background:#e9f4ef;border:1px solid #cde1d9;border-radius:8px;padding:8px 14px;font:inherit;cursor:pointer;text-decoration:none}}
button[aria-pressed=true],nav a:hover,button:hover{{background:#00594f;color:white}}button:disabled{{opacity:.35;pointer-events:none}}
.pair{{display:grid;grid-template-columns:1fr 1fr;gap:14px;margin:16px 0 5px}}img{{width:100%;height:auto;display:block;border-radius:9px}}
figcaption{{font-size:14px;margin-top:7px}}.scroll{{overflow:auto}}table{{width:100%;border-collapse:collapse;text-align:left;white-space:nowrap}}
td,th{{padding:11px 10px;border-bottom:1px solid #e5edeb}}thead{{background:#eff5f3}}.bad{{color:#ad4914;font-weight:bold}}
a{{color:#006c62}}.note{{font-size:14px;margin:12px 0 0}}aside{{background:#123a3c;color:#fff;padding:13px 17px;border-radius:9px;margin-top:14px}}
@media(max-width:680px){{.pair{{grid-template-columns:1fr}}button,nav a{{padding:6px 10px}}}}
</style><main><header>
<small>NEURALIFE　 /　C　 /　E50 V2.1　　桌面仿真 · 未标定</small>
<h1>停稳之后，三杯都够得着吗？</h1>
<p>同一驾驶者参考点，同一张桌子。对照静态预检、连续取放和重新停车后的结果。</p>
<nav><a href="Evidence/Reach/index.html">逐段余量与试次</a><a href="Evidence/Reach/workspace.html">125 姿态热图</a>
<a href="Evidence/parking.html">原 B 点判定</a><a href="Evidence/Reach/paired.csv">下载配对表</a></nav>
</header><section><h2>01　切换停车起点</h2><div class="controls" id="steps">
{''.join(f'<button data-step="{n}">{n} 步</button>' for n in data)}</div>
<aside id="status" aria-live="polite"></aside>
<div class="pair"><figure><a id="left"><img id="a" width="640" height="480" alt="对照图一"></a><figcaption id="ca"></figcaption></figure>
<figure><a id="right"><img id="b" width="640" height="480" alt="对照图二"></a><figcaption id="cb"></figcaption></figure></div>
<div class="controls"><button id="toggle">同镜头开关</button><button id="retry">重停前后</button><button id="lock">进入桌面</button></div>
<p class="note">入桌前使用下一轮三杯的参考布局。面板显示预估余量，图中杯子保留现场状态。下表计算实际仿真指令、杯身和握点的最小余量。负值代表超距，任务可能在走完整条参考路径前停止。</p>
</section>
<section><h2>02　原停车位与重试分开统计</h2><div class="scroll"><table><thead>
<tr><th>直行</th><th>单杯 · mm</th><th>三杯 · mm</th><th>已放稳</th><th>三杯重停后</th></tr></thead>
<tbody>{''.join(table)}</tbody></table></div>
<p class="note">385 步在第一杯去 A 垫时放低超距。388 步已放好第一杯，在第二杯朝 C 垫搬运的错放测试中超距。重试先退出任务，再按建议通过合成鼠标转向，重新驻车。完成包含纠正错放、离桌、重新授权和倒车。</p>
</section><section><h2>03　座高和桌高交叉验证</h2>
<div class="scroll"><table><thead><tr><th>387 步 · 单杯</th><th>桌高 72 cm</th><th>桌高 76 cm</th><th>桌高 80 cm</th></tr></thead>
<tbody>{''.join(variants)}</tbody></table></div><p class="note">单位为毫米。只改变座高及随动参考点、桌高，虚拟范围始终为 0.70 m。每格为单次确定性仿真。</p></section>
<section><h2>04　停车几何与可达性</h2>
<p>共 {grid["poses"]} 个姿态，{grid["clear"]} 个符合停车几何条件，{grid["original_B"]} 个还通过原 B 点条件，
<b>{grid["three_routes"]} 个通过整组三条参考路径预检</b>。停车合格但路径未通过的点中，{grid["suggestions"]} 个有局部调整建议，{grid["no_suggestion"]} 个未找到。未对这批网格逐点实跑三杯。</p>
<nav><a href="Evidence/Reach/Views/occluded.png">视线受挡</a><a href="Evidence/Reach/Views/blocked.png">路径受挡</a>
<a href="Evidence/Reach/Views/no-solution.png">无合适候选</a><a href="Trajectory-check.csv">新旧轨迹对照</a></nav></section>
<p>源码 {escape(sha[:8])}　·　合成输入　·　无实车或头显测量　·　人工体验待验收</p></main>
<script>
const runs={json.dumps(data, ensure_ascii=False)}, el=id=>document.getElementById(id);
let current=385,mode="toggle";
function draw(n,view){{
  const r=runs[n];
  current=n;mode=view==="retry"&&!r.retry?"toggle":view;
  document.querySelectorAll("button").forEach(b=>b.setAttribute("aria-pressed",b.dataset.step==n||b.id===mode));
  el("retry").disabled=!r.retry;
  el("status").textContent=n+" 步　·　车轴 Z "+r.z+" m　·　原位三杯 "+r.label+" "+r.margin+" mm　·　"+r.change;
  function show(side,id,kind,caption){{
    const url="Evidence/Reach/Views/"+kind+"-"+n+".png";
    el(side).href=url;el(id).src=url;el(id).alt=caption;el("c"+id).textContent=caption;
  }}
  if(mode==="retry"){{
    show("left","a","retry-before","首次超距退出后 · 原位置预览");
    show("right","b","retry-after","转向并重新停稳 · 再次进桌前");
  }}else if(mode==="lock"){{
    show("left","a","on","进桌前 · 三杯预览");
    show("right","b","locked","进入三杯任务 · 驾驶锁定，无行驶建议");
  }}else{{
    show("left","a","off","驾驶视角 · 提示关闭");
    show("right","b","on","相同镜头 · F7 打开练习提示");
  }}
}}
document.querySelectorAll("button").forEach(b=>b.onclick=()=>draw(Number(b.dataset.step||current),b.dataset.step?mode:b.id));
draw(current,mode);
</script></html>""", encoding="utf-8")


if __name__ == "__main__":
    generate(Path(sys.argv[1]))
