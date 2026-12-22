"""One-way export of simulated Assessment06 sessions. Never infer user scores."""
import hashlib,json,sys,math
from pathlib import Path
if __package__:
    from . import review06
else:
    import review06

NAMES=dict(Reach="reach_start",Contact="first_contact",Hold="stable_grip",Lift="lift",
           Release="release",Placed="placed",Drop="drop",Lost="lost",Stop="stop")
def require(value,msg):
    if not value: raise ValueError(msg)

def publish(paths,out,batch,commit):
    require(batch.isascii() and batch.replace('-','').isalnum(),'batch')
    final=out/batch
    require(not final.exists(),'existing batch')
    partial=out/(batch+'.partial')
    require(paths, 'no sessions')
    streams={'events':[],'motion':[]}
    trials=[]
    seen=set()
    for path in paths:
      groups={}
      lines=(path/'events.ndjson').read_text(encoding='utf-8-sig').splitlines()
      require(lines, 'empty session')
      review06.summarize(lines)
      for line in lines:
        record=json.loads(line)
        groups.setdefault(record['trial'],[]).append(record)
      motion={}
      track=path/'wrist.ndjson'
      if track.exists():
          for line in track.read_text(encoding='utf-8-sig').splitlines():
              sample=json.loads(line)
              require(sample['trial'] in groups,'unbound wrist trial')
              motion.setdefault(sample['trial'],[]).append(sample)
      for number,records in groups.items():
        index=len(trials)
        first=records[0]
        require((first['session'],number) not in seen,'duplicate trial')
        seen.add((first['session'],number))
        require(records[-1]['phase']=='End','not closed')
        hand=dict(Left='L',Right='R',Both='both')[first['hand']]
        trial='T%03d'%(index+1)
        def common(t,stream,k,h):
            require(math.isfinite(t),'clock')
            return dict(v='r3/1',session=batch,trial=trial,stream=stream,seq=k,t_us=round(t*1e6),
                raw_time=t,raw_unit='s',raw_clock=first['clock'],clock=batch+'-'+trial,
                alignment='unity_realtime_session_only',source='sim',nature='estimated',
                assist=first['assistance'].lower(),hand=h,valid=True,ref=None,task=first['task'],
                scene='PhysicalGraspLab',tracking_quality='unavailable')
        last=-1
        count=0
        for n,r in enumerate(records,1):
            require(r['schema']=='assessment/06.1' and r['source']=='Simulation' and r['session']==first['session']
                    and r['seq']==n and r['time']>=last and r['clock']==first['clock'],'event sequence')
            last=r['time']
            if r['phase']=='Depth':continue
            row=common(last,'assessment',count,hand)
            row.update(kind='event',name=NAMES.get(r['phase'],r['phase']),original_name=r['phase'],
                       raw_seq=n,step=r['step'],object_id=str(r['objectId']) if r['objectId'] else None,
                       outcome=r['quality'] if r['phase']=='End' else None,reason=r['detail'] if r['phase']=='End' else None)
            streams['events'].append(row)
            count+=1
        state={}
        for m in motion.get(number,[]):
            require(first['time']<=m['time']<=records[-1]['time'],'motion outside trial')
            h=m['hand']
            require(m['session']==first['session'] and h in ('L','R'),'motion binding')
            k,prior=state.get(h,(0,-1))
            row=common(m['time'],'wrist'+h,k,h)
            require(row['t_us']>prior and m['seq']==k,'motion gap')
            require(not m['valid'] or len(m['p_m'])==3 and all(map(math.isfinite,m['p_m'])),'motion point')
            row.update(kind='motion',frame='unity_world_lh_y_up_z_forward',point='wrist',step=m['step'],
                       p_m=m['p_m'] if m['valid'] else None,valid=m['valid'],
                       reason=None if m['valid'] else 'model_unavailable',position_source='model_fk')
            streams['motion'].append(row)
            state[h]=(k+1,row['t_us'])
        trials.append(dict(session=batch,trial=trial,task=first['task'],hand=hand,assist=first['assistance'],
            outcome=records[-1]['quality'],motion_samples={h:t[0] for h,t in state.items()},
            sampling='events; model wrist per fixed step when available',missing=['measured_gaze','live_intent','measured_wrist']+([] if state else ['model_wrist'])))
    partial.mkdir()
    files=[]
    for key,rows in streams.items():
        if not rows:continue
        f=partial/(key+'.ndjson')
        data=b''.join((json.dumps(r,allow_nan=False)+'\n').encode() for r in rows)
        f.write_bytes(data)
        files.append(dict(path=f.name,bytes=len(data),sha256=hashlib.sha256(data).hexdigest(),records=len(rows)))
    manifest=dict(schema='r3/1',producer='B',source_commit=commit,batch_id=batch,input_batch_id=None,files=files,
                  trials=trials,clock='Unity.realtimeSinceStartupAsDouble, seconds to us; no cross-trial sync',
                  calibration_generation=None,command='python export06.py OUT BATCH COMMIT SESSION_DIR...')
    mf=partial/'manifest.json'
    mf.write_text(json.dumps(manifest,indent=2),encoding='utf8')
    require(json.loads(mf.read_bytes())==manifest,'manifest')
    for item in files:
        data=(partial/item['path']).read_bytes()
        require(hashlib.sha256(data).hexdigest()==item['sha256'] and len(data)==item['bytes']
                and len(data.splitlines())==item['records'],'readback')
    partial.rename(final)
    print(batch,files)
if __name__=='__main__':
    publish(list(map(Path,sys.argv[4:])),Path(sys.argv[1]),*sys.argv[2:4])
