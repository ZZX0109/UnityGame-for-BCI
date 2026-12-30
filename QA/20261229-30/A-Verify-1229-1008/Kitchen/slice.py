from probe import *
import inspect
def calc(lo,hi,n,k,exponent=1):
 z=np.linspace(lo,hi,int(np.ceil((hi-lo)/2))+1)
 skin=ring(z).reshape(-1,3)
 if k==0:
  knots=np.array([lo]+[x for x in [37,58,90,104,113,118] if lo+.5<x<hi-.5]+[hi])
 else:
  knots=np.linspace(0,1,k)**exponent
  knots=z[np.unique(np.round((1-knots)*(len(z)-1)).astype(int))]
 hull=cage(skin,knots,n)
 q=ConvexHull(skin);p=ConvexHull(hull)
 def dist(pts,body):return (pts@body.equations[:,:3].T+body.equations[:,3]).max(axis=1)
 misses=dist(skin,p)
 return [lo,hi,len(p.simplices),max(misses),sum(misses>.0001),dist(hull,q).max(),p.volume/q.volume-1,skin[:,1].min()-hull[:,1].min()]
if __name__=='__main__':
 src=inspect.getsource(cage).replace("h+=.025","h+=.04")
 cases=[(105,120),(103.5,113.5),(92,105)]+[(x,120)for x in np.arange(96,114,.73)]+[(x,x+width)for width in (6,13.9,19,24)for x in np.arange(71,114-width,2.33)]
 for n,k,e in [(20,6,1.45),(18,7,1.45),(16,8,1.45)]:
  if k:exec(src.replace("h+=.04","""h+=.04
 floor=min(44,.04-skin[:,1].min())
 j=n//2
 h[:,j]=np.minimum(h[:,j],floor)
 for point,idx,w in zip(skin,i,t[:,0]):
  d=-point[1]-((1-w)*h[idx-1,j]+w*h[idx,j])
  if d<=0:continue
  if w<1:h[idx-1,j]=min(floor,h[idx-1,j]+d/(1-w))
  if w>0:h[idx,j]=min(floor,h[idx,j]+d/w)""").replace("clip(-44,None)","clip(-floor,None)"))
  else:exec(src)
  a=np.array([calc(lo,hi,n,k,e if hi==120 else 1)for lo,hi in cases])
  print(n,k,e,len(cases),a[:,4].sum(),np.round(a.max(axis=0)[2:],5),np.round(a[:3,5],4),np.round(a[:3,7],4))

