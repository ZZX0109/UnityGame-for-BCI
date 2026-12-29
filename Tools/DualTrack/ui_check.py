"""Offline HTML smoke, scripted browser input only."""
from pathlib import Path
import os,sys,json
from playwright.sync_api import sync_playwright


def check(path):
    errors=[]
    with sync_playwright() as p:
        browser=p.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH'),headless=True)
        for w in (1280,390):
            page=browser.new_page(viewport=dict(width=w,height=880))
            page.on('pageerror',lambda exc:errors.append(str(exc)))
            page.route('http**/*',lambda route:route.abort())
            page.goto(path.as_uri())
            assert page.locator('#case option').count()==12
            for i in range(12):
                page.select_option('#case',str(i))
                if page.is_enabled('#diverge'):
                    page.click('#diverge')
                    page.click('#restart')
                page.click('#next')
                assert page.input_value('#seek')=='1'
                page.click('#prev')
                assert page.input_value('#seek')=='0'
                if page.is_enabled('#first'): page.click('#first')
                assert page.evaluate('document.documentElement.scrollWidth')<=w
            page.click('#restart')
            page.click('#play')
            page.wait_for_function('Number(document.getElementById("seek").value)>0')
            page.click('#play')
            with page.expect_download() as event:
                page.click('#export')
            data=json.loads(event.value.path().read_text(encoding='utf8'))
            assert data['R']['summary']['input_hash']==data['T']['summary']['input_hash']
            assert data['name']=='clutch_resume' and data['T']['summary']['completed']
            page.select_option('#case','4')
            page.locator('#seek').evaluate('(el)=>{el.value=250;el.dispatchEvent(new Event("input"))}')
            page.screenshot(path=str(path.parent/('layout-%d.png'%w)),full_page=True)
            page.close()
            assert not errors,errors
            print(w,'12/12 cases, step, pause, export and readback')
        browser.close()


if __name__=='__main__':
    check(Path(sys.argv[1]).resolve())
