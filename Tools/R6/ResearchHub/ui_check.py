"""Optional browser smoke test. Requires Playwright and Chromium."""
from pathlib import Path
import os
import json
from playwright.sync_api import sync_playwright


def check(browser,width):
    page = browser.new_page(viewport={'width':width,'height':820},accept_downloads=True)
    errors=[]
    page.on("pageerror",lambda e: errors.append(str(e)))
    page.goto(Path(__file__).resolve().with_name("ResearchHub.html").as_uri())
    page.locator("#events button").first.click(timeout=4000)
    assert "740 ms" in page.inner_text("#at")
    page.click("#next")
    assert "760 ms" in page.inner_text("#at")
    page.locator("#periods button").last.click()
    assert "1720 ms" in page.inner_text("#at")
    page.get_by_text("运动对照",exact=True).click()
    for btn in page.locator("#cases button").all():
        btn.click()
        assert page.inner_text("#mtitle")==btn.inner_text()
    assert page.locator("#mtable tbody tr").count()>=10
    page.locator("#probe summary").click()
    assert page.locator("#sensitivity tbody tr").count()==6
    page.check("#dropout")
    assert page.locator("#probe").is_hidden()
    assert "87.5%" in page.inner_text("#coverage")
    assert "900–1600" in page.inner_text("#mtable")
    page.uncheck("#dropout")
    page.get_by_text("输入仲裁",exact=True).click()
    page.click("#reset")
    page.click("#advance")
    assert page.locator("#signals tbody tr").count()==2
    page.click("#showall")
    assert "STOP" in page.inner_text("#signals")
    page.click("#confirmed")
    assert page.locator("#signals tbody tr").count()==13
    assert "断流" in page.inner_text("#signals")
    page.click("#conflict")
    assert "冲突" in page.inner_text("#signals")
    assert page.locator("#signals tbody tr").count()==7
    page.get_by_text("验收清单",exact=True).click()
    page.fill("#search","M08")
    assert page.locator("#catalog tbody tr").count()==1
    page.select_option("#catalog select","待验")
    page.fill("#catalog input","sample note")
    page.fill("#search","")
    with page.expect_download() as event:
        page.click("#download")
    tasks=json.loads(event.value.path().read_text(encoding="utf8"))["tasks"]
    assert len(tasks)==26 and any(t["note"]=="sample note" and t['code']=='M08' for t in tasks)
    assert not errors, errors
    assert page.evaluate("document.documentElement.scrollWidth<=innerWidth")
    page.close()


if __name__=="__main__":
    with sync_playwright() as p:
        browser=p.chromium.launch(executable_path=os.environ.get("CHROMIUM_PATH"))
        for w in (1280,390):
            check(browser,w)
            print('ok',w)
        browser.close()
