"""Offline HS03 channels and event audit. Python standard library only."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]/'Assets/VirtualHand'
HANDS={'EL':'Elena','G':'ZRH300','RH':'RH5'}
DIGITS=['拇指','食指','中指','环指','小指']
CHANNELS={'elena_goal':20,'elena':20,'glove_goal':5,'glove':5,'rh5_goal':13,'rh5':13,'followers':5}
CONDITION=('origin','source','assist','wristSource')
CYLINDER_FRAMES=300  # HandSyncTrial.Frames
EVENTS=('contact','grip','lifted','released','dropped')


def valid_number(v):
    return type(v) in (int,float) and math.isfinite(v)


def validate(path):
    rows=[]
    for line in path.read_text(encoding='utf-8-sig').splitlines():
        r=json.loads(line)
        if any(r[k]!=(rows[0] if rows else r)[k] for k in ('trial','session','build','clock','hand')):
            raise ValueError(f'{path.name} inconsistent trial identity')
        # The exporter can clear flags on its terminal STOP marker.
        # Never merge two active conditions into one cylinder score.
        if rows and r['trial'].lower()=='cylinder' and r['intent']!='STOP':
            if any(r.get(k)!=rows[0].get(k) for k in CONDITION):
                raise ValueError(f'{path.name} inconsistent cylinder source or assistance')
        # ToggleRecord writes the current tick first. Preserve its original time.
        seq=r['seq']
        if type(seq)!=int or seq<0 or (rows and seq!=rows[-1]['seq']+1):
            raise ValueError(f'{path.name} invalid or nonconsecutive sequence at row {len(rows)+1}')
        if not valid_number(r['t_ms']) or r['t_ms']!=25*seq:
            raise ValueError(f'{path.name} invalid absolute time at tick {seq}')
        if r.get('origin','synthetic') not in ('synthetic','offline_replay') or r.get('device_authorized') or r['hand']!='Right':
            raise ValueError('Expected the offline HS03 right hand fixture')
        bad_glove=r['quality'] in ('channel','pinch_unavailable')
        stopped=r['intent']=='STOP' or (not bad_glove and r['quality']!='OK')
        for k,n in CHANNELS.items():
            vec=r.get(k)
            if vec is not None and (not isinstance(vec,list) or len(vec) not in (0,n) or
                                    not all(map(valid_number,vec))):
                raise ValueError(f'{path.name} invalid {k} at {r["seq"]}')
            if stopped or (bad_glove and k.startswith('glove')): r[k]=None
        for k in HANDS:
            obj=r.get(k)
            if not obj or not obj.get('gap_mm') or stopped or (bad_glove and k=='G'):
                r[k]=None
                continue
            if (len(obj['gap_mm'])!=5 or not all(map(valid_number,obj['gap_mm'])) or
                any(type(obj.get(key))!=bool for key in EVENTS) or
                any(obj.get(key) is not None and type(obj[key])!=bool for key in ('palm_support','geometry_valid')) or
                any(obj.get(key) is not None and not valid_number(obj[key]) for key in ('slip_mm','min_proxy_gap_mm'))):
                raise ValueError(f'{path.name} invalid {k} transport at {r["seq"]}')
            if obj.get('slip_mm') is None or obj['slip_mm']<0: obj['slip_mm']=None
        rows.append(r)
    if not rows: raise ValueError(f'{path.name} is empty')
    return rows


def cylinder(rows,key):
    """Never collapse gaps into a valid transfer or count a close request as contact."""
    if rows[0]['trial'].lower()!='cylinder': return None
    times=dict.fromkeys(('palm_support','pre_contact','close','open',*EVENTS))
    proxy_gaps=[]
    invalid=unverified=0
    slip=[]
    gaps=[]
    failure=None
    for r in rows:
        if r['intent']=='CLOSE' and times['close'] is None: times['close']=r['t_ms']
        if r['intent']=='OPEN' and times['close'] is not None and times['open'] is None:
            times['open']=r['t_ms']
        obj=r[key]
        if not obj:
            unverified+=1
            if r['intent']!='STOP' and times['close'] is not None and times['released'] is None:
                failure=failure or 'missing_frame'
            continue
        gaps.append(obj['gap_mm'])
        # Older records included the palm in contact. Keep their timestamps
        # for inspection, but do not certify a transfer without geometry evidence.
        if obj.get('palm_support') and times['palm_support'] is None: times['palm_support']=r['t_ms']
        if obj.get('min_proxy_gap_mm') is not None: proxy_gaps.append(obj['min_proxy_gap_mm'])
        if obj.get('geometry_valid') is False: invalid+=1
        elif any(obj.get(k) is None for k in ('geometry_valid','min_proxy_gap_mm','palm_support')):
            unverified+=1
        for kind in EVENTS:
            stage='pre_contact' if kind=='contact' and times['close'] is None else kind
            if obj[kind] and times[stage] is None: times[stage]=r['t_ms']
        if times['grip'] is not None and times['released'] is None and not obj['grip']:
            failure=failure or 'grip_lost'
        if times['lifted']==r['t_ms'] and not obj['grip']:
            failure=failure or 'lift_without_grip'
        if any(times[k] is None for k in ('contact','grip','lifted')) or (times['released'] is not None and not obj['released']):
            obj['slip_mm']=None
        if obj['slip_mm'] is not None: slip.append(obj['slip_mm'])
    if not gaps: failure='missing_frame'
    if times['dropped'] is not None: failure='dropped'
    previous=-1
    for name in ('close','contact','grip','lifted','open','released'):
        if times[name] is None:
            failure=failure or 'no_'+name
            break
        if times[name]<previous or (times[name]==previous and name not in ('contact','released')):
            failure=failure or 'order_'+name
        previous=times[name]
    if rows[0]['seq']!=0 or len(rows)!=CYLINDER_FRAMES:
        failure='incomplete_recording'
    if rows[0].get('build','').endswith('-S21') and not failure:
        at_release=next(r[key] for r in rows if r[key]['released'])
        if at_release['height_mm']>1 or at_release['object_m']['y']<.09:
            failure='released_before_setdown'
        elif not any(x[key]['grip'] and x[key]['object_m']['y']>.09 and x[key]['lifted'] for x in rows):
            failure='missing_transport'
        elif rows[-1][key]['height_mm']>1 or rows[-1][key]['grip']:
            failure='not_at_rest'
    geometry_failure='invalid_geometry' if invalid else 'unverified_geometry' if unverified else None
    failure=failure or geometry_failure
    initial=(rows[0][key] or {}).get('palm_support') if rows[0]['seq']==0 else None
    return dict(first_ms=times, initial_palm_support=initial, min_proxy_gap_mm=min(proxy_gaps,default=None),
                invalid_geometry_frames=invalid, unverified_geometry_frames=unverified,
                geometry_failure=geometry_failure, min_gap_mm=list(map(min,zip(*gaps))) if gaps else None,
                max_slip_mm=max(slip,default=None), completed=failure is None, failure=failure)


def channel_names():
    model=json.loads((ROOT/'Experiments/InspireG2/Resources/G2Model.json').read_bytes())
    rig=json.loads((ROOT/'Resources/Rig/hand_rig_profile.json').read_bytes())
    short=lambda n:n.removeprefix('right_').removesuffix('_joint')
    return dict(elena=[f"{c['index']:02} {c['bone']} {c['note'].split(' about')[0]}" for c in
                       sorted(rig['channels'],key=lambda c:c['index'])],glove=DIGITS,
                rh5=[short(n) for n in model['names']],
                followers=[short(n['joint']) for n in model['nodes'] if n.get('follower')])


def generate(src,dest):
    data=[]
    trials=[]
    for file in sorted(src.glob('*.sync.ndjson')):
        rows=validate(file)
        info={k:rows[0][k] for k in ('session','trial','build','clock','source','hand')}
        info.update({k:rows[0].get(k) for k in CONDITION})
        info.update(device=rows[0].get('device'),
                    frames=len(rows),first_seq=rows[0]['seq'],last_seq=rows[-1]['seq'],
                    duration_ms=rows[-1]['t_ms']-rows[0]['t_ms'],quality=Counter(r['quality'] for r in rows),
                    valid_samples={k:sum(bool(r.get(k)) for r in rows) for k in CHANNELS},
                    models={k:cylinder(rows,k) for k in HANDS})
        trials.append(info)
        data.append(rows)
    if not data: raise ValueError('No *.sync.ndjson trials')
    cohorts={}
    for trial in trials:
        if trial['trial'].lower()=='cylinder':
            key=tuple(trial[k] for k in CONDITION)
            cohorts.setdefault(key,[]).append(trial)

    def counts_for(group, single):
        counts={}
        for k in HANDS:
            attempts=[t['models'][k] for t in group if t['models'][k] is not None]
            completed=sum(a['completed'] for a in attempts)
            counts[k]=dict(trials=len(attempts),completed=completed,
                           rate=completed/len(attempts) if attempts and single else None)
        return counts
    # Preserve raw totals for callers, but never pool rates across assistance regimes.
    counts=counts_for(trials,len(cohorts)==1)
    by_condition=[dict(zip(CONDITION,key),models=counts_for(group,True)) for key,group in cohorts.items()]
    out=dict(cylinder=counts,cylinder_by_condition=by_condition,trials=trials,
             tracking_accuracy=None,hardware_authorized=False)
    dest.mkdir(parents=True,exist_ok=True)
    (dest/'summary.json').write_text(json.dumps(out,ensure_ascii=False,allow_nan=False,indent=2)+'\n',encoding='utf-8')
    payload=json.dumps(dict(trials=trials,data=data,names=channel_names(),models=HANDS),
                       ensure_ascii=False,allow_nan=False,separators=(',',':')).replace('<',r'\u003c')
    (dest/'index.html').write_text(PAGE.replace('__DATA__',payload),encoding='utf-8')
    print(json.dumps(counts),len(data),'trials')
    return out

PAGE="""<!doctype html><html lang=zh-CN><meta charset=utf-8>
<meta name=viewport content="width=device-width, initial-scale=1">
<title>HS03 · 三模型同步回看</title>
<style>
body{font:15px system-ui,sans-serif;color:#192f44;background:#f2f6f7;margin:auto;max-width:1080px;padding:1rem}
h1{font-size:1.5rem}section,header{background:white;border:1px solid #d9e0e7;border-radius:10px;padding:12px;margin:10px 0}
header{position:sticky;top:0;z-index:1;box-shadow:0 3px 8px #1026490c}input{width:100%;accent-color:#097764}select{padding:4px;font:inherit}
small{color:#52687a}b{color:#076e64}strong{color:#b5520c}h2{font-size:1rem;margin:4px 0 8px}
.line{display:grid;grid-template-columns:min(35%,245px) 1fr 115px;align-items:center;font:12px monospace;border-top:1px solid #eef3f5}
svg{width:100%;height:36px;background:#f6fafb}path,line{fill:none;stroke-width:1.7;vector-effect:non-scaling-stroke}
line{stroke:#587082;stroke-width:1}table{width:100%;border-spacing:8px;text-align:left;font-variant-numeric:tabular-nums}
#stats{overflow:auto}#meta{overflow-wrap:anywhere}
</style>
<h1>HS03 · 三模型同步回看</h1>
<p>仅展示离线仿真。<b>实线为模型曲线</b>，<strong>虚线为目标</strong>。缺测或故障留空。无设备跟踪精度或实体控制。</p>
<header><label>试次 <select id="trial"></select></label>　<b id="cursor"></b>
<input id="tick" type=range min=0 step=1 value=0 aria-label="回放时间">
<small id="meta"></small></header>
<div id="stats"></div><main id="plots"></main>
<script>
const {data,names,trials,models}=__DATA__;
const id=k=>document.getElementById(k),sel=id('trial'),slider=id('tick'),plots=id('plots');
const dash='—',fmt=n=>Number.isFinite(n)?n.toFixed(3):dash;
const labels={invalid_geometry:'穿透超限',unverified_geometry:'几何缺测',incomplete_recording:'圆柱记录不完整',no_close:'无握合请求',no_contact:'未接触',no_grip:'无稳定支撑',no_lifted:'未抬起',no_open:'未请求释放',
no_released:'未释放',grip_lost:'持握中断',missing_frame:'中途缺帧',dropped:'掉落',lift_without_grip:'无支撑抬起'};
let lines=[],rows;
trials.forEach((t,i)=>sel.add(new Option(t.trial+' · '+t.hand+' · '+t.first_seq+'–'+t.last_seq,i)));
function move(){
 const i=+slider.value,r=rows[i];id('cursor').textContent=r.t_ms+' ms / '+rows.at(-1).t_ms+' ms　'+r.intent+'　'+r.quality;
 for(const {bar,value,a,b} of lines){
  const x=800*i/Math.max(1,rows.length-1);for(const k of ['x1','x2'])bar.setAttribute(k,x);
  value.textContent=fmt(a[i])+(b?' / '+fmt(b[i]):'');
 }
}
function group(title,keys,get,goal=null,bounds=null){
 const series=keys.map((_,i)=>[rows.map(r=>get(r,i)),goal?rows.map(r=>goal(r,i)):null]);
 const all=series.flat(2).filter(Number.isFinite);
 let [lo,hi]=bounds||[all.reduce((a,v)=>Math.min(a,v),0),all.reduce((a,v)=>Math.max(a,v),0)];
 if(hi===lo)hi=lo+1;
 const s=document.createElement('section');plots.append(s);
 s.innerHTML='<h2>'+title+'　<small>'+(all.length?fmt(lo)+' … '+fmt(hi):'缺测')+'</small></h2>';
 function path(arr,color,dotted){
  let d='',pen='M';arr.forEach((v,i)=>{if(!Number.isFinite(v)){pen='M';return}
   d+=pen+(800*i/Math.max(rows.length-1,1)).toFixed(2)+' '+(33-30*(v-lo)/(hi-lo)).toFixed(2);pen='L'});
  return '<path stroke="'+color+'" stroke-dasharray="'+(dotted?'5 3':'none')+'" d="'+d+'"/>';
 }
 series.forEach(([a,b],i)=>{
  const row=document.createElement('div');s.append(row);row.className='line';
  row.innerHTML='<span></span><svg viewBox="0 0 800 36" preserveAspectRatio="none">'+path(a,'#097764',false)+
      (b?path(b,'#d87921',true):'')+'<line y2="36"/></svg><span></span>';
  row.firstChild.textContent=keys[i];lines.push({a,b,bar:row.querySelector('line'),value:row.lastChild});
  row.querySelector('svg').onpointermove=ev=>{const box=ev.currentTarget.getBoundingClientRect();
   slider.value=Math.round((rows.length-1)*(ev.clientX-box.left)/box.width);move()};
 });
}
function show(){
 const t=trials[sel.value];rows=data[sel.value];lines=[];plots.replaceChildren();slider.max=rows.length-1;slider.value=0;
 id('meta').textContent=[t.session,t.clock,t.source,t.origin,'辅助 '+(t.assist??'未记录'),'腕部 '+(t.wristSource??'未记录'),t.build].join(' · ');
 const stats=id('stats');stats.replaceChildren();
 if(t.models.EL){
  const table=document.createElement('table');stats.append(table);
  table.innerHTML='<tr><th>圆柱 / ms</th><th>初始掌托</th><th>首次掌托</th><th>请求前触指</th><th>握合请求</th><th>请求后触指</th><th>持稳</th><th>抬起</th><th>释放</th><th>最大滑移 mm</th><th>代理最小间距 mm</th><th>超限 / 缺测帧</th><th>结果</th></tr>';
  for(const [k,v] of Object.entries(t.models)){
   const row=table.insertRow(),f=v.first_ms;
   const initial=v.initial_palm_support==null?dash:v.initial_palm_support?'有':'无';
   const status=[...new Set([v.failure,v.geometry_failure].filter(Boolean))].map(x=>labels[x]||x).join(' · ');
   for(const n of [models[k],initial,f.palm_support,f.pre_contact,f.close,f.contact,f.grip,f.lifted,f.released,
    fmt(v.max_slip_mm),fmt(v.min_proxy_gap_mm),v.invalid_geometry_frames+' / '+v.unverified_geometry_frames,
    v.completed?'完成':status])row.insertCell().textContent=n??dash;
  }
  if(Object.values(t.models).some(v=>v.unverified_geometry_frames)){
   const note=document.createElement('small');note.textContent='缺失几何证据的旧记录中，接触时刻可能包含掌托，不能据此确认触指。';stats.append(note);
  }
 }
 const ch=k=>(r,i)=>r[k]?.[i];
 group('Elena · 归一化控制 / 目标',names.elena,ch('elena'),ch('elena_goal'),[0,1]);
 group('手套 · 模拟弯曲 / 目标',names.glove,ch('glove'),ch('glove_goal'),[0,1]);
 group('RH5 · 主动关节 / 目标 · rad',names.rh5,ch('rh5'),ch('rh5_goal'));
 group('RH5 · 从动关节推算 · rad',names.followers,ch('followers'));
 if(t.models.EL)for(const k of Object.keys(models))group(models[k]+' · 指尖至圆柱表面 · mm',names.glove,(r,i)=>r[k]?.gap_mm[i]);
 move();
}
sel.onchange=show;slider.oninput=move;show();
</script></html>"""


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input',type=Path)
    parser.add_argument('output',type=Path)
    args=parser.parse_args()
    generate(args.input,args.output)
