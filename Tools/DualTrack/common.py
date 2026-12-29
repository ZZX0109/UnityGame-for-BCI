"""SI-only extension to the existing hand and motor records. O03, O04, O08, O11, O14."""
import csv
import dataclasses as dc
import hashlib
import json
import math
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
VERSION = 'dual/1'
TIMEOUT = 250
HZ = 36000  # exactly divisible by all simulation and display rates
DIGITS = ('Thumb', 'Index', 'Middle', 'Ring', 'Little')
CHANNELS = tuple(f'{f}.{j}' for f in DIGITS for j in (
    ('CMC','MCP','IP','Opposition') if f=='Thumb' else ('MCP','PIP','DIP','Spread')))
OBJECTS = {  # primary grip volume m, mass kg, friction. Cup/block from R4 Item.
    'cup': (.080,.1375,.075,.64), 'block': (.036,.036,.025,.64),
    'cylinder': (.038,.100,.060,.85), 'soft': (.060,.06,.04,.55),
    'key': (.012,.05,.018,.58)}
CAPABILITIES = {k:dict(unit=u, simulation=s, physical_read=False, physical_write=False,
                        observed=None, reason='no_independent_device')
                for k,u,s in [('hand','normalized',20),('ZRH300','bend',5),
                              ('wearable','rad',15),('RH5-right','rad',13),('DEX','rad',7)]}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def digest(data):
    raw=json.dumps(data, sort_keys=True, separators=(',',':'), allow_nan=False).encode()
    return hashlib.sha256(raw).hexdigest()


def save(path, data):
    with Path(path).open('x',encoding='utf8') as f:
        json.dump(data,f,ensure_ascii=False,allow_nan=False,separators=(',',':'))


def table(path, rows):
    with Path(path).open('x', encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(rows[0]))
        w.writeheader()
        for r in rows:
            w.writerow({k:('NA' if v is None else json.dumps(v,ensure_ascii=False,allow_nan=False)
                          if isinstance(v,(dict,list,tuple)) else v) for k,v in r.items()})


def schedule(hz, seconds=1):
    require(hz>0 and HZ%hz==0,'rate')
    return range(0,HZ*seconds,HZ//hz)


def ordered(names, values):
    require(len(names)==len(values)==20 and set(names)==set(CHANNELS),'channels')
    require(all(isinstance(x,(int,float)) and not isinstance(x,bool) and 0<=x<=1 for x in values),'range')
    pairs=dict(zip(names,values))
    return tuple(pairs[k] for k in CHANNELS)


def pose(curl):
    return tuple(v for i in range(5) for v in
                 (curl, .8*curl, .76*curl, .5-.15*curl if i==0 else .5))


@dc.dataclass(frozen=True)
class Sample:
    seq:int
    ms:int
    received:int
    wrist:tuple
    controls:tuple
    command:str
    decision:bool
    side:str='right'
    origin:str='script'
    confidence:float=1.
    valid:bool=True
    clock:str='simulation'
    calibration:int=1
    confirmed:bool=True
    conflict:bool=False
    clutch:bool=False
    rotation:tuple=(0.,0.,0.,1.)

    def validate(self):
        require(all(type(x)==int and x>=0 for x in (self.seq,self.ms,self.received)), 'time')
        require(self.clock=='simulation' and self.received>=self.ms, 'clock')
        require(self.side in ('left','right') and self.calibration==1,'calibration')
        require(self.origin in ('script','manual-replay','synthetic','gaze','emg','eeg','tracking','motor/1'),'origin')
        require(self.command in ('OPEN','CLOSE','HOLD','REST','REJECT','STOP'),'command')
        require(all(type(x) is bool for x in (self.decision,self.valid,self.clutch,self.confirmed,self.conflict)), 'flags')
        require(0<=self.confidence<=1 and len(self.wrist)==3 and len(self.rotation)==4 and
                all(map(math.isfinite,self.wrist)) and abs(math.hypot(*self.rotation)-1)<1e-5,'pose')
        ordered(CHANNELS,self.controls)


def read_manual(path):
    """Read a sealed, locally exported EX01 trial. No inferred physiology or interpolation."""
    doc=json.loads(Path(path).read_text(encoding='utf-8-sig'))
    require(doc.get('schema')=='dual-hand/1' and doc.get('page')==0 and
            doc.get('recorded') and doc.get('sealedPath') is True and
            not doc.get('stopped',False) and not doc.get('missing',False),'capture_incomplete')
    require(doc['side'] in (0,1) and doc['session'] and doc['revision'],'capture_identity')
    side=('right','left')[doc['side']]
    samples=[]
    for row in doc['recorded']:
        require(row['seq']==len(samples) and row['side']==doc['side'],'record_order')
        f=Sample(row['seq'],row['ms'],row['ms'],tuple(row['wrist']),
                 ordered(doc['channels'],row['controls']),row['command'],True,
                 origin='manual-replay',side=side,rotation=tuple(row.get('rotation') or (0.,0.,0.,1.)))
        f.validate()
        require(0<=f.ms<=60000 and (0<f.ms-samples[-1].ms<=TIMEOUT if samples else f.ms==0),'capture_gap')
        samples.append(f)
    return tuple(samples)


def read_input(path):
    obj=json.loads(Path(path).read_text(encoding='utf-8-sig'))
    require(obj['version']==VERSION and obj['units']==['m','rad','s'] and obj['frames'],'schema')
    frames=[]
    for r in obj['frames']:
        require(set(r)=={f.name for f in dc.fields(Sample)},'missing_fields')
        f=Sample(**dict(r,wrist=tuple(r['wrist']),rotation=tuple(r['rotation']),
                        controls=ordered(obj['channels'],r['controls'])))
        f.validate()
        require(f.seq==len(frames) and (not frames or 0<f.ms-frames[-1].ms<=TIMEOUT),'discontinuity')
        frames.append(f)
    require(digest([dc.asdict(r) for r in frames])==obj['hash'],'input_hash')
    return tuple(frames)


def freeze(frames):
    rows=[dc.asdict(r) for r in frames]
    return dict(version=VERSION,units=['m','rad','s'],channels=CHANNELS,hash=digest(rows),frames=rows)


def external_motor(path):
    from Tools.BCIMotorLab.protocol import external
    with Path(path).open(encoding='utf-8-sig') as f:
        return tuple(external(json.loads(line) for line in f))


class Domain:
    """One writer per independently constructed world. A stopped lease never revives."""
    def __init__(self, mode, side='right'):
        require(mode in ('R','T','P') and side in ('left','right'),'mode')
        self.mode,self.side=mode,side
        self.session=uuid.uuid4().hex
        self.generation=self.count=0
        self.state='read_only' if mode=='P' else 'uncalibrated'
        self.last=self.terminal=self.target=None
        self.audit=[]

    def align(self, side, generation, parked=True):
        require(self.state=='uncalibrated' and side==self.side and generation==1 and parked,'calibration')
        require(self.mode!='T' or side=='right','right_only')
        self.state='ready'

    def arm(self):
        require(self.state=='ready','unauthorized')
        self.generation+=1
        self.state='running'
        return (self.mode,self.session,self.generation)

    def stop(self, now, why, held=False, supported=False):
        if self.terminal is None:
            self.generation+=1
            self.target=None
            self.state='locked'
            action=('unload' if supported else 'preserve_support') if self.mode=='R' else (
                'hold' if held and not supported else 'exit')
            self.terminal=dict(ms=now,reason=why,action=action,held=held,supported=supported)
            self.audit.append(self.terminal)
        return self.terminal

    def reset(self, released=True):
        require(self.state=='locked' and released and self.mode!='P','release_first')
        return Domain(self.mode,self.side)

    def accept(self, key, now, batch, held=False, supported=False):
        if self.state!='running' or key!=(self.mode,self.session,self.generation):
            return None
        def halt(reason):
            self.stop(now,reason,held,supported)
        if any(f.ms>now or f.received>now for f in batch):
            return halt('future')
        if any(f.command=='STOP' for f in batch):
            return halt('STOP')
        if self.last and now-self.last.ms>TIMEOUT and not batch:
            return halt('timeout')
        for row in batch:
            try:
                row.validate()
            except ValueError as err:
                return halt(str(err))
            if row.side!=self.side or not row.valid:
                return halt('side' if row.side!=self.side else 'tracking')
            if now-row.ms>TIMEOUT or self.last and row.ms-self.last.ms>TIMEOUT:
                return halt('timeout')
            if self.last and (row.seq<=self.last.seq or row.ms<=self.last.ms):
                return halt('out_of_order')
            self.last=row
            if row.conflict or not row.confirmed or row.confidence<.5 or row.origin=='gaze' or row.command in ('REST','REJECT'):
                self.target=None
                continue
            if row.decision:
                self.count+=1
                self.target=row
        return self.target


class Contact:
    """Consume geometry evidence. No access to a trajectory, predicted labels or goals."""
    def __init__(self, object_id):
        self.object_id=object_id
        self.owner=None
        self.streak=self.epoch=self.stable=0
        self.lift=False
        self.release=None
        self.last=-1
        self.fault=None

    def observe(self, step, actor, pads, geometry, on_table, opening, dropped, slip, speed, friction):
        if step!=self.last+1:
            self.streak=self.stable=0
            self.fault='gap'
        self.last=step
        if self.owner and actor!=self.owner:
            self.fault='contested'
            return
        if geometry is not True or dropped is not False or slip is None or on_table is None:
            self.fault='drop' if dropped else 'unknown_contact'
            self.streak=self.stable=0
            self.owner=None
            return
        support=bool(pads&1 and (pads&30).bit_count()>=3 and friction>0 and slip<.004)
        self.streak=self.streak+1 if support and not opening else 0
        if self.owner:
            if opening:
                if not on_table:
                    self.fault='early_release'
                if not pads:
                    self.release=self.epoch
                    self.owner=None
            elif not support:
                self.fault='lost_support'
                self.owner=None
            elif not on_table:
                self.lift=True
        elif self.streak>=5:
            self.owner=actor
            self.epoch+=1
            self.release=None
            self.lift=False
        self.stable=self.stable+1 if (self.release==self.epoch and self.lift and not self.owner
            and not pads and on_table and speed<=.005 and self.fault is None) else 0
