import sys
def trace(run):
 return [[float(i) for i in line.split()[2:]] for line in open('trayTiming'+run+'.log',encoding='utf8',errors='replace') if line.startswith('WRIST ')]
a,b=map(trace,sys.argv[1:3])
print(len(a),len(b))
for lo,hi in ((0,3),(3,7),(7,17),(17,21),(21,25),(25,37)):
 x=[(t,k,p[k],q[k]) for t,(p,q) in enumerate(zip(a,b)) for k in range(lo,hi) if p[k]!=q[k]]
 print(lo,len(x),x[:1],max(x,key=lambda d:abs(d[2]-d[3]),default=None))

