"""Recompute selected matched examples in PyBullet. No measured human records."""

import sys, json
from pathlib import Path
from trial import ROOT, dump, revision


def replay(root, dest):
    from carriage import lift, Differential, Brake, EdgeRelief, p

    cases = [
        (
            "重物恢复",
            104010,
            "tripod",
            "reduced",
            200,
            "对照在回落时超过 8 mm。查看两个方案的滑移曲线。",
        ),
        (
            "新增失败",
            104063,
            "pinch",
            "reduced",
            105,
            "同一物体在新版打滑。不能用总体增益掩盖单例退步。",
        ),
        (
            "极滑通过",
            104006,
            "wrap",
            "slick",
            149,
            "轻量圆柱体成功。极滑主批只有极少数通过。",
        ),
        (
            "落地仍超限",
            104067,
            "tripod",
            "reduced",
            211,
            "主动放妥后仍需检查全程最大相对位移。",
        ),
        (
            "失手回桌",
            104107,
            "pinch",
            "reduced",
            140,
            "超过 50 mm 后在保持窗结束前重新触桌。",
        ),
        (
            "外指减压",
            104248,
            "wrap",
            "reduced",
            58,
            "两个外指垫与窄圆柱接近相切。这里显示两侧各自的法向力标量和。",
        ),
    ]
    rows = []
    p.connect(p.DIRECT)
    try:
        for name, seed, mode, cond, focus, note in cases:
            prior = json.loads((root / "brake" / f"{seed}.json").read_text())
            pair = next(
                v
                for v in prior["pairs"]
                if v[0]["mode"] == mode and v[0]["condition"] == cond
            )
            compare = (Brake, EdgeRelief) if seed == 104248 else (Differential, Brake)
            methods = []
            for cls in compare:
                t = []
                result = lift(seed, mode, cond, cls, t)
                old = next((v for v in pair if v["arm"] == cls.__name__), None)
                if old is not None and any(
                    old[k] != result[k]
                    for k in old
                    if k not in ("cpu_ms", "edge_relief")
                ):
                    raise ValueError((name, cls))
                if len(t) != 264:
                    raise ValueError("missing frames")
                methods.append(
                    dict(
                        row=result,
                        frames=[
                            [
                                round(v * 1000, 5)
                                for v in [
                                    r["position"][0],
                                    r["sensors"]["z"],
                                    r["wrist"][0],
                                    r["wrist"][2],
                                    r["slip"],
                                ]
                            ]
                            + [
                                round(r["sensors"][key], 5)
                                for key in ("thumb", "opposing", "support")
                            ]
                            + [r["stop"], r["release"]]
                            for r in t
                        ],
                    )
                )
            rows.append(
                dict(name=name, methods=methods, seed=seed, focus=focus, note=note)
            )
    finally:
        p.disconnect()
    dest.parent.mkdir(parents=True, exist_ok=True)
    data = json.dumps(
        dict(sha=revision(), cases=rows), ensure_ascii=False, separators=(",", ":")
    )
    dest.write_text(
        Path(__file__)
        .with_name("deep_review.html")
        .read_text()
        .replace("/*PAYLOAD*/", data.replace("</", "<\\/")),
        encoding="utf8",
    )


def verify(dest):
    import shutil
    from playwright.sync_api import sync_playwright

    with sync_playwright() as p:
        browser = p.chromium.launch(executable_path=shutil.which("chromium"))
        page = browser.new_page(viewport=dict(width=1260, height=900))
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.set_content(dest.read_text())
        for k in range(6):
            page.locator("nav button").nth(k).click()
            assert page.locator("nav button.on").count() == 1
            assert page.locator("svg polyline").count() == 10
            page.locator("#left").click()
            page.locator("#right").click()
            for v in ("0", "118", "149", "218", "263"):
                page.locator("input").fill(v)
                assert page.locator("output").inner_text().startswith(v + " /")
            page.locator("#focus").click()
        page.locator("nav button").nth(0).click()
        page.locator("#play").click()
        page.wait_for_function('document.querySelector("#play").innerText==="播放"')
        for w in [1260, 390]:
            page.set_viewport_size(dict(width=w, height=900))
            assert page.evaluate("document.documentElement.scrollWidth<=innerWidth")
        assert not errors, errors
        browser.close()
        print("Injected HTML. 6 examples, 30 frame seeks, playback and 2 widths OK.")


if __name__ == "__main__":
    path = Path(sys.argv[2]).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("outside only")
    if sys.argv[1] == "verify":
        verify(path)
    else:
        replay(Path(sys.argv[1]), path)
