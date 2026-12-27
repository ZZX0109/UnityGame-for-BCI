"""Standalone review of locally computed synthetic trajectories only."""

from pathlib import Path
import sys, json
from trial import ROOT, revision
from unlock import trial, scenario


def build(path, followup=False):
    if path.resolve().is_relative_to(ROOT):
        raise ValueError("outside repo")
    rows = []
    for name, options in [
        ("完整开锁", {}),
        ("无辅助", dict(policy="none", centering=False)),
        ("提前闭合", dict(fault="early")),
        ("重新握拳", dict(fault="early", guided=True)),
        ("空中放手", dict(fault="air")),
        ("取消", dict(cancel=220)),
        ("原重抓失败", dict(fault="recover")),
        ("受限重抓", dict(fault="recover", regrasp=True)),
    ]:
        t = []
        s = scenario(71004)
        r = trial(s, trace=t, **options)
        rows.append(dict(name=name, frames=t, result=r, input=s, seed=71004))
    if followup:
        from transfer import coupled_trial

        for seed, tick, at, notes, left, right, fail in [
            (
                77098,
                162,
                300,
                "转动时偏轴",
                dict(method="bounded", track_axis=False),
                dict(method="bounded"),
                "locked_contact_loss",
            ),
            (79025, 162, 161, "横移起步", dict(), dict(ramp=True), "lost_support"),
            (
                83009,
                156,
                155,
                "缓动第 2 步",
                dict(smooth_move=True),
                dict(ramp=True),
                "lost_support",
            ),
            (
                85035,
                155,
                302,
                "拇指压入",
                dict(ramp=True),
                dict(ramp=True, relief=True),
                "sustained_penetration",
            ),
        ]:
            for j, options in enumerate((left, right)):
                t = []
                s = scenario(seed)
                config = dict(
                    method="trim",
                    fault="recover",
                    track_axis=True,
                    regrasp=True,
                    brake=True,
                    loss_tick=tick,
                )
                config.update(options)
                r = coupled_trial(s, trace=t, **config)
                if j == 0 and r["reason"] != fail or j == 1 and not r["ok"]:
                    raise ValueError((seed, r["reason"]))
                rows.append(
                    dict(
                        name=notes + (" · 修复" if j else " · 失败"),
                        frames=t,
                        result=r,
                        input=s,
                        seed=seed,
                        focus=min(at, len(t) - 1),
                        other=len(rows) + 1 - 2 * j,
                        config=config,
                    )
                )
    data = json.dumps(
        dict(sha=revision(), cases=rows),
        ensure_ascii=False,
        allow_nan=False,
        default=lambda x: x.tolist(),
        separators=(",", ":"),
    )
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(
        Path(__file__)
        .with_name("key_review.html")
        .read_text()
        .replace("/*DATA*/", data.replace("</", "<\\/")),
        encoding="utf8",
    )


def verify(path):
    from playwright.sync_api import sync_playwright
    import shutil

    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("chromium"))
        page = browser.new_page(viewport=dict(width=1180, height=835))
        errors = []
        page.on("pageerror", lambda x: errors.append(str(x)))
        page.set_content(path.read_text(), timeout=30000)
        total = page.locator("#cases button").count()
        assert total in (8, 16)
        for i in range(total):
            page.locator("#cases button").nth(i).click()
            assert page.evaluate(
                "document.getElementById('commit').textContent.endsWith(String(data.cases[ix].seed))"
            )
            if i >= 8:
                page.locator("#focus").click()
                page.locator("#swap").click()
                assert page.evaluate("ix") == (i ^ 1)
                page.locator("#swap").click()
                page.locator("#reset").click()
            page.locator("#next").click()
            assert page.evaluate("count") == 1
            page.evaluate("draw(+$('seek').max)")
            assert page.evaluate(
                "document.getElementById('reason').textContent===(data.cases[ix].result.reason||'整段完成')"
            )
            print(i, page.locator("#reason").inner_text())
        page.locator("#cases button").first.click()
        if total == 16:
            page.locator("#cases button").last.click()
            page.locator("#focus").click()
        else:
            page.evaluate("draw(238)")
        page.screenshot(path=str(path.with_suffix(".png")))
        page.set_viewport_size(dict(width=380, height=830))
        assert page.evaluate("document.body.scrollWidth<=innerWidth")
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    path = Path(sys.argv[1])
    build(path, "--followup" in sys.argv)
    if "--verify" in sys.argv:
        verify(path)
