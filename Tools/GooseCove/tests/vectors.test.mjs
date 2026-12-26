import {Round} from '../src/rules.js'
import assert from 'node:assert/strict'
import {test} from 'node:test'
import {readFileSync} from 'node:fs'

// The original web prototype addresses positions. Unity addresses type * 3 + copy.
const deck = Array.from({length:18},(_,pos)=>pos%6)
const pos = id => Math.floor(id/3)+id%3*6
test('canonical Unity IDs and the fixed web layout agree after each operation',()=>{
  let game
  const lines=readFileSync(new URL('vectors.tsv',import.meta.url),'utf8').trim().split(/\r?\n/)
  for(const row of lines.slice(1)){
    const [op,...expected]=row.split('\t')
    let result
    if(op==='reset'){game=new Round(deck);result='Reset'}
    else if(op==='undo'){result=game.undo()==null?'Rejected':'Undone'}
    else {
      const stored=game.take(pos(Number(op)))
      result=!stored?'Rejected':game.win?'Won':stored.removed.length?'Matched':'Stored'
    }
    assert.deepEqual([result,game.slots.map(i=>deck[i]).join('')||'-',String(game.cleared),
      String(18-game.gone.size-game.slots.length),game.win?'won':game.full?'full':'open'],expected,row)
  }
})
