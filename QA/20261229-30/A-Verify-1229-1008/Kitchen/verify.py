from fit import *
def trial(k,n=16):
 cases=[(16,x)for x in np.arange(71.1,114.1,.59)]+[(16,120)]+[(x,120)for x in np.arange(96,114,.73)]+[(x,x+width)for width in (6,13.9,19,24)for x in np.arange(71,114-width,2.33)]
 a=np.array([measure(lo,hi,k,n)for lo,hi in cases]);print(k,a.shape[0],a[:,5].max(),a[:,6].sum(),'maxOffset',np.round(a[np.argmax(a[:,7])],4),'vol',a[:,8].max())
if __name__=='__main__':
 for k in [[37,58,90,104,113,118],[32,50,87,103,113,118],[32,50,96,106,114,118],[34,52,85,99,111,118]]:trial(k)
