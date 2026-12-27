"""Optional headless smoke check for the eight-trial study.py --demo export."""
from playwright.sync_api import sync_playwright, expect
from pathlib import Path
import sys, json, re, shutil
root=Path(sys.argv[1]).resolve()
with sync_playwright() as p:
    browser=p.chromium.launch(executable_path=shutil.which('chromium'),headless=True,args=['--disable-dev-shm-usage'])
    for width in (1440,390):
        tab=browser.new_page(viewport={'width':width,'height':1020})
        errors=[]; requests=[]
        tab.on('pageerror',lambda err: errors.append(str(err)))
        tab.on('request',lambda req: requests.append(req.url))
        tab.set_content((root/'index.html').read_text(encoding='utf-8'))
        assert tab.locator('.run').count()==8
        assert tab.evaluate('document.documentElement.scrollWidth<=innerWidth')
        tab.locator('.run').nth(1).click()
        assert '100.0%' in tab.locator('#metrics').inner_text()
        tab.select_option('#plane','3')
        tab.locator('.event').nth(0).click()
        assert int(tab.locator('#seek').input_value())==7
        tab.locator('#play').click()
        expect(tab.locator('#seek')).to_have_value(re.compile(r'^[1-9][0-9]+$'))
        tab.locator('#play').click()
        with tab.expect_download() as dl:
            tab.click('#save')
        assert len(json.load(open(dl.value.path())))==1
        tab.set_input_files('#file',str(root/'study.json'))
        expect(tab.locator('#origin')).to_contain_text('未重新审计')
        assert not errors and not requests,(errors,requests)
        print(width,"PASS layout, select, seek, replay, JSON export/import, no remote requests")
        tab.close()
    browser.close()
