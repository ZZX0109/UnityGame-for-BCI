const {chromium}=require("playwright");
const {join,resolve}=require("node:path");
const {pathToFileURL}=require("node:url");
const fs=require("node:fs");
const assert=require("node:assert/strict");
(async()=>{
  const root=resolve(process.argv[2]);
  const data=JSON.parse(fs.readFileSync(join(root,"summary.json"),"utf8"));
  const errors=[];
  const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME_PATH});
  try{
    const page=await browser.newPage({locale:"zh-CN"});
    page.setDefaultTimeout(5000);
    page.on("pageerror",e=>errors.push(String(e)));
    page.on("request",r=>{if(!r.url().startsWith("file:"))errors.push(r.url())});
    await page.goto(pathToFileURL(join(root,"index.html")).href);
    for(const width of [1440,980,390]){
      await page.setViewportSize({width,height:940});
      for(const k of ["history","extra","validation","total",...Object.keys(data).filter(i=>i.startsWith("S")),"unseen"]){
        if(k.startsWith("S"))await page.selectOption("#individual",k);
        else await page.locator('button[data-k="'+k+'"]').click();
        const rows=await page.locator("#streams tbody tr.selected td").allTextContents();
        assert.equal(Number(rows[5]),data[k].trace.pooled.entries);
        assert.equal(Number(rows[1]),data[k].trace.pooled.OPEN_hit);
        assert.equal(await page.locator("#alg tbody tr").count(),14);
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth));
      }
      if(width===1440)await page.screenshot({path:join(root,"comparison.png"),fullPage:true});
    }
    assert.deepEqual(errors,[]);
    console.log("PASS offline 17 views x 3 widths");
    if(process.argv[3]){
      const final=resolve(process.argv[3]);
      const results=JSON.parse(fs.readFileSync(join(final,"summary.json"),"utf8"));
      await page.goto(pathToFileURL(join(final,"index.html")).href);
      assert.equal(await page.locator("option").count(),19);
      for(const width of [1440,980,390]){
        await page.setViewportSize({width,height:980});
        for(const k of [...Object.keys(results),"held"]){
          await page.selectOption("#who",k);
          assert.equal(await page.locator("article:visible").count(),1);
          const active=page.locator("article:visible");
          assert.equal(await active.getAttribute("id"),k);
          const cells=await active.locator("table").nth(1).locator("tbody tr").nth(1).locator("td").allTextContents();
          assert.equal(Number(cells[6]),results[k].aligned.trace.entries);
          assert.equal(Number(cells[1]),results[k].aligned.trace.OPEN_hit);
          assert.equal(await active.locator("table").last().locator("tbody tr").count(),6);
          assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth));
        }
        if(width===1440)await page.screenshot({path:join(final,"comparison.png"),fullPage:true});
      }
      assert.deepEqual(errors,[]);
      console.log("PASS offline 19 views x 3 widths");
    }
  }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
