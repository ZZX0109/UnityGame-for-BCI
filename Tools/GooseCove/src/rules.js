export const names=['草莓','青蛙','皇冠','水手','熊猫','蝴蝶结']
export function shuffle(random=Math.random) {
 const a=Array.from({length:18},(_,i)=>Math.floor(i/3))
 for(let i=a.length-1;i>0;--i){let j=Math.floor(random()*(i+1));[a[i],a[j]]=[a[j],a[i]]}
 return a
}
export class Round {
 constructor(deck=shuffle()){
  this.deck=deck.slice(); this.slots=[]; this.gone=new Set()
 }
 get cleared(){return this.gone.size/3}
 get full(){return this.slots.length>=7}
 get win(){return this.gone.size===18}
 free(id){return Number.isInteger(id)&&id>=0&&id<18&&!this.gone.has(id)&&!this.slots.includes(id)}
 take(id){
  if(this.full||!this.free(id))return false
  const index=this.slots.push(id)-1
  let removed=this.slots.filter(i=>this.deck[i]===this.deck[id])
  if(removed.length>=3){
    removed.forEach(i=>this.gone.add(i))
    this.slots=this.slots.filter(i=>!this.gone.has(i))
  }else removed=[]
  return {index,removed}
 }
 undo(){return this.slots.pop()}
 hint(){
   if(this.full||this.win)return []
   const seen=new Set()
   let i=this.slots.at(-1)
   for(const id of this.slots){
     if(seen.has(this.deck[id])){i=id;break}
     seen.add(this.deck[id])
   }
   if(seen.size===6)return []
   if(i==null)i=this.deck.findIndex((_,j)=>this.free(j))
   return this.deck.map((t,j)=>t===this.deck[i]&&this.free(j)?j:-1).filter(j=>j>=0)}
}
