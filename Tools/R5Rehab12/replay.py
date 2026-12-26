"""Package precomputed R5 C# scenarios for offline viewing without a web server."""
import csv
import json
from pathlib import Path
import statistics
import sys

here = Path(__file__).resolve().parent
docs = here.parents[1]/'Docs/R5Rehab12'
names = {'direct':'直通','mirror':'镜像','off':'无辅助','fixed':'固定辅助','manual':'手动','adaptive':'自适应'}
def paired():
    rows=list(csv.DictReader((docs/'paired.csv').open(encoding='utf-8')))
    result=[]
    for module, condition in dict.fromkeys((r['module'],r['condition']) for r in rows):
        subset=[r for r in rows if (r['module'],r['condition'])==(module,condition)]
        assert len(set(r['id'] for r in subset))==len(subset)==20
        def stat(data):
            if module=='M02':
                return f"{statistics.mean(float(r['errorMm']) for r in data):.2f} mm"
            return f"{sum(r['success']=='1' for r in data)} / {len(data)}"
        result.append(dict(name=module+' '+names[condition],total=stat(subset),
            holdout=stat([r for r in subset if r['split']=='holdout']),
            percent=None if module=='M02' else 100*sum(r['success']=='1' for r in subset)/len(subset),
            failures=[r['id'] for r in subset if r['success']=='0']))
    return result

def main():
    data=json.loads(Path(sys.argv[1]).read_text(encoding='utf-8'))
    for item in data:
        assert item['examples'][0]['frames'][-1]['data']['complete']
        assert not item['examples'][1]['frames'][-1]['data']['complete']
    before,after=[json.loads((docs/f'M08/{k}.json').read_text())['cases'] for k in ['before','fixed']]
    physical=(f"原 135 mm 抬升轨迹在 {before['A']['cupCollisionMs']} ms 撞到邻杯。抬升量改为 180 mm 后，"
              f"正确抓放、取消、无接触和错目标共 {sum(r['passed'] for r in after.values())} / {len(after)} 项符合预期。"
              f" A、B 放置误差分别为 {after['A']['goalErrorMm']} 和 {after['B']['goalErrorMm']} mm。")
    template=(here/'replay.html').read_text(encoding='utf-8')
    for name,value in [('SCENARIOS',data),('PAIRS',paired()),('PHYSICS',physical)]:
        template=template.replace('__'+name+'__',json.dumps(value,ensure_ascii=False,separators=(',',':')).replace('<',r'\u003c'))
    Path(sys.argv[2]).write_text(template,encoding='utf-8')
    print(len(data),'modules',sum(len(x['examples']) for x in data),'scenarios')

if __name__=='__main__': main()
