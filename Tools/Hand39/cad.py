import math
from pathlib import Path
import numpy as np
def parts(path):
    p={}
    offset=0
    for line in Path(path).read_text(encoding="utf8").splitlines():
        if line.startswith('o '):
            if p:offset+=len(v)
            v=[];f=[]
            p[int(line[7:9])]=v,f
        elif line.startswith('v '):v.append([float(x)*1000 for x in line.split()[1:]])
        elif line.startswith('f '):f.append([int(x)-offset-1 for x in line.split()[1:]])
    return {i:(np.array(a),np.array(b)) for i,(a,b) in p.items()}
groups=[[1,2,4,5,6,7,8],[23,24,19,16,18,11,20],[13,17,15,14,10,9,12],[27,21,26,22,25,29,28]]
def basis(v,f):
    a,b,c=v[f].transpose(1,0,2)
    n=np.cross(b-a,c-a); n/=np.linalg.norm(n,axis=1)[:,None]
    n[n[:,0]<0]*=-1
    key=np.array(__import__('collections').Counter(map(tuple,n.round(3).tolist())).most_common(1)[0][0])
    n=n[np.linalg.norm(n-key,axis=1)<.001].mean(axis=0); n[1]=0
    n/=np.linalg.norm(n); y=np.array([0.,1.,0.])
    return np.array([n,y,np.cross(n,y)]).T
def circles(v,f):
    import collections
    adj=collections.defaultdict(set)
    for a,b,c in f:
        adj[a].update([b,c]);adj[b].update([a,c]);adj[c].update([a,b])
    results=collections.defaultdict(set)
    for i,ns in adj.items():
        a=v[i]
        same=[j for j in ns if abs(v[j,0]-a[0])<.002]
        for r,j in enumerate(same):
            x,y=v[j,1:]-a[1:]
            for k in same[:r]:
                s,t=v[k,1:]-a[1:]
                D=2*(x*t-y*s)
                if abs(D)<1e-6:continue
                A=x*x+y*y;B=s*s+t*t
                q=(t*A-y*B)/D;w=(x*B-s*A)/D
                rad=(q*q+w*w)**.5
                if .45<rad<22:results[tuple(round(float(b),1)for b in [a[1]+q,a[2]+w,rad])].update([i,j,k])
    out=[]
    for (y,z,rad),ind in sorted(results.items(),key=lambda s:-len(s[1])):
        if len(ind)<12:continue
        if any(abs(I[0]-y)+abs(I[1]-z)+abs(I[2]-rad)<.25 for I in out):continue
        pts=v[abs(np.linalg.norm(v[:,1:]-[y,z],axis=1)-rad)<.12]
        for _ in range(2):
            a=pts[:,1:]
            y,z,c=np.linalg.lstsq(np.c_[2*a,np.ones(len(a))],(a*a).sum(axis=1),rcond=None)[0]
            rad=np.sqrt(c+y*y+z*z)
            pts=v[abs(np.linalg.norm(v[:,1:]-[y,z],axis=1)-rad)<.008]
            if not len(pts):break
        if len(pts)>=10:out.append([y,z,rad,pts[:,0].min(),pts[:,0].max(),len(pts)])
    return np.array(out)
def pinset(ps,g):
    B=basis(*ps[g[1]])
    fits=[]
    for id in g:
        v,f=ps[id]
        fits.append(circles(v@B,f))
    def near(j,y,z,r=1.6):
        cand=[a for a in fits[j] if abs(a[2]-r)<.06]
        return min(cand,key=lambda a:np.linalg.norm(a[:2]-[y,z]))
    def pt(j,y,z,r=1.6):
        a=near(j,y,z,r);return complex(*a[:2])
    P=pt(1,21,-35);Q=pt(3,9,-37)
    b=pt(1,35,-45);c=pt(3,24,-45)
    D=pt(3,36,-51);E=pt(4,3,-54);F=pt(5,15,-57)
    G=pt(2,4,-54)
    H=pt(5,-10,-91,.95)
    I=pt(6,5,-100)
    x=np.mean(near(1,21,-35)[3:5])
    return B,x,[P,Q,b,c,D,E,F,G,H,I],fits

def circle(a,b,r,s,sign):
    u=(b-a)/abs(b-a)
    x=(r*r-s*s+abs(b-a)**2)/(2*abs(b-a))
    return a+u*(x+1j*np.sign(sign)*math.sqrt(max(0,r*r-x*x)))
def solve(points,degrees):
    p,q,b,c,d,e,f,g,h,i=points
    def close(a,b,t,u,v):return circle(u,v,abs(t-a),abs(t-b),((t-a)/(b-a)).imag)
    k=np.exp(1j*math.radians(degrees))
    B=p+k*(b-p)
    C=close(b,q,c,B,q)
    D=q+(d-q)*(C-q)/(c-q);E=B+(e-b)*(C-B)/(c-b)
    F=close(d,e,f,D,E)
    G=D+(g-d)*(F-D)/(f-d);H=E+(h-e)*(F-E)/(f-e)
    I=close(g,h,i,G,H)
    return [p,q,B,C,D,E,F,G,H,I]
