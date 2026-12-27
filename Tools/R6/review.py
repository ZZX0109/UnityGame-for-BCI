"""Standalone review of locally computed synthetic trajectories only."""

from pathlib import Path
import sys, json
from trial import ROOT, revision
from unlock import trial, scenario


def build(path):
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
        rows.append(dict(name=name, frames=t, result=r, input=s))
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
        for i in range(8):
            page.locator("#cases button").nth(i).click()
            page.locator("#next").click()
            assert page.evaluate("count") == 1
            page.evaluate("draw(+$('seek').max)")
            print(i, page.locator("#reason").inner_text())
        page.locator("#cases button").first.click()
        page.evaluate("draw(238)")
        page.screenshot(path=str(path.with_suffix(".png")))
        page.set_viewport_size(dict(width=380, height=830))
        assert page.evaluate("document.body.scrollWidth<=innerWidth")
        assert not errors, errors
        browser.close()


if __name__ == "__main__":
    path = Path(sys.argv[1])
    build(path)
    if "--verify" in sys.argv:
        verify(path)
