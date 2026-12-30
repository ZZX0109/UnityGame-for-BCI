"""Millimetres. Independent geometry model for KitchenCut, no Unity physics or scoring."""
from scipy.spatial import ConvexHull
import numpy as np
import csv
from pathlib import Path
def ring(z):
 z=np.atleast_1d(z).reshape(-1,1)
 def lerp(a,b):return ((z-a)/(b-a)).clip(0,1)
 def sm(a,b):v=lerp(a,b);return v*v*(3-2*v)
 a=np.arange(48)*np.pi/24
 t=sm(16,46);u=sm(42,92)
 x=23*t+17*u;y=-8*t+3*u
 rr=np.sqrt(np.maximum(0,1936-z*z));q=sm(12,26)
 r=((1-q)*rr+q*(39+1.5*u))*np.sqrt(1-lerp(89,120)**2)
 irregular=1+.026*np.sin(3*a+z*.02)+.016*np.cos(5*a-z*.09)
 arc=np.sin(np.pi*lerp(23,68))
 return np.stack([x+(1+.08*t)*r*np.cos(a)*irregular+5*arc*np.maximum(0,np.cos(a)),np.maximum(-44,y+r*np.sin(a)*irregular),z+0*a],axis=-1)
def cage(skin,sections,n):
 phi=np.pi/2+np.arange(n)*2*np.pi/n
 normals=np.stack([np.cos(phi),np.sin(phi)],axis=1)
 h=(ring(sections)[:,:,:2]@normals.T).max(axis=1)
 z=skin[:,2]
 i=np.searchsorted(sections,z,side='right').clip(1,len(sections)-1)
 t=((z-sections[i-1])/(sections[i]-sections[i-1]))[:,None]
 errors=skin[:,:2]@normals.T-((1-t)*h[i-1]+t*h[i])
 pad=np.zeros_like(h)
 np.maximum.at(pad,i-1,errors);np.maximum.at(pad,i,errors)
 h+=pad
 h+=.025
 c,s=np.cos(2*np.pi/n),np.sin(2*np.pi/n)
 v=np.einsum('ij,jk->ijk',h,normals)+np.einsum('ij,jk->ijk',(np.roll(h,-1,axis=1)-c*h)/s,normals[:,::-1]*[-1,1])
 v[:,:,1]=v[:,:,1].clip(-44,None)
 return np.concatenate([v,np.tile(sections[:,None,None],(1,n,1))],axis=-1).reshape(-1,3)
def measure(lo,hi,knots,n):
 z=np.linspace(-44 if lo==16 else lo,hi,int(np.ceil((hi-(-44 if lo==16 else lo))/2))+1)
 skin=ring(sorted(set([lo]+[x for x in z if x>=lo]))).reshape(-1,3)
 sections=np.array([lo]+[x for x in knots if lo+.5<x<hi-.5]+[hi])
 hull=cage(skin,sections,n)
 q=ConvexHull(skin);p=ConvexHull(hull)
 def dist(pts,body):return (pts@body.equations[:,:3].T+body.equations[:,3]).max(axis=1)
 misses=dist(skin,p)
 return [lo,hi,len(q.vertices),len(p.vertices),len(p.simplices),round(max(misses),5),sum(misses>.0001),round(dist(hull,q).max(),3),round(p.volume/q.volume-1,4),round(hull[:,1].min(),4)]
if __name__=='__main__':
 samples=[(16,i) for i in (120,114,108,98,90,83,78,71.1)]+[(120-i,120)for i in (6,10,15,24)]+[(89,96),(83,91),(73,83)]
 for n,knots in [(18,[31,53,88,104,115]),(16,[26,46,64,89,105,116]),(20,[40,88,106,116]),(18,[27,43,89,106,116])]:
  arr=np.array([measure(*x,knots,n)for x in samples]);print(n,knots,arr.max(axis=0))
  print(arr[0],arr[8])
