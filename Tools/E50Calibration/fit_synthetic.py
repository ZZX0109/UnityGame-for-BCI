"""Seeded software-only identifiability check; no network, hardware or profile writes.
Python 3.9+, standard library. Run from the project root with --out <new folder>.
"""
import argparse
import csv
import json
import math
import random
import statistics
from pathlib import Path

DT, PERIOD_US, CLOCK_US = .02, 20000, 100000
HEADER = ("trial_id,source,clock,t_us,period_us,valid,gear,stick_x,stick_y,"
          "cmd_v_m_s,cmd_yaw_deg_s,v_m_s,yaw_rate_deg_s,x_m,z_m,yaw_deg,reference,conditions")
# Intentionally displaced from the preview. Only the generator and evaluator see this.
TRUTH = dict(deadzone=.157, linear_exp=1.47, turn_exp=1.28,
             forward=.664, reverse=.344, turn=41.2, accel=.56, brake=.94, ramp=193., delay_ticks=3)
BASE = dict(deadzone=.12, linear_exp=1.35, turn_exp=1.2,
            forward=.60, reverse=.30, turn=35., accel=.5, brake=.8, ramp=175., delay_ticks=0)
UNITS = dict(deadzone="normalized",linear_exp="1",turn_exp="1",forward="m/s",reverse="m/s",
             turn="deg/s",accel="m/s^2",brake="m/s^2",ramp="deg/s^2",delay_ticks="20ms_ticks")


def step(v, goal, limit):
    return v + max(-limit, min(limit, goal-v))


def response(value, deadzone, exponent):
    return math.copysign((max(0., abs(value)-deadzone)/(1.-deadzone))**exponent, value)


def propagate(inputs, par):
    # Right-positive offline convention. Use the E50 nominal axle track and wheel limit.
    x = z = yaw = speed = turn = 0.
    result = []
    for i in range(len(inputs)):
        j = i-par['delay_ticks']
        u, v = inputs[j] if j >= 0 else (0., 0.)
        goal = response(v,par['deadzone'],par['linear_exp'])*par['forward' if v >= 0 else 'reverse']
        if speed*goal < 0:
            goal = 0.
        rate = par['brake' if abs(speed)>abs(goal) else 'accel']
        speed = step(speed,goal,DT*rate)
        turn = step(turn,par['turn']*response(u,par['deadzone'],par['turn_exp']),DT*par['ramp'])
        factor = max(1.,(abs(speed)+abs(math.radians(turn))*.55/2)/.8)
        speed /= factor
        turn /= factor
        mid = math.radians(yaw+.5*turn*DT)
        x += speed*DT*math.sin(mid)
        z += speed*DT*math.cos(mid)
        yaw += turn*DT
        result.append((speed,turn,x,z,yaw%360))
    return result


def training():
    command = [(0.,0.)]*24
    pulses = []
    # Isolated steady levels in each direction. No commanded reversals or arcs here.
    for axis in [0,1]:
        for sign in (1,-1):
            for amp in (.09,.14,.16,.18,.21,.25,.33,.42,.57,.72,.83,.94,1.):
                pair = (amp*sign,0.) if axis==0 else (0.,amp*sign)
                pulses.append((len(command),axis,amp*sign))
                command.extend([pair]*95+[(0.,0.)]*58)
    return command, pulses


def observe(command, seed):
    rng = random.Random(seed)
    truth = propagate(command, TRUTH)
    values = {}
    for i, row in enumerate(truth):
        if 0 < i < len(truth)-1 and rng.random()<.075:
            continue
        values[i] = tuple(v+rng.gauss(0,s) for v,s in zip(row,(.0015,.12,.001,.001,.08)))
    return values


def export(path, name, values, command=None):
    with (path/(name+'.csv')).open('w',encoding='utf-8',newline='') as f:
        out = csv.writer(f)
        out.writerow(HEADER.split(','))
        for i, state in sorted(values.items()):
            off = 0 if command is not None else CLOCK_US
            x,y = command[i] if command is not None else ('','')
            out.writerow([name,'simulated','physics_us' if command is not None else 'synthetic_clock',
                          i*PERIOD_US+off,PERIOD_US,True,5,x,y,'','',*state,'axle_xz','virtual_flat'])


def profile_fit(levels, d):
    # Profile out each signed scale by least squares. Exponents are shared across signs.
    def fit(axis):
        groups = ('turn',) if axis==0 else ('forward','reverse')
        def estimate(power):
            norms = {k:0. for k in groups}
            sums = {k:0. for k in groups}
            points = []
            for channel, amplitude, y in levels:
                if channel!=axis:
                    continue
                k = 'turn' if axis==0 else ('forward' if amplitude>0 else 'reverse')
                u = response(amplitude,d,power)
                sums[k] += u*y
                norms[k] += u*u
                points.append((k,u,y))
            scale = {k:sums[k]/norms[k] for k in groups}
            residual = sum((scale[k]*u-v)**2 for k,u,v in points)
            return residual,scale
        lo, hi = .65, 2.35
        for _ in range(22):
            l,r = (lo*2+hi)/3,(lo+hi*2)/3
            if estimate(l)[0] < estimate(r)[0]:
                hi = r
            else:
                lo = l
        power = .5*(lo+hi)
        cost, pars = estimate(power)
        pars['turn_exp' if axis==0 else 'linear_exp'] = power
        return cost/(.12 if axis==0 else .0015)**2, pars
    ang, turn = fit(0)
    lin, speed = fit(1)
    return ang+lin, dict(deadzone=d, **turn, **speed)


def identify(command, pulses, obs):
    if not command or any(x is None or y is None for x,y in command):
        raise ValueError('insufficient joystick evidence')
    levels, gradients = [], dict(accel=[],brake=[],ramp=[])
    for i, axis, amplitude in pulses:
        if i+96 >= len(command) or command[i+95]!=(0.,0.):
            raise ValueError('release time unknown')
        k = 1-axis
        steady = [obs[j][k] for j in range(i+76,i+95) if j in obs]
        if len(steady)<8:
            continue
        levels.append((axis,amplitude,statistics.mean(steady)))
        if abs(amplitude) != 1.:
            continue
        # Interior ramps with no saturation for this excitation schedule.
        def slope(start, stop, key, sign):
            points = [(j-start,obs[j][k]) for j in range(start,stop) if j in obs]
            if len(points)<4:
                return
            mid = statistics.mean(t for t,_ in points)
            b = sum((t-mid)*v for t,v in points)/sum((t-mid)**2 for t,_ in points)
            gradients[key].append(sign*b/DT)
        if axis==0:
            slope(i+5,i+10,'ramp',amplitude)
            slope(i+100,i+105,'ramp',-amplitude)
        else:
            slope(i+6,i+26,'accel',amplitude)
            slope(i+101,i+114,'brake',-amplitude)
    for channel in [0,1]:
        for sign in [1,-1]:
            amps = {abs(a) for c,a,_ in levels if c==channel and sign*a>0}
            if len(amps)<7 or min(amps)>.14 or max(amps)<1.:
                raise ValueError('insufficient signed response levels')
    if any(not samples for samples in gradients.values()):
        raise ValueError('missing ramp or neutral evidence')
    _, p = min((profile_fit(levels,i*.001) for i in range(40,301)),key=lambda item:item[0])
    for key,samples in gradients.items():
        p[key] = statistics.mean(samples)
    def loss(lag):
        y = propagate(command,dict(p,delay_ticks=lag))
        return sum(((v[0]-y[i][0])/.0015)**2+((v[1]-y[i][1])/.12)**2 for i,v in obs.items())
    p['delay_ticks'] = min(range(9),key=loss)
    return p


def evaluate(estimate, obs, shift):
    # Positive shift adds time to an already clock-corrected observation.
    positions, headings = [], []
    for i,y in sorted(obs.items()):
        j=i+shift
        if 0<=j<len(estimate):
            _,_,x,z,a=estimate[j]
            positions.append(math.hypot(x-y[2],z-y[3]))
            headings.append((a-y[4]+180)%360-180)
    def rms(xs):
        return math.sqrt(statistics.mean(x*x for x in xs))
    return dict(extra_offset_us=shift*PERIOD_US,pairs=len(positions),position_rmse_m=rms(positions),
                heading_rmse_deg=rms(headings),last_pair_m=positions[-1])


def main(out, seed):
    out.mkdir(parents=True,exist_ok=True)
    train,pulses=training()
    data=observe(train,seed)
    fit=identify(train,pulses,data)
    missing=[]
    for inputs,segments,obs in [([],pulses,data),(train,pulses,{}),(train,[],data),
                                 ([train[0]]*3,pulses,data)]:
        try:
            identify(inputs,segments,obs)
        except ValueError as e:
            missing.append(str(e))
        else:
            raise AssertionError("underidentified test should be rejected")
    report=dict(software_only=True, source='simulated', seed=seed, period_us=PERIOD_US,
                alignment_us=-CLOCK_US, profile='e50-preview-1', gear=5,
                training=dict(total=len(train),observed=len(data)),rejected=missing,
                recovery={k:dict(truth=t,fit=fit[k],bias=fit[k]-t,unit=UNITS[k]) for k,t in TRUTH.items()},
                holdout={})
    tests = {
        'reverse': [(0.,0.)]*20+[(0.,.84)]*123+[(0.,-.77)]*115+[(0.,.64)]*94+[(0.,0.)]*75,
        'corner': [(.78,.72)]*108+[(-.91,.66)]*136+[(.43,-.53)]*95+[(0.,0.)]*85,
    }
    export(out,'train_observed',data)
    export(out,'train_commands',{i:('','','','','') for i in range(len(train))},train)
    for index,(name,cmd) in enumerate(tests.items()):
        obs=observe(cmd,seed+index+1)
        pred=propagate(cmd,fit)
        export(out,name+'_predicted',dict(enumerate(pred)),cmd)
        export(out,name+'_observed',obs)
        report['holdout'][name]=dict(total=len(cmd),observed=len(obs),
            preview=evaluate(propagate(cmd,BASE),obs,0),
            recovered=evaluate(pred,obs,0),
            sensitivity=[evaluate(pred,obs,t) for t in (-3,-2,-1,0,1,2,3)])
    text=json.dumps(report,indent=2,allow_nan=False)
    (out/'fit.json').write_text(text+'\n',encoding='utf-8')
    print(text)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out',type=Path,required=True)
    parser.add_argument('--seed',type=int,default=1229)
    args=parser.parse_args()
    main(args.out,args.seed)
