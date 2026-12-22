const {chromium}=require("playwright");
const {join,resolve}=require("node:path");
const {pathToFileURL}=require("node:url");
const fs=require("node:fs");
const assert=require("node:assert/strict");

(async()=>{
  const root=resolve(process.argv[2]);
  const data=JSON.parse(fs.readFileSync(join(root,"test/summary.json"),"utf8"));
  const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME_PATH});
  try{
    const page=await browser.newPage({locale:"zh-CN"});
    const errors=[];
    page.on("pageerror",e=>errors.push(String(e)));
    page.on("request",r=>{if(!r.url().startsWith("file:"))errors.push(r.url())});
    await page.goto(pathToFileURL(join(root,"review/index.html")).href);
    assert.equal(await page.locator("option").count(),18);
    for(const width of [1440,980,390]){
      await page.setViewportSize({width,height:980});
      for(const k of [...Object.keys(data),"all"]){
        await page.selectOption("#group",k);
        const cue=await page.locator("#cue tr.focus td").allTextContents();
        const trace=await page.locator("#stream tr.focus td").allTextContents();
        assert.equal(Number(cue[2]),data[k].fused.cue.open_tp);
        assert.equal(Number(cue[4]),data[k].fused.cue.cross);
        assert.equal(Number(trace[6]),data[k].fused.trace.entries);
        assert.equal(await page.locator("#methods tbody tr").count(),15);
        assert.equal(await page.locator("#stream tbody tr").count(),6);
        assert.ok(await page.evaluate(()=>!document.body.innerText.includes("undefined") &&
          document.documentElement.scrollWidth<=window.innerWidth));
      }
      if(width===1440)await page.screenshot({path:join(root,"review/preview.png"),fullPage:true});
    }
    assert.deepEqual(errors,[]);
    console.log("PASS offline 18 views x 3 widths");
  }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
