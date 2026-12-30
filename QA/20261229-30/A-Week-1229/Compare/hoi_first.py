"""Join Unity's actual failure site to per-trial logs. Do not infer an event time from a test start."""
import csv, re, sys
from pathlib import Path
from xml.etree import ElementTree as ET
from collections import defaultdict

def extract(folder):
    windows=defaultdict(list)
    path=folder/'抓取窗口'/'汇总.csv'
    if path.is_file():
        with path.open(encoding='utf-8-sig',newline='') as src:
            for line in csv.DictReader(src): windows[line['用例']].append(line)
    rows=[]
    xml=ET.parse(folder/'tests.xml')
    for case in xml.iter('test-case'):
        full=case.get('fullname')
        if '.Hoi' not in full or case.get('result')!='Failed': continue
        output=case.findtext('output','').splitlines()
        def matches(prefix):
            return [s.strip() for s in output if s.startswith(prefix)]
        wrist=matches('Wrist refusal')
        observed=matches(('HOI input err=', 'INPUT ', 'HOI movie '))
        stack=case.findtext('failure/stack-trace','')
        locations=re.findall(r'([\w]+Tests\.cs:\d+)',stack)
        message=' '.join(case.findtext('failure/message','').split())
        name=case.get('name')
        kind='原断言未通过'
        if 'geometry_changed' in message and matches('HOI movie '):
            kind='旧轨迹被布局校验拒绝'
        elif name=='EmptyCloseSwitchResetAndOpen' and '0.043999' in message:
            kind='正式杯仍按旧练习杯高度断言'
        elif name=='TwistInHandAndLift' and 'Sequence contains no matching' in message:
            kind='旧目标不存在，另核对盖接触'
        elif wrist and matches('HOI input err='):
            kind='腕部命令拒绝，检查双指接触'
        elif matches('INPUT ') and all('held=False' in s for s in matches('INPUT ')):
            kind='打印的各次手部输入均未持有'
        traces=windows[full]
        outputRow={'用例':full,'种子':case.get('seed'),'开始UTC':case.get('start-time'),
            '原始断言或异常':message,'源码行':' / '.join(locations),'排查方向':kind,'腕部拒绝次数':len(wrist),
            '拒绝记录':' / '.join(wrist),'首条状态':(observed or [''])[0],'末条状态':(observed or [''])[-1],
            '合成输入文件':' / '.join(r['原始目录'] for r in traces),
            '手物与首次近指步':' / '.join(r['手侧']+' '+r['物体']+' '+(r.get('首次近指步') or '未检出') for r in traces),
            '逐步证据':' / '.join(r['逐步窗口'] for r in traces if r['逐步窗口'])}
        rows.append(outputRow)
    assert len({r['用例'] for r in rows})==len(rows) and rows
    with (folder/'HOI失败定位.csv').open('w',encoding='utf-8-sig',newline='') as dst:
        writer=csv.DictWriter(dst,list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    print(folder.name,len(rows),'failed HOI cases,',sum(r['腕部拒绝次数'] for r in rows),'wrist refusals')

if __name__=='__main__':
    for name in sys.argv[1:]:
        extract(Path(__file__).resolve().parents[1]/name)
