"""Headless interaction sweep of the local report. Requires Playwright and Chromium."""
import sys
from pathlib import Path
from playwright.sync_api import sync_playwright

errors=[]
with sync_playwright() as p:
    browser=p.chromium.launch(executable_path=sys.argv[2] if len(sys.argv)>2 else None)
    page=browser.new_page()
    page.on("pageerror",lambda error:errors.append(str(error)))
    page.on("request",lambda r:errors.append(r.url) if not r.url.startswith('file:') else None)
    page.set_content(Path(sys.argv[1]).read_text(encoding='utf-8'))
    for width,height in [(1280,940),(390,844)]:
        page.set_viewport_size(dict(width=width,height=height))
        counts=page.evaluate("""()=>{
            let cases=0,frames=0;
            for(let b of document.querySelectorAll("nav button")){
                b.click();
                for(const opt of document.getElementById("case").options){
                    const select=opt.parentElement;
                    select.value=opt.value;select.dispatchEvent(new Event("change"));cases++;
                    for(let btn of document.querySelectorAll("#trace button")){
                        btn.click();frames++;
                        if(document.body.scrollWidth>innerWidth+1)throw Error("overflow "+innerWidth);
                    }
                    if(!document.getElementById("next").disabled)throw Error("timeline");
                }
            }
            return [cases,frames];
        }""")
        assert counts[0]>=24 and counts[1]>counts[0],counts
        print(width,counts)
        page.locator("nav button").nth(2).click()
        page.locator("#go").click()
        page.wait_for_function("document.getElementById('line').value>0")
        page.locator("#go").click()
        page.locator("#trace button").nth(5).click()
        if len(sys.argv)>3:
            page.screenshot(path=str(Path(sys.argv[3])/f'replay-{width}.png'))
    browser.close()
assert not errors,errors
