"""Browser regression for the local-only synthetic B report."""
from pathlib import Path
import sys
import os
from playwright.sync_api import sync_playwright


def check(path):
    with sync_playwright() as p:
        browser=p.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH'),headless=True)
        for width in (1280,390):
            page=browser.new_page(viewport=dict(width=width,height=920))
            errors=[]
            page.on('pageerror',lambda e:errors.append(str(e)))
            page.route('http**/*',lambda route:route.abort())
            page.goto(path.resolve().as_uri())
            buttons=page.locator('nav button')
            total=buttons.count()
            assert total in (6,9)
            for i in range(total):
                buttons.nth(i).click()
                if i==0:
                    assert '导向高度 12.0 mm' in page.inner_text('#detail')
                    assert page.input_value('#id')=='right-L-link-open-+0--0.04'
                    page.screenshot(path=str(path.with_name(f'fit-{width}.png')),full_page=True)
                    page.select_option('#side','left')
                    page.select_option('#mechanism','tendon')
                    assert page.input_value('#id').startswith('left-L-tendon')
                elif i==1:
                    assert '30 / 30' in page.inner_text('#out')
                    page.select_option('#group','holdout')
                    assert '10 / 10' in page.inner_text('#out')
                elif i==2:
                    assert page.locator('#seatgrid button').count()==50
                    page.locator('#seatgrid button').last.click()
                    assert '600 / 160' in page.inner_text('#detail')
                    page.screenshot(path=str(path.with_name(f'seat-{width}.png')),full_page=True)
                elif i==3:
                    assert '2530 ms' in page.inner_text('#detail')
                    page.select_option('#case','weak')
                    assert '4370 ms' in page.inner_text('#detail')
                elif i==4:
                    page.select_option('#method','optimized')
                    page.select_option('#series','continuous')
                    assert '40 帧' in page.inner_text('#out')
                elif i==6:
                    assert '4216' in page.inner_text('#out')
                    page.select_option('#part','edge')
                    assert '0.28' in page.inner_text('#out')
                elif i==7:
                    assert '385' in page.inner_text('#out')
                    page.select_option('#part','primary')
                    assert '122 / 144' in page.inner_text('#out')
                elif i==8:
                    assert '335 / 2625' in page.inner_text('#out')
                    page.select_option('#gesture','pinch')
                    assert '274 / 2625' in page.inner_text('#out')
                    page.select_option('#px','80')
                    page.select_option('#pz','160')
                    assert ' / 105' in page.inner_text('#out')
                else:
                    assert '6840' in page.inner_text('#body')
                assert not any(x in page.inner_text('#body') for x in ('undefined','NaN'))
                assert page.evaluate('document.documentElement.scrollWidth')<=width,(width,i)
                assert not errors,errors
            page.close()
            print(width,f'{total}/{total}')
        browser.close()


if __name__=='__main__':
    check(Path(sys.argv[1]))
