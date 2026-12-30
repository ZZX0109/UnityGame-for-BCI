"""Local template layout smoke. Use real print CSS and a printable A4 landscape viewport."""
from pathlib import Path
import sys
from playwright.sync_api import sync_playwright
site=Path(__file__).resolve().parent / sys.argv[1]
with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path='C:/Program Files/Google/Chrome/Application/chrome.exe',headless=True,args=['--disable-background-networking'])
    try:
        page=browser.new_page(viewport={'width':1062,'height':733},offline=True)
        page.route('http://**/*',lambda r:r.abort())
        page.route('https://**/*',lambda r:r.abort())
        page.emulate_media(media="print")
        page.goto((site/'桌面首轮操作卡.html').as_uri())
        page.evaluate('document.fonts.ready')
        assert page.locator('tbody tr').count()==11
        w,h=page.locator('main').evaluate('el => [el.scrollWidth,el.scrollHeight]')
        print('11 rows',w,h,'within 1062x733 required')
        assert w<=1062 and h<=733
    finally:
        browser.close()
