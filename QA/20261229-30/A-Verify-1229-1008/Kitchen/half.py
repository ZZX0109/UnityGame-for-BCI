"""Outer hull diagnostics in mm. Measure volume and worst support against a full convex hull."""
from probe import *
from scipy.spatial import HalfspaceIntersection
def directions(bands):
 d=[]
 for m,el,offset in bands:
  a=(np.arange(m)+offset)*2*np.pi/m
  y=np.radians(el)
  d.extend(np.stack([np.cos(a)*np.cos(y),np.sin(a)*np.cos(y),np.zeros_like(a)+np.sin(y)],axis=1))
 return np.array(d+[[0,0,1],[0,0,-1]])
def skin(lo,hi):
 z=np.linspace(-44 if lo==16 else lo,hi,int(np.ceil((hi-(-44 if lo==16 else lo))/2))+1)
 return ring(sorted(set([lo]+[x for x in z if x>=lo]))).reshape(-1,3)
def outer(pts,d):
 b=(pts@d.T).max(axis=0)
 p=np.column_stack([d,-b])
 return HalfspaceIntersection(p,pts.mean(axis=0)).intersections
def eval_shape(lo,hi,d):
 pts=skin(lo,hi)
 v=outer(pts,d)
 a=ConvexHull(pts);b=ConvexHull(v)
 offs=(v@a.equations[:,:3].T+a.equations[:,3]).max(axis=1)
 return [lo,hi,len(b.vertices),len(b.simplices),max(offs),b.volume/a.volume-1, *v[np.argmax(offs)]]
samples=[(16,i)for i in (120,114,108,98,90,83,78,71.1)]+[(120-i,120)for i in (6,10,15,24)]+[(89,96),(83,91),(73,83)]
if __name__=='__main__':
 for bands in [[(20,0,0),(12,24,.5),(12,-24,.5),(8,54,.5),(8,-54,.5)],[(20,0,0),(12,19,.5),(9,-27,.5),(12,42,.5),(7,67,.5)],[(24,0,0),(12,19,.5),(8,-23,.5),(10,43,.5),(6,67,.5)]]:
  d=directions(bands)
  a=np.array([eval_shape(*x,d) for x in samples])
  print('n=',len(d),np.round(a.max(axis=0),3));print('uncut',np.round(a[0],4));print('worst',np.round(a[np.argmax(a[:,4])],4))
