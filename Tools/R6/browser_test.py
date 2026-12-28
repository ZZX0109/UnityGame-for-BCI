"""Optional headless offline UI acceptance. Chromium + Playwright, no external resources."""

import sys
import os
import shutil
from pathlib import Path
from playwright.sync_api import sync_playwright


def main(index, signal, direct=""):
    def load(page, src):
        if direct == "--direct":
            page.goto(Path(src).resolve().as_uri())
        else:
            page.set_content(Path(src).read_text(encoding="utf8"))

    with sync_playwright() as pw:
        browser = pw.chromium.launch(
            executable_path=os.environ.get("CHROMIUM_PATH") or shutil.which("chromium"),
            headless=True,
        )
        p = browser.new_page(viewport={"width": 1280, "height": 920})
        errors = []
        p.on("pageerror", lambda e: errors.append(str(e)))
        load(p, index)
        p.wait_for_selector("nav button", timeout=6000)
        assert p.locator("nav button").count() == 11
        count = p.evaluate("""() => {
            let count=0;
            for (let b of document.querySelectorAll('nav button')) {
                b.click();
                for (let j=0;j<$('task').options.length;j++){
                    $('task').selectedIndex=j;select();
                    for(let i=0;i<4;i++){
                        $('next').click();
                        if(k!==1 && frames.length>1)throw Error('step');
                        k=frames.length-1;draw();
                        if(!ctx.getImageData(0,0,900,520).data.some(v=>v>0))throw Error('canvas');
                        count++;$('reset').click();
                        if(k!==0)throw Error('reset');
                        $('bad').click();if(i%2)$('base').click();
                    }
                }
            }
            return count
        }""")
        assert count == 92
        p.locator('[data-id="E"]').click()
        p.locator("#play").click()
        p.wait_for_function("k>0")
        p.locator("#next").click()
        p.screenshot(path=str(Path(index).with_suffix(".png")))
        p.set_viewport_size({"width": 390, "height": 850})
        assert p.evaluate("document.body.scrollWidth<=innerWidth")
        p = browser.new_page()
        p.on("pageerror", lambda e: errors.append(str(e)))
        load(p, signal)
        p.locator("#step").click()
        assert p.locator("#seek").input_value() == "1"
        p.select_option("#rec", index=1)
        p.evaluate(
            "()=>{let s=document.getElementById('seek');s.value=s.max;s.dispatchEvent(new Event('input'))}"
        )
        assert p.evaluate("a[k][2].stop==='flat_or_sparse'")
        assert not errors, errors
        print("92 replay variants, navigation, mobile width, A fault and playback OK")
        browser.close()


if __name__ == "__main__":
    main(*sys.argv[1:])
