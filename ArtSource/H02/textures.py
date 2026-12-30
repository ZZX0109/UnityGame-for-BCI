"""Bake linear CC0 UDIM data into a four-zone atlas for the H02 skinned mesh. Blender 5.2."""
from pathlib import Path
import bpy,sys,numpy as np,struct,zlib
here=Path(__file__).resolve().parent
src=Path(sys.argv[sys.argv.index('--')+1]).resolve()/'textures/4K'
out=here.parents[1]/'Assets/LL01H02/Textures'
out.mkdir(exist_ok=True,parents=True)
def load(name,cell,size):
    im=bpy.data.images.load(str(src/f'{name}.{cell}.exr'))
    im.colorspace_settings.name='Non-Color'
    im.scale(size,size)
    buf=np.empty(size*size*4,np.float32)
    im.pixels.foreach_get(buf)
    bpy.data.images.remove(im)
    return buf.reshape(size,size,4)[:,:,:3].copy()
def write(name,arr,color=False):
    x=np.clip(arr,0,1)
    if color:x=np.where(x<=.0031308,12.92*x,1.055*x**(1/2.4)-.055)
    x=(x[::-1]*255+.5).astype(np.uint8)
    def chunk(t,v):return struct.pack('>I',len(v))+t+v+struct.pack('>I',zlib.crc32(t+v))
    payload=b''.join(b'\0'+r.tobytes()for r in x)
    b=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',x.shape[1],x.shape[0],8,2 if x.ndim==3 else 0,0,0,0))
    (out/(name+'.png')).write_bytes(b+chunk(b'IDAT',zlib.compress(payload,5))+chunk(b'IEND',b''))
def tile(name):
    return np.vstack([np.hstack([load(name,k,1024) for k in row]) for row in [(1001,1002),(1003,1004)]])
base=tile('Light_Skin_Color')
rough=tile('Skin_Roughness')[:,:,0]
h=tile('Skin_Height')[:,:,0]
smooth=sum(np.roll(h,shift,axis) for shift in (-3,3) for axis in (0,1))*.25
# Local cavity approximation from the scan relief, no directional light in albedo.
occlusion=np.clip(1-2.9*np.maximum(0,smooth-h),.52,1)
for i,sex in enumerate(['Female','Male']):
    rng=np.random.default_rng(31090+i)
    detail=rng.standard_normal(h.shape,dtype=np.float32)
    dh,dw=np.gradient(h+.002*detail)
    normal=np.stack([-dw*2.4,-dh*2.4,np.ones_like(h)],axis=2)
    normal/=np.linalg.norm(normal,axis=2)[:,:,None]
    tint=np.array([.835,.797,.748] if i==0 else [.575,.475,.402],np.float32)
    write(sex+'Skin_BaseColor',base*tint*(1+.009*detail[:,:,None]),True)
    write(sex+'Skin_Normal',normal*.5+.5)
    write(sex+'Skin_Roughness',np.clip(rough+.089+i*.027+detail*.008,.31,.74))
    write(sex+'Skin_AO',occlusion)
    yy,xx=np.mgrid[-1:1:512j,-1:1:512j]
    radius=np.hypot(xx,yy)
    theta=np.arctan2(yy,xx)
    rays=.66+.18*np.cos(theta*119+np.sin(radius*22)*.9)+.15*np.sin(theta*151-radius*18)+.13*np.cos(theta*181+np.sin(radius*36))
    iris=np.array([.132,.071,.033] if not i else [.069,.036,.018])[None,None,:]*rays[:,:,None]
    iris*=np.clip((1-radius)*8,.1,1)[:,:,None]
    iris[radius<.386]=(.004,.002,.0015)
    write(sex+'Iris_BaseColor',iris,True)
    # Each quarter maps a card root to its tapered tip. Opaque fibre detail is
    # shared across LODs, keeping the card stack free of alpha sorting.
    y,x=np.mgrid[0:1:512j,0:1:1024j]
    bands=np.array([.63,.91,1.10,1.36])[np.minimum((x*4).astype(int),3)]
    u=x+.0013*np.sin(7*y+60*x)+.0012*np.sin(y*14+x*22)
    fibre=.17*np.sin(1100*u)+.18*np.sin(1960*u)+.14*np.cos(2770*u)+.1*np.sin(3711*u)
    brightness=(1+fibre)*bands*(.65+.51*np.sqrt(y))
    tone=np.array([.048,.021,.011] if not i else [.022,.012,.008])
    write(sex+'Hair_BaseColor',brightness[:,:,None]*tone,True)
    write(sex+'Hair_Normal',np.stack((.5+.17*np.sin(u*1740),.5+.038*np.cos(12*y),.975+fibre*.024),2))
    write(sex+'Hair_Roughness',.60+.1*fibre)
# Common breathable knit for each garment. Tangent normal wrap matches periodic UVs.
y,x=np.mgrid[0:1:1024j,0:1:1024j]
weave=np.cos(1700*x+.92*np.sin(1310*y))*.58+.35*np.sin(1310*y)*np.sin(850*x)
for name,clr in [('FemaleShirt',(.026,.245,.235)),('MaleShirt',(.03,.127,.241)),('Shorts',(.026,.041,.068))]:
    panel=np.broadcast_to(clr,(1024,1024,3)).copy()
    if name!='Shorts':
        line=np.abs(x-.5)-(.083+.125*(.915-y)/.20)
        panel[line>0]*=.66
        panel[(line>.003)&(line<.0055)]*=2.1
        panel[(line>.009)&(line<.010)]*=1.66
        # Original three-stroke motion insignia.
        for k in range(3):
            dx=x-.569-.007*k
            dy=y-.803-.0035*k
            panel[(abs(dx-dy*.27)<.002)&(abs(dy)<.0045+k*.002)]=[.56,.91,.82]
        panel[(y<.56)]*=.72
    else:
        panel[(abs(x-.5)>.143)]*=.74
        panel[(abs(abs(x-.5)-.145)<.0017)]=[.25,.57,.58]
        panel[y>.5]*=.72
    write(name+'_BaseColor',(1+weave[:,:,None]*.155)*panel,True)
    write(name+'_Normal',np.stack((.5+.065*np.sin(1700*x+.92*np.sin(1310*y)),.5+.075*np.cos(1310*y),.992+weave*.003),axis=2))
    write(name+'_Roughness',.74+weave*.08)
print('H02 texture bake complete')
