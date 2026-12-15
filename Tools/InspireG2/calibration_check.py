"""Read-only counterpart of Calibration.Validate. Sources accept either feed or raw labels."""
import math
import struct

_KINDS = {
    'SYNTHETIC':'Points','Points':'Points',
    'OPENXR_RIGHT':'OpenXR','OpenXR':'OpenXR',
    'CONTACT_IMPORT':'Contact','SYNTHETIC_CONTACT':'Contact','Contact':'Contact',
    'MANUAL':'Manual','Manual':'Manual',
    'DB8_LEFT_MIRRORED':'DB8','DB8':'DB8',
}
_ANGLES = ('neutral','half','flex','splay','opposed')
_TIMES = ('firstTime','lastTime')
_FRAMES = ('firstFrame','lastFrame')
_STATS = ('angleSd','ratioSd','ratios')


def _number(v):
    if type(v) not in (float,int) or not math.isfinite(v):
        raise ValueError('non-finite or missing number')
    return v


def _single(x):
    """Use Unity single precision at angle/ratio comparison boundaries."""
    return struct.unpack('<f',struct.pack('<f',_number(x)))[0]


def validate(c, source):
    """Return False for stale schemas, mismatched sources, partial or unstable fits."""
    try:
        if not isinstance(c,dict):
            return False
        op,cl = _single(c['open']),_single(c['closed'])
        if op>5 or cl<0 or _single(op-cl)<_single(.10):
            return False
        source_kind = _KINDS.get(source)
        saved = c.get('inputSource')
        matches = source_kind and source_kind==_KINDS.get(saved)
        if c.get('version')=='bench-v1':
            return (bool(matches or saved in ('',None)) and c.get('sampleSource') in ('',None) and
                    abs(_single(op-_single(1.08333)))<=_single(1e-6) and
                    abs(_single(cl-_single(.19444)))<=_single(1e-6) and
                    all(c.get(k) in (None,[]) for k in _ANGLES+_TIMES+_FRAMES+_STATS))
        if (c.get('version')!='bench-v2' or not matches or
                source_kind not in ('Points','OpenXR','Contact')):
            return False
        raw=c.get('sampleSource')
        if (_KINDS.get(raw)!=source_kind or raw==source_kind or
                source!=source_kind and raw!=source):
            return False
        for k in _ANGLES+_TIMES+_FRAMES+_STATS:
            if not isinstance(c[k],list) or len(c[k])!=(13 if k in _ANGLES else 5):
                return False
        a,b,f,s,_=([_single(v) for v in c[k]] for k in _ANGLES)
        if any(abs(_single(v))>_single(_single(math.pi)+_single(.00001))
               for key in _ANGLES for v in c[key]):
            return False
        if any(type(v)!=int or not 0<=v<=2147483647 for key in _FRAMES for v in c[key]):
            return False
        for i in range(5):
            first,last=(_number(c[k][i]) for k in _TIMES)
            if first<0 or not .05<=last-first<=1.05000001:
                return False
            if c['lastFrame'][i]-c['firstFrame'][i]<7:
                return False
            if i and (c['firstFrame'][i]<=c['lastFrame'][i-1] or first<=c['lastTime'][i-1]):
                return False
            if not (0<=_single(c['angleSd'][i])<=_single(.04) and
                    0<=_single(c['ratioSd'][i])<=_single(.025) and
                    0<=_single(c['ratios'][i])<=5):
                return False
        if any(abs(_single(v-_single(c['ratios'][i])))>_single(1e-6)
               for i,v in ((0,op),(4,cl))):
            return False
        for j in (0,1,2,4,6,7,8,9):
            if min(_single(b[j]-a[j]),_single(f[j]-b[j]))<_single(.03):
                return False
        return max(abs(_single(s[j]-a[j])) for j in (3,5))>=_single(.03)
    except (KeyError, TypeError, ValueError, OverflowError, struct.error):
        return False
