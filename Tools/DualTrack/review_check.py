"""O20, no external resources or manual interaction required."""
from pathlib import Path
import json
import os
import sys
from playwright.sync_api import sync_playwright


def check(path):
    with sync_playwright() as engine:
        browser=engine.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH'),headless=True)
        for w in (1280,390):
            p=browser.new_page(viewport=dict(width=w,height=900))
            errors=[]
            p.on('pageerror',lambda msg:errors.append(str(msg)))
            p.route('http**/*',lambda r:r.abort())
            p.goto(path.as_uri())
            assert p.evaluate('Object.keys(doc.groups).length===108 && doc.checks===1476')
            assert p.evaluate('document.documentElement.scrollWidth<=innerWidth')
            p.screenshot(path=str(path.parent/f'assembly-{w}.png'),full_page=True)
            for control,value in [('side','left'),('size','L'),('mech','tendon'),('pivot','fixed'),
                                  ('offset','shift'),('focus','1')]:
                p.select_option('#'+control,value)
            p.click('#rWorst')
            assert p.evaluate("list.r[num('frame')][3].clearance_mm===Math.min(...list.r.map(x=>x[3].clearance_mm))")
            with p.expect_download() as event:
                p.click('#export')
            view=json.loads(event.value.path().read_text())
            assert view['R'][0]==view['T'][0] and view['R'][2]!=view['T'][2]
            assert view['keys']['r']=='left/L/shift/tendon/fixed'
            p.click('#tWorst')
            p.click('#home')
            p.click('#play')
            p.wait_for_function('timer!==0')
            p.click('#play')
            assert p.evaluate("timer===0 && num('focus')===-1")
            assert not errors,errors
            print(w,view['frame'],view['R'][3]['clearance_mm'],'export and comparison OK')
            p.close()
        browser.close()


if __name__=='__main__':
    check(Path(sys.argv[1]).resolve())
