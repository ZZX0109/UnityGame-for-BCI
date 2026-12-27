"""Smoke check --demo, optionally followed by --exchange-demo and --concurrent-demo."""
from playwright.sync_api import sync_playwright, expect
from pathlib import Path
import sys, json, re, shutil
root=Path(sys.argv[1]).resolve()
with sync_playwright() as p:
    browser=p.chromium.launch(executable_path=shutil.which('chromium'),headless=True,args=['--disable-dev-shm-usage'])
    def page(width,errors,requests):
        tab=browser.new_page(viewport={'width':width,'height':1020})
        tab.on('pageerror',lambda err: errors.append(str(err)))
        tab.on('request',lambda req: requests.append(req.url))
        return tab
    for width in (1440,390):
        errors=[]; requests=[]
        tab=page(width,errors,requests)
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
        if len(sys.argv)>2:
            tab.close()
            tab=page(width,errors,requests)
            tab.set_content((Path(sys.argv[2])/'index.html').read_text(encoding='utf-8'))
            expect(tab.locator('.run')).to_have_count(10)
            expect(tab.locator('#coverage')).to_contain_text("12 / 12")
            tab.locator('.event').filter(has_text="交出").click()
            expect(tab.locator('.event.now')).to_have_count(3)
            expect(tab.locator('#chart circle')).to_have_count(1)
            expect(tab.locator('#chart circle')).to_have_attribute('fill','#75afff')
            tab.locator('.run').nth(3).click()
            tab.locator('.event').filter(has_text="交出").click()
            expect(tab.locator('#chart circle')).to_have_attribute('fill','#50dfc0')
            tab.locator('.run').nth(5).click()
            expect(tab.locator('#coverage')).to_contain_text("75.0%")
            expect(tab.locator('#eligibility')).to_contain_text("未更新")
            assert "—" in tab.locator('#compare').inner_text()
            for step,count in ((2,1),(3,0),(5,0),(6,1),(7,1),(12,1),(13,0),(15,0)):
                tab.locator('#seek').evaluate("(s,n)=>{s.value=n;s.dispatchEvent(new Event('input'))}",step)
                expect(tab.locator('#chart circle')).to_have_count(count)
            for index, message in ((7,"全部缺失"),(8,"记录关闭")):
                tab.locator('.run').nth(index).click()
                expect(tab.locator('#coverage')).to_contain_text(message)
            tab.locator('.run').nth(9).click()
            expect(tab.locator('#eligibility')).to_contain_text("仍持物")
            assert tab.evaluate('document.documentElement.scrollWidth<=innerWidth')
            print(width,"PASS handoff directions, missing samples, delayed opening and unfinished hold")
        if len(sys.argv)>3:
            tab.close()
            tab=page(width,errors,requests)
            tab.set_content((Path(sys.argv[3])/'index.html').read_text(encoding='utf-8'))
            expect(tab.locator('.run')).to_have_count(8)
            expect(tab.locator('#holds')).to_contain_text("撤销松手 2 次")
            expect(tab.locator('#coverage')).to_contain_text("19 / 19")
            tab.locator('.event').filter(has_text="等待松手").first.click()
            expect(tab.locator('#chart circle')).to_have_count(1)
            tab.locator('.event').filter(has_text="撤销松手").first.click()
            expect(tab.locator('#chart circle')).to_have_count(2)
            tab.locator('.run').nth(1).click()
            expect(tab.locator('#holds')).to_contain_text("11 / 12")
            expect(tab.locator('#coverage')).to_contain_text("18 / 19")
            tab.locator('.run').nth(2).click()
            expect(tab.locator('#holds')).to_contain_text("仍在等待松手")
            expect(tab.locator('#holds')).to_contain_text("末步持有 2 件")
            expect(tab.locator('.metric strong').first).to_have_text("—")
            tab.locator('.run').nth(7).click()
            expect(tab.locator('#holds')).to_contain_text("末步持有 1 件")
            expect(tab.locator('.metric strong').first).to_have_text("—")
            assert tab.evaluate('document.documentElement.scrollWidth<=innerWidth')
            print(width,"PASS independent simultaneous holders, cancellation and unfinished release")
        assert not errors and not requests,(errors,requests)
        print(width,"PASS layout, select, seek, replay, JSON export/import, no remote requests")
        tab.close()
    browser.close()
