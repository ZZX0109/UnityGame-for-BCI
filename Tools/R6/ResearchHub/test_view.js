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
vm.runInNewContext(ui,{document,setTimeout,clearTimeout});
assert.equal(ids.nav.children.length,4);
ids.events.children[0].click();assert.match(ids.at.textContent,/740 ms/);
ids.next.click();assert.match(ids.at.textContent,/760 ms/);
ids.nav.children[1].click();
for(const btn of ids.cases.children){btn.click();assert.equal(ids.mtitle.textContent,btn.textContent);assert.ok(ids.mchart.innerHTML.includes('<path'))}
ids.nav.children[2].click();ids.reset.click();ids.advance.click();
assert.equal(ids.signals.children[0].children[1].rows.length,2);
ids.nav.children[3].click();assert.equal(ids.count.textContent,'26 / 26 项');
ids.search.value='M08';ids.search.oninput();assert.equal(ids.count.textContent,'1 / 26 项');
ids.branch.value='r6/six-modules';ids.branch.onchange();assert.equal(ids.count.textContent,'0 / 26 项');
console.log('OK: synthetic DOM, 4 tabs, grip seek, 9 motion cases, gate steps, filters');
