"""Summarise complete pairs only. Never tune from the holdout output."""
from pathlib import Path
import json
import csv
import sys
import shutil
import numpy as np
from collections import Counter

def read(path):
    with path.open(encoding='utf-8-sig') as f:
        return list(csv.DictReader(f))

def report(home,folder):
    dev=home/folder
    rng=np.random.default_rng(9281)
    out=['# EX06 合成试次','', '四路以同一字节输入独立运行，计时步长 10 ms。V1 保持默认，V2 仅在比较页主动选择。训练、诊断和真人出力均不在本实验范围。','']
    table=[]
    for title,filename,n in [('原回归','paired-80.csv',80),('冻结留出','holdout-new.csv',120),('保护','fault.csv',30)]:
        rows=read(dev/filename)
        assert len(rows)==4*n
        out.extend([f'## {title}','','| 策略 | 完成 | 终止事件 |','|---|---:|---|'])
        for i in range(4):
            branch=rows[i::4]
            events=Counter(x['reason'] for x in branch)
            out.append('| {} | {} / {} | {} |'.format(branch[0]['method'],events['complete'],n,'，'.join(f'{k} × {v}' for k,v in events.items())))
        out.append('')
        p=rows[2::4]
        q=rows[3::4]
        assert all(len({x['hash'] for x in rows[i:i+4]})==1 for i in range(0,len(rows),4))
        pairs=list(zip(p,q))
        good=[(x,y) for x,y in pairs if x['success']==y['success']=='True']
        if title=='保护':
            assert not any(y['success']=='True' for y in q)
            for x in q:
                ticks=[json.loads(line) for line in (dev/(x['id']+'-3.ndjson')).read_text(encoding='utf-8-sig').splitlines()]
                for t in ticks:
                    if t['fault'] or t['open'] or x['kind']=='zero':
                        assert not any(t['aid'].values()) and not any(t['assist']) and t['reason']!='recovery_limit'
            continue
        out.append(f"成功转失败 {sum(x['success']=='True' and y['success']=='False' for x,y in pairs)}，失败转成功 {sum(x['success']=='False' and y['success']=='True' for x,y in pairs)}，共同成功 {len(good)}。")
        out.extend(['','| 共同成功口径 | V1 | V2 | 平均变化 | 配对差 95% 区间 |','|---|---:|---:|---:|---:|'])
        for key,units in [('unionMs','干预并集 ms'),('peak','峰值腕偏差 mm'),('rms','RMS mm'),('p95','P95 mm')]:
            a,b=np.array([(float(x[key]),float(y[key])) for x,y in good]).T
            ci=np.percentile((b-a)[rng.integers(len(a),size=(5000,len(a)))].mean(axis=1),[2.5,97.5])
            out.append(f'| {units} | {a.mean():.6f} | {b.mean():.6f} | {(b.mean()/a.mean()-1)*100:+.3f}% | [{ci[0]:.4f}, {ci[1]:.4f}] |')
        out.append('')
        if title=='冻结留出':
            worst=sorted(good,key=lambda p:float(p[1]['peak'])-float(p[0]['peak']),reverse=True)[:5]
            out.append('按共同成功的峰值腕偏差增量列出最差五对。可用下方编号在同名目录查看原始输入与 V1、V2 两路完整轨迹。')
            for x,y in worst:
                k=x['id']
                sub=home/'Worst'/k
                sub.mkdir(parents=True,exist_ok=True)
                for path in [home/'Frozen'/(k+'.json'),*(dev/(k+'-'+str(i)+'.ndjson') for i in (2,3))]:
                    shutil.copyfile(path,sub/path.name)
                out.append(f"- {k}，{x['ms']} ms，{x['kind']}，峰值变化 {float(y['peak'])-float(x['peak']):+.5f} mm")
            out.extend(['','以下失败试次保留在 120 组分母内。'])
            for x in q:
                if x['success']=='False':out.append(f"- {x['id']}，{x['kind']}，{x['ms']} ms，{x['reason']}，终止于 {x['endMs']} ms。")
            for x,y in pairs:
                table.append([x['id'],x['kind'],x['commonPeak'],y['commonPeak'],x['commonRms'],y['commonRms'],x['reason'],y['reason']])
    with (home/'windows.csv').open('w',newline='') as f:
        csv.writer(f).writerows([['id','kind','V1commonPeak','V2commonPeak','V1commonRMS','V2commonRMS','V1','V2'],*table])
    out.extend(['','共同成功组按试次成对重采样 5000 次，随机种子 9281。全量共同时间窗见 windows.csv，失败时提前终止的轨迹不参与缩短干预的判断。',
        'V2 达到任务书的候选门槛，历史峰值平均 25.944 mm，仍未达到进一步优化目标 22.80 mm。保留 V1 默认。下一轮用新的开发集研究低频输入下的滑移预警与下降阶段到达误差，保持抓取阈值和主动释放不变。',
        '单条轨迹的 enter、exit、release 和 completed 为从零开始的 10 ms 帧号，segments 为毫秒半开区间。channelPeak 按五指每指四通道排列。限速和辅助重叠的步只计一次。'])
    (home/'comparison.md').write_text('\n'.join(out)+'\n',encoding='utf8')

if __name__=='__main__':
    report(Path(sys.argv[1]),sys.argv[2])
