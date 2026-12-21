// Offline smoke test for a full historical report. Run with Node and Playwright.
const {chromium}=require('playwright');
const {resolve,join}=require('node:path');
const {pathToFileURL}=require('node:url');
const assert=require('node:assert/strict');
const fs=require('node:fs');
(async()=>{
 const dir=resolve(process.argv[2]),dest=resolve(process.argv[3]);
 fs.mkdirSync(dest,{recursive:true});
 const browser=await chromium.launch({executablePath:process.env.CHROME_PATH,headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1440,height:970},locale:'zh-CN'});
  page.setDefaultTimeout(5000);
  const errors=[],requests=[];
  page.on('pageerror',e=>errors.push(e.message));
  page.on('request',r=>{if(!r.url().startsWith('file:'))requests.push(r.url())});
  await page.goto(pathToFileURL(join(dir,'index.html')).href);
  assert.deepEqual(errors,[]);
  const shot=name=>page.screenshot({path:join(dest,name+'.png')});
  const content=async pattern=>assert.match(await page.locator('#body').innerText(),pattern);
  const find=async name=>page.locator('#query').fill(name);
  await content(/合手/);await content(/杯 A/);
  await shot('cup');
  await page.locator('[data-m="G"]').click();await content(/选中/);
  await page.locator('[data-m="E"]').click();await content(/仅请求/);
  await page.locator('[data-m="EGH"]').click();await content(/同一目标/);
  await page.locator('#play').click();await page.locator('#play').click();
  await page.locator('[data-step="0"]').click();assert.equal(await page.locator('#at').textContent(),'0 ms');
  await find('cup-switch');await content(/目标改变/);await shot('switch');
  await find('no-wrist');await content(/缺少动作前的腕点/);
  await find('cylinder-drop');await content(/掉落/);
  await find('pour-support');await content(/33.3%/);
  await find('009-006');await content(/预测错误/);await content(/张手/);await shot('prediction');
  await find('T001');await content(/宿主/);await shot('host');
  await find('T002');
  if(await page.locator('[data-track]').count()){
    await page.locator('[data-track]').filter({hasText:'右手返回'}).click();
    await content(/45 点/);
    await shot('return');
  }
  await find('T003');await content(/执行失败/);await content(/超时/);
  await page.locator('summary').click();
  await page.locator('nav button').nth(1).click();
  assert.equal(await page.locator('#other table').nth(0).locator('tbody tr').count(),8);
  assert.equal(await page.locator('#other table').nth(1).locator('tbody tr').count(),4);
  await shot('models');
  for(const p of ['raw','val_only','frozen'])await page.locator('[data-p="'+p+'"]').click();
  await page.locator('nav button').nth(2).click();await shot('signal');
  assert.match(await page.locator('#other').innerText(),/R10-157/);
  await page.locator('nav button').first().click();await find('');
  for(const width of [1280,865,390]){
   await page.setViewportSize({width,height:865});
   await shot('w'+width);
   assert(await page.evaluate(()=>document.body.scrollWidth<=window.innerWidth),'overflow at '+width);
  }
  assert.deepEqual(errors,[]);assert.deepEqual(requests,[]);
  console.log('PASS | trial replay, controls, errors, model and signal tables, offline, 4 viewport widths')
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
