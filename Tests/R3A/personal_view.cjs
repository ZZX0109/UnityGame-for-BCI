// Offline smoke checks for the three-subject comparison.
const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const {resolve, join}=require('node:path');
const {pathToFileURL}=require('node:url');
(async()=>{
  const dir=resolve(process.argv[2]);
  const browser=await chromium.launch({executablePath:process.env.CHROME_PATH, headless:true});
  try {
    const page=await browser.newPage({locale:'zh-CN'});
    const errors=[];
    page.setDefaultTimeout(5000);
    page.on('pageerror',e=>errors.push(String(e)));
    page.on('request',r=>{ if(!r.url().startsWith('file:')) errors.push(r.url()); });
    await page.goto(pathToFileURL(join(dir,'index.html')).href);
    for (const width of [1440,1024,390]) {
      await page.setViewportSize({width,height:960});
      for (const id of ['S01','S02','S04']) {
        await page.locator('[data-id="'+id+'"]').click();
        assert.equal(await page.locator('tbody tr').count(),12);
        const values=await page.locator('#summary').innerText();
        if(id==='S01') assert.match(values,/36\.1%/);
        if(id==='S02') {
          assert.equal(await page.locator('.frame').count(),192);
          assert.match(values,/7\.5 次/);
        }
        if(id==='S04') assert.match(values,/22\.2%/);
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth));
        if(width===1440 && id!=='S04') await page.screenshot({path:join(dir,id+'.png'),fullPage:true});
        await page.locator('#monitor').click();
        await page.locator('#filter').selectOption('OPEN');
        assert.equal(await page.locator('tbody tr').count(),12);
        await page.locator('#cue').click();
        await page.locator('#filter').selectOption('');
        assert.equal(await page.locator('tbody tr').count(),36);
      }
    }
    assert.deepEqual(errors,[]);
    console.log('PASS offline report | 3 widths x 3 subjects | open, rest and all trials');
  } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
