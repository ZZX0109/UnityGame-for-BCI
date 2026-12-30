"""Fit a fixed outer loft with a shared XY normal fan for arbitrary parallel cuts.
Each support interpolates linearly, so all constrained vertices stay inside after clipping.
Offline only. Units mm.
"""
from probe import *
from scipy.optimize import linprog
from scipy.sparse import coo_matrix
def loft(knots,n):
 z=np.linspace(16,120,521)
 skin=ring(z)
 phi=np.pi/2+np.arange(n)*2*np.pi/n
 normals=np.stack([np.cos(phi),np.sin(phi)],axis=1)
 samples=(skin[:,:,:2]@normals.T).max(axis=1)
 h=(ring(knots)[:,:,:2]@normals.T).max(axis=1)
 i=np.searchsorted(knots,z,side='right').clip(1,len(knots)-1)
 t=((z-knots[i-1])/(knots[i]-knots[i-1]))[:,None]
 c,s=np.cos(2*np.pi/n),np.sin(2*np.pi/n)
 A=[];B=[]
 def add(d,b):
  A.extend((len(B),k,v)for k,v in d.items())
  B.append(b)
 for r in range(len(z)):
  if z[r]>118.6:continue # tip sample is exactly 120 for uncut end, previous gap >=1.5
  for j in range(n):
   k=(i[r]-1)*n+j
   add({k:float(t[r,0]-1),k+n:-float(t[r,0])},-min(44,samples[r,j]+.055) if j==n//2 else -samples[r,j]-.055)
 for r in range(len(knots)):
  for j in range(n):
   add({r*n+(j-1)%n:-1,r*n+j:2*c,r*n+(j+1)%n:-1},-.02)
   if j==n//2:add({r*n+j:1},44)
 R,C,V=zip(*A)
 mat=coo_matrix((V,(R,C)),shape=(len(B),h.size))
 sol=linprog(np.ones(h.size),mat,np.array(B),bounds=[(float(v),None)for v in h.flatten()])
 assert sol.success
 h=sol.x.reshape(h.shape)
 v=np.einsum('ij,jk->ijk',h,normals)+np.einsum('ij,jk->ijk',(np.roll(h,-1,axis=1)-c*h)/s,normals[:,::-1]*[-1,1])
 return np.concatenate([v,np.tile(knots[:,None,None],(1,n,1))],axis=-1)
def measure2(lo,hi,knots,v):
 z=np.linspace(-44 if lo==16 else lo,hi,int(np.ceil((hi-(-44 if lo==16 else lo))/2))+1)
 skin=ring(sorted(set([lo]+[x for x in z if x>=lo]))).reshape(-1,3)
 def section(x):
  i=np.searchsorted(knots,x,side='right').clip(1,len(knots)-1)
  return v[i-1]+(v[i]-v[i-1])*((x-knots[i-1])/(knots[i]-knots[i-1]))
 hull=np.concatenate([section(lo),v[(knots>lo)&(knots<hi)].reshape(-1,3),section(hi)])
 q=ConvexHull(skin);p=ConvexHull(hull)
 def dist(pts,body):return (pts@body.equations[:,:3].T+body.equations[:,3]).max(axis=1)
 misses=dist(skin,p)
 return [lo,hi,len(q.vertices),len(p.vertices),len(p.simplices),round(max(misses),5),sum(misses>.0001),round(dist(hull,q).max(),3),round(p.volume/q.volume-1,4),round(hull[:,1].min(),4)]
if __name__=='__main__':
 samples=[(16,i)for i in (120,114,108,98,90,83,78,71.1)]+[(120-i,120)for i in (6,10,15,24)]+[(89,96),(83,91),(73,83)]
 for n,k in [(16,[16,28,45,80,96,108,116,120]),(18,[16,27,45,90,108,116,120]),(20,[16,45,90,108,116,120]),(18,[16,26,49,90,107,117,120])]:
  knots=np.array(k);v=loft(knots,n)
  arr=np.array([measure2(*x,knots,v)for x in samples])
  print(n,k,arr.max(axis=0));print(arr[0],arr[8])
