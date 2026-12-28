// Offline sanity check for inline JavaScript actions on a small DOM test double.
// Does not validate layout or replace a browser test.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const html=fs.readFileSync(__dirname+'/ResearchHub.html','utf8');
class Element {
 constructor(){this.children=[];this.value='';this.classList={toggle(){}}}
 setAttribute(){}
 append(x){this.children.push(x)}
 replaceChildren(){this.children=[]}
 get rows(){return this.children}
 click(){this.onclick?.()}
}
const ids={};
for(const m of html.matchAll(/ id="([^"]+)"/g))ids[m[1]]=new Element();
ids.data.textContent=html.split('type="application/json">')[1].split('</script>')[0];
const panes=Array.from({length:4},()=>new Element());
const document={getElementById:k=>ids[k],createElement:()=>new Element(),querySelectorAll:()=>panes};
const ui=html.split('<script>')[1].split('</script>')[0];
const context=vm.createContext({document,setTimeout,clearTimeout});
vm.runInContext(ui,context);
assert.equal(ids.nav.children.length,4);
ids.events.children[0].click();assert.match(ids.at.textContent,/740 ms/);
ids.next.click();assert.match(ids.at.textContent,/760 ms/);
const episodes=ids.periods.children[0].children[1].rows;
assert.equal(episodes.length,3);
episodes[2].children[1].children[0].click();
assert.match(ids.at.textContent,/1720 ms/);
ids.nav.children[1].click();
for(const btn of ids.cases.children){btn.click();assert.equal(ids.mtitle.textContent,btn.textContent);assert.ok(ids.mchart.innerHTML.includes('<path'))}
const noiseRows=ids.sensitivity.children[0].children[1].rows;
assert.equal(noiseRows.length,6);
assert.equal(noiseRows[0].children[5].textContent,'3 / 3');
ids.dropout.checked=true;ids.dropout.onchange();
assert.equal(ids.probe.hidden,true);
assert.match(ids.coverage.textContent,/87[.]5%/);
assert.equal(ids.mtable.children[0].children[1].rows[0].children[0].textContent,'0–700');
assert.equal(ids.mtable.children[0].children[1].rows.at(-1).children[0].textContent,'900–1600');
assert.match(ids.mchart.innerHTML,/<path d="M[^"]+M[^"]+" stroke="#08776b"/);
ids.cases.children[4].click();
assert.match(ids.coverage.textContent,/92[.]1875%/);
const lastRow=ids.mtable.children[0].children[1].rows.at(-1).children;
assert.equal(lastRow[0].textContent,'900–2560');
assert.equal(lastRow[2].textContent,'—');
ids.dropout.checked=false;ids.dropout.onchange();
assert.equal(ids.probe.hidden,false);
assert.doesNotMatch(ids.mchart.innerHTML,/<path d="M[^"]+M[^"]+" stroke="#08776b"/);
ids.nav.children[2].click();ids.reset.click();ids.advance.click();
assert.equal(ids.signals.children[0].children[1].rows.length,2);
ids.confirmed.click();const steps=ids.signals.children[0].children[1].rows;
assert.equal(steps.length,13);
assert.deepEqual(steps.filter(r=>r.children[3].textContent==='STOP').map(r=>r.children[1].textContent),['371','550']);
ids.conflict.click();
const interleaved=ids.signals.children[0].children[1].rows;
assert.equal(interleaved[1].children[3].textContent,'OPEN');
assert.match(interleaved[1].children[6].textContent,/冲突/);
assert.deepEqual(interleaved.map(r=>r.children[4].textContent),['NONE','NONE','NONE','NONE','NONE','CLOSE','STOP']);
ids.instant.click();assert.equal(ids.signals.children[0].children[1].rows.length,10);
assert.ok(ids.periods.children[0].children[1].rows.length>0);
ids.nav.children[3].click();assert.equal(ids.count.textContent,'26 / 26 项');
ids.search.value='M08';ids.search.oninput();assert.equal(ids.count.textContent,'1 / 26 项');
ids.branch.value='r6/six-modules';ids.branch.onchange();assert.equal(ids.count.textContent,'0 / 26 项');
console.log('OK: synthetic DOM, 4 tabs, grip seek, 9 motion cases, gate steps, filters');
