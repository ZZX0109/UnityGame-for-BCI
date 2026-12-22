"""Optional offline companion. PYTHONPATH points at the matching R3A checkout.
python viewer06.py B/outbox/B... A/outbox/A... NEW.html [A/outbox/fixture]
No runtime hook, network connection, local storage, SDK or hardware output.
"""
import csv, json, sys, time
from html import escape
from pathlib import Path
from Tools.R3A.exchange import reconcile, verify, lines, obj, sha

def e(value):
    return escape(str(value if value is not None else '—'))

def group(row):
    return row['session'],row['trial']

def choices(decisions):
    return ''.join(f"<li>{e(d['mode'])} · {d['t_us']/1e6:.3f} s · {e(d['hand'])} · {e(d['command'])} → {e(d['target_id'])}　{e(d['reason'])}</li>"
                   for d in decisions) or '<li>无意图决策，未执行控制。</li>'

def view(source,answer,fixture=None):
    data=reconcile(answer,source)
    meta=verify(source)
    events=lines(source/'events.ndjson')
    metrics=list(csv.DictReader((answer/'metrics.csv').open(encoding='utf-8-sig')))
    decisions=lines(answer/'decisions.ndjson')
    quality=obj(answer/'quality.json')
    trials={group(t):t for t in meta['trials']}
    if len(trials)!=len(meta['trials']) or {group(r) for r in events}!=set(trials):
        raise ValueError('ambiguous trial')
    if len(set((group(m),m['metric'],m['hand']) for m in metrics))!=len(metrics):
        raise ValueError('duplicate metric')
    if any(group(r) not in trials for r in metrics+decisions):
        raise ValueError('unmatched trial')
    history=all(t['task']=='SDK-PRED' for t in trials.values())
    heading=('历史 EEG 指令 · Elena 模型响应' if history else '桌面训练试次')
    context=('固定手腕 · 辅助显示 · 非实时 · 无真人腕部轨迹 · 不评定自主运动' if history else '仿真腕部轨迹')
    parts=['''<!doctype html><html lang="zh-CN"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
<title>Neuralife · 试次复核</title>
<style>
body{background:#f2f6f7;color:#182f3b;max-width:1000px;margin:auto;padding:4vw;font:16px/1.65 "Microsoft YaHei",sans-serif}
b,summary{color:#006d68}h1{font-size:34px;margin:10px 0}article{padding:24px 28px;margin:20px 0;background:white;border:1px solid #d2dfe5;border-radius:14px}
small{color:#526979}h2{margin:0;font-size:21px}summary{cursor:pointer;margin-top:12px}i{font-style:normal;color:#bd4621}strong{font-size:20px;float:right}table{border-collapse:collapse;width:100%;font-size:14px}
td,th{padding:6px 8px;text-align:left;border-bottom:1px solid #d7e5e7;overflow-wrap:anywhere}details{overflow:auto}
</style><b>NEURALIFE　 /　离线复核</b><h1>'''+heading+'''</h1>仅供回顾 · '''+context+''' · 不写回训练成绩或控制设备<br>''',
        f"<small>输入 {e(data['source'])}　/　分析 {e(data['reply'])}　/　有效记录 {quality['n_valid']} / {quality['n_total']}　/　模型姿态缺测 {quality['reasons'].get('model_unavailable',0)}</small>"]
    for key,t in trials.items():
        ev=[r for r in events if group(r)==key]
        ms=[r for r in metrics if group(r)==key]
        last=ev[-1]
        expected='replay' if history else 'sim'
        if any(r['task']!=t['task'] or r['source']!=expected or r['assist']!=t['assist'].lower() for r in ev+ms):
            raise ValueError('host mismatch')
        if history:
            if (t['source']!='replay' or t['assist']!='display_hold_fixed_wrist' or
                    ev[0]['original_name']!='sdk_command' or
                    any(r['stream']!='elena' or r['nature']!='estimated' or r['seq']!=i or
                        any(r[k]!=t[k] for k in ('hand','command','run','object_id','source_trial'))
                        for i,r in enumerate(ev))):
                raise ValueError('replay mismatch')
            parts.append(f"<article><strong>{e(t['command'])} · 模型峰高 {float(t['peak_height_mm']):.2f} mm</strong>"
                         f"<h2>{e(t['run'])}　{e(key[1])}</h2><small>手别 {e(t['hand'])}　"
                         f"指令序号 {e(t['sdk_seq'])}　几何无效步 {e(t['invalid_geometry_ticks'])}　相对指令时间</small>")
        else:
            if last['original_name']!='End' or last['outcome']!=t['outcome']:
                raise ValueError('host mismatch')
            status='<b>达标</b>' if last['outcome']=='Pass' else '<i>未达标</i>'
            task={'Cup':'取杯','Touch':'触碰并返回','Cylinder':'圆柱取放','Pour':'倒奶','Blocks':'方块转移'}.get(t['task'],t['task'])
            parts.append(f"<article><strong>{status} · {e(last['reason'])}</strong><h2>{e(key[1])}　{e(task)}</h2><small>任务手 {e(t['hand'])}　辅助 {e(t['assist'])}　计时从 Ready 开始</small>")
        parts.append('<p>'+'　'.join(f"{e(m['hand'])} 腕路程 <b>{float(m['value']):.1f} mm</b>" for m in ms
                         if m['valid']=='True' and m['metric'] in ('L_length_mm','R_length_mm'))+'</p>')
        selected=[d for d in decisions if group(d)==key]
        if selected or not history:
            parts.append('<ul>'+choices(selected)+'</ul>')
        parts.append('<details><summary>事件与物体编号</summary><table><tr><th>相对秒</th><th>原始事件</th><th>物体</th></tr>')
        parts.extend(f"<tr><td>{(r['t_us']-ev[0]['t_us'])/1e6:.4f}</td><td>{e(r['original_name'])}</td><td>{e(r['object_id'])}</td></tr>" for r in ev)
        parts.append('</table></details><details><summary>指标明细 · 缺测 '+str(sum(m['valid']!='True' for m in ms))+' 项</summary><table>')
        for m in ms:
            value=(f"{float(m['value']):.4g} {e(m['unit'])}" if m['valid']=='True' else '缺测 · '+e(m['reason']))
            parts.append(f"<tr><td>{e(m['hand'])}</td><td>{e(m['metric'])}</td><td>{value}</td><td>{e(m['n_valid'])}/{e(m['n_total'])}</td></tr>")
        parts.append('</table></details></article>')
    if fixture:
        f=verify(fixture,'A')
        demo=lines(fixture/'decisions.ndjson')
        if f['input_batch_id'] is not None or any(d['source']!='sim' or not d['preview_only'] for d in demo):
            raise ValueError('not a standalone fixture')
        parts.append('<details><summary>独立夹具 · '+e(f['batch_id'])+' · 与上述试次无关联</summary><ul>'+choices(demo)+'</ul></details>')
    return ''.join(parts)+'</html>'

if __name__=='__main__':
    b,a,dest,*extra=map(Path,sys.argv[1:])
    start=time.perf_counter()
    content=view(b,a,*extra)
    with dest.open('x',encoding='utf8') as f:
        f.write(content)
    print('PASS',b.name,a.name,'ms',round(1000*(time.perf_counter()-start),2))
