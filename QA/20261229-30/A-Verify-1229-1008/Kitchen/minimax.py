from optimize import *
import inspect
import re
source=inspect.getsource(loft)
source=source.replace('def loft','def best').replace('R,C,V=zip(*A)','''# constrain every knot vertex to the convex support planes of the exact visible hull
 # optimise for the typical uncut and shortened configurations
 for r in range(len(knots)):
  # Constrain against the convex body, with extra emphasis on cut surface
  p=ring(np.linspace(16,max(knots[r],17),61)).reshape(-1,3)
  orig=ConvexHull(p)
  dirs=orig.equations[::4,:3]
  bounds=-orig.equations[::4,3]
  # Support Y/Z and flat end caps at the sample limits.
  for j in range(n):
   vec=normals[j];ort=vec[::-1]*[-1,1]
   a=(vec-ort*c/s)
   b=ort/s
   x2=normals[(j+1)%n]
   select=((dirs[:,:2]@a)>=-1e-6)&((dirs[:,:2]@b)>=-1e-6)
   for d0,o in zip(dirs[select,:],bounds[select]):
    add({r*n+j:a@d0[:2],r*n+(j+1)%n:b@d0[:2],h.size:-1},o-knots[r]*d0[2])
 R,C,V=zip(*A)''').replace('len(B),h.size','len(B),h.size+1').replace('linprog(np.ones(h.size)','linprog(np.r_[np.ones(h.size),1000.]').replace('in h.flatten()])','in h.flatten()]+[(0,None)])').replace('sol.x.reshape','sol.x[:-1].reshape')
exec(source)
samples=[(16,i)for i in (120,114,108,98,90,83,78,71.1)]+[(120-i,120)for i in (6,10,15,24)]+[(89,96),(83,91),(73,83)]
configs=[(16,[16,28,45,80,96,108,116,120]),(16,[16,37,58,90,104,113,118,120]),(18,[16,29,54,93,109,117,120]),(18,[16,36,60,96,110,117,120]),(20,[16,45,90,108,116,120])]
if __name__=='__main__':
 for n,k in configs:
  knots=np.array(k);v=best(knots,n)
  arr=np.array([measure2(*x,knots,v)for x in samples])
  print(n,k,np.round(arr.max(axis=0)[3:9],4),np.round(arr[0,7:9],4))
