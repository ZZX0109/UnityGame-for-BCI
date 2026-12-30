from probe import *
import inspect
from half import skin
src=inspect.getsource(cage)
src=src.replace("h+=pad","""h+=pad
 for j in range(n):
  # suppress redundant support lines near ground to avoid protruding points
  pass""").replace("h+=.025","""h+=.04
 j=n//2
 h[:,j]=np.minimum(h[:,j],44)
 bottom=h[:,j]
 a=t[:,0]
 for step in range(2):
  e=-(skin[:,1]+(1-a)*bottom[i-1]+a*bottom[i])
  for k,w in [(i,a),(i-1,1-a)]:
   np.maximum.at(bottom,k,np.minimum(44,bottom[k]+np.maximum(0,e)/np.maximum(w,.0001)))
 h[:,j]=bottom
 # Flat section may already be in the floor interval.
 cos=np.cos(2*np.pi/n)
 for a in range(8):
  err=2*cos*h-np.roll(h,1,axis=1)-np.roll(h,-1,axis=1)
  if err.max()<=0:break
  growth=np.maximum(0,err+.003)/2
  g=(np.roll(growth,1,axis=1)+np.roll(growth,-1,axis=1))
  g[:,n//2+2]+=growth[:,n//2+1]
  g[:,n//2-2]+=growth[:,n//2-1]
  g[:,n//2]=0
  h+=g""")
exec(src)
import probe
probe.cage=cage
samples=[(16,i)for i in (120,114,108,98,90,83,78,71.1)]+[(120-i,120)for i in (6,10,15,24)]+[(89,96),(83,91),(73,83)]
if __name__=='__main__':
 for n,k in [(16,[28,45,80,96,108,116]),(16,[37,58,90,104,113,118]),(16,[33,57,90,104,112,117]),(18,[29,54,93,109,117]),(18,[36,60,96,110,117]),(20,[45,90,108,116])]:
  arr=np.array([measure(*x,k,n)for x in samples])
  print(n,k,np.round(arr.max(axis=0)[3:9],4),np.round(arr[0,7:9],4))
