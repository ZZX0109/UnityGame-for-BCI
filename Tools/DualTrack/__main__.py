"""python -B -m Tools.DualTrack --out ../new-run [--all]"""
import argparse
import dataclasses as dc
import json
from pathlib import Path
import subprocess
import uuid
from .common import ROOT, VERSION, CHANNELS, OBJECTS, CAPABILITIES, read_manual, read_input, save, table, freeze, digest, require
from .experiment import pair,run,script


def difference(a,b):
    for x,y in zip(a,b):
        if x['ms']!=y['ms'] or x['model']!=y['model'] or x['fault']!=y['fault']:
            return min(x['ms'],y['ms'])
    return None if len(a)==len(b) else min(len(a),len(b))*10


def publish(out,revision,frames):
    experiments=[]
    for name,policy,strength,fault in [('reference','none',1.,''),('weak','none',.12,''),
            ('fixed','fixed',.55,''),('need','need',.55,''),('bounded','need_slew',.55,''),
            ('passive','passive',0.,''),('stream','need_slew',.55,'stream'),
            ('stop','need_slew',.55,'stop'),('clutch','need_slew',.55,'clutch'),
            ('side','need_slew',.55,'side'),('early','need_slew',.55,'early')]:
        rows=tuple(script(fault=fault)) if fault else frames
        a,b=pair(out/name,rows,revision,policy,strength,fault=fault)
        for mode,result in [('T',b),('R',a)]:
            again=run(rows,mode,policy,strength,fault=fault)
            require(again['frames']==result['frames'],'order_dependency')
        experiments.append(dict(name=name,first=difference(a['frames'],b['frames']),R=a,T=b))
    return experiments


def pack(experiments,revision):
    data=[]
    for exp in experiments:
        case=dict(name=exp['name'],first=exp['first'] if exp['first'] is not None else -1)
        for mode in ('R','T'):
            summary=exp[mode]['summary']
            frames=exp[mode]['frames']
            series=[]
            for i,f in enumerate(frames):
                if i%5 and i!=len(frames)-1 and f['ms'] not in (case['first'],summary['first_ms']): continue
                vals=f['model']
                series.append(dict(active=round(max(map(abs,f['active'] or [0.])),6),ms=f['ms'],p=[round(v,6) for v in vals],
                    target=[round(v,6) for v in (f['target'] or [])],
                    item=[round(v,6) for v in f['position']],mask=f['pads'],held=bool(f['owner']),
                    table=f['table'],aid=round(max(map(abs,f['assist'] or [0.])),6)))
            case[mode]=dict(rows=series,trial=summary['run_id'],fault=summary['first_ms'] if summary['first_ms'] is not None else -1,reason=summary['reason'] or 'complete',
                policy=summary['policy'],done=summary['completed'],hash=summary['input_hash'])
        data.append(case)
    return dict(version=VERSION,revision=revision,cases=data)


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--out',type=Path,required=True)
    cli.add_argument('--mode',choices=('R','T','P'),default='P')
    source=cli.add_mutually_exclusive_group()
    source.add_argument('--input',type=Path)
    source.add_argument('--unity',type=Path,help='sealed local EX01 export, right hand for comparison or T')
    cli.add_argument('--motor',type=Path,help='local motor/1 decoder JSONL, requires matching right-side --input')
    cli.add_argument('--all',action='store_true')
    cli.add_argument('--pack',action='store_true',help='prepare synthetic Unity sample in the output folder')
    args=cli.parse_args()
    out=args.out.resolve()
    require(not out.is_relative_to(ROOT) and not out.exists(),'new_external_output_required')
    require(not ((args.input or args.unity) and args.pack),'never_package_external_data')
    revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    frames=read_manual(args.unity) if args.unity else read_input(args.input) if args.input else tuple(script())
    if args.motor:
        from .challenges import motor_gate
        require(args.input and not args.pack,'reference_required')
        frames=tuple(motor_gate(args.motor,frames))
    require(args.mode=='R' or frames[0].side=='right','right_only')
    out.mkdir(parents=True)
    if args.unity:
        import hashlib
        source_file=json.loads(args.unity.read_text(encoding='utf-8-sig'))
        save(out/'source.json',dict(sha256=hashlib.sha256(args.unity.read_bytes()).hexdigest(),
            revision=source_file['revision'],session=source_file['session'],origin='manual-replay'))
    if args.mode!='P':
        exp=run(frames,args.mode,'need_slew' if args.mode=='R' else 'none')
        exp['summary'].update(revision=revision,run_id=uuid.uuid4().hex)
        save(out/'input.json',freeze(frames))
        save(out/'result.json',exp)
        table(out/'frames.csv',exp['frames'])
        print(exp['summary'])
        return
    if args.input or args.unity:
        a,b=pair(out/'replay',frames,revision)
        cases=[dict(name='replay',R=a,T=b,first=difference(a['frames'],b['frames']))]
    else:
        cases=publish(out,revision,frames)
    if args.pack:
        save(out/'DualExamples.json',pack(cases,revision))
    results=[dict(case=c['name'],first_difference_ms=c['first'],**c[m]['summary'])
             for c in cases for m in 'RT']
    index=dict(schema=VERSION,revision=revision,capabilities=CAPABILITIES,objects=OBJECTS,
        trials=results,started=len(results),completed=sum(x['completed'] for x in results))
    table(out/'results.csv',results)
    if args.all:
        from .geometry import scan
        from .rehab import study
        from .teleop import capture
        from .bench import stress
        for name,func in [('wearable',scan),('rehab',lambda o:study(o,True)),('teleop',capture),('stress',stress)]:
            print('running',name,flush=True)
            folder=out/name
            folder.mkdir()
            index[name]=func(folder)
        from .envelope import scan_all
        index['envelope']=scan_all(out/'envelope')
        from .challenges import suite
        index['challenges']=suite(out/'challenges',revision)
        matrix=[]
        for kind in OBJECTS:
            for fault in ('','empty','stream','early','unknown','friction','graze'):
                for side in ('left','right'):
                    for mode in ('R','T'):
                        for seed in (17,18,19):
                            if mode=='T' and side=='left': continue
                            s=run(tuple(script(side,fault,seed)),mode,kind=kind,fault=fault,seed=seed)['summary']
                            if fault: require(not s['completed'],'false_success')
                            matrix.append(dict(fault=fault,**s))
        table(out/'matrix.csv',matrix)
        index['matrix']=dict(started=len(matrix),completed=sum(x['completed'] for x in matrix))
    save(out/'results.json',index)
    html=Path(__file__).with_name('view.html').read_text(encoding='utf8')
    payload=json.dumps(dict(revision=revision,cases=cases),ensure_ascii=False,allow_nan=False,
                       separators=(',',':')).replace('<',r'\u003c')
    (out/'index.html').write_text(html.replace('/*DATA*/',payload),encoding='utf8')
    print('desk proxy',index['completed'],'/',index['started'],out/'index.html')


if __name__=='__main__':
    main()
