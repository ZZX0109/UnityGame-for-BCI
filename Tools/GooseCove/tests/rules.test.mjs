import {Round,shuffle} from '../src/rules.js'
import test from 'node:test'
import assert from 'node:assert/strict'
const mk=()=>new Round(Array.from({length:18},(_,i)=>i%6))
test('near capacity, prefer a pair or ask for undo',()=>{
 const pair=mk(); [0,6,1,2,3,4].forEach(i=>pair.take(i))
 assert.deepEqual(pair.hint(),[12])
 const singles=mk(); [0,1,2,3,4,5].forEach(i=>singles.take(i))
 assert.deepEqual(singles.hint(),[]); singles.undo(); assert(singles.hint().length>0)
})
test('non adjacent triples and occupied protection',()=>{
 const r=mk(); r.take(0);assert.equal(r.take(0),false);r.take(1);r.take(6)
 assert.deepEqual(r.take(12).removed,[0,6,12]);assert.deepEqual(r.slots,[1]);assert.equal(r.take(0),false)
 assert.equal(r.undo(),1);assert.equal(r.undo(),undefined);assert.equal(r.cleared,1)
})
test('seventh slot can complete; otherwise undo',()=>{
 const a=mk();[0,1,2,3,4,6,12].forEach(i=>a.take(i));assert.equal(a.cleared,1);assert.equal(a.full,false)
 const b=mk();[0,1,2,3,4,5,6].forEach(i=>b.take(i));assert(b.full);assert.equal(b.take(12),false);b.undo();assert(b.take(12))
})
test('hints solve every board',()=>{for(let j=0;j<100;j++){
 let r=new Round(shuffle());for(let i=0;i<18;i++)assert(r.take(r.hint()[0]))
 assert(r.win);assert.equal(r.slots.length,0);assert.equal(r.cleared,6)
}})
