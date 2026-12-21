"""Blender authoring, in mm, of the Elena-fit visual reference. No device measurements.
Run blender -b --factory-startup --python-exit-code 1 -P Tools/Glove/fabric.py -- Library/Wearable
To rebake edits run with -- Library/Wearable export after opening the authoring .blend.
"""
import bpy, sys, struct, math, json
from pathlib import Path
from collections import defaultdict
from mathutils import Vector as V
from mathutils.bvhtree import BVHTree
from math import pi, sin, cos, sqrt

args=sys.argv[sys.argv.index('--')+1:]
out=Path(args[0]).resolve()
P=dict(lengthScale=1.,palmWidth=84.,fingerWidth=[16.,17.,18.,16.,14.],railHeight=10.5,
       distalTaper=.14,tipSetback=3.,openingWidth=88.,openingLength=64.,bandWidth=29.,cuffWidth=51.,
       hoseDiameter=8.,cloth=.075,orangeLength=42.,orangeWidth=8.2)
if (out/'fit.json').exists(): P.update(json.loads((out/'fit.json').read_text()))
X,Y,Z=V((1,0,0)),V((0,1,0)),V((0,0,1))
black=(21,23,30)
pad=(32,33,40)
edge=(48,49,57)
white=(219,225,233)
apron=(227,229,234)
amber=(255,125,9)
socket=(158,157,149)
hose=(210,205,191)

def load():
    global pt,bones,skin,faces,tree,norm
    with open(out/'right.fit','rb') as f:
        def read(fmt): return struct.unpack('<'+fmt,f.read(struct.calcsize('<'+fmt)))
        bones=[V(read('3f')) for _ in range(69)]
        pt=[];skin=[]
        for _ in range(read('i')[0]):
            pt.append(V(read('3f')))
            skin.append([(j,v) for j,v in zip(read('4B'),read('4f')) if v])
        faces=[read('3i')[::-1] for _ in range(read('i')[0]//3)]
    tree=BVHTree.FromPolygons(pt,faces,all_triangles=True)
    # Average coincident split normals before lifting the fabric off the fitting surface.
    normals=defaultdict(lambda:V((0,0,0)))
    def key(p):return tuple(round(x,3) for x in p)
    for ids in faces:
        a,b,c=[pt[i] for i in ids]
        n=(b-a).cross(c-a)
        for i in ids:normals[key(pt[i])]+=n
    norm=[normals[key(p)].normalized() for p in pt]
def smooth(t):
    t=max(0,min(t,1));return t*t*(3-2*t)
def curve(points,t):
    q=max(0,min(1,t))*(len(points)-1);i=min(int(q),len(points)-2);r=q-i
    a,b,c,d=[points[max(0,min(len(points)-1,i+k))] for k in (-1,0,1,2)]
    return .5*(2*b+(c-a)*r+(2*a-5*b+4*c-d)*r*r+(3*(b-c)+d-a)*r**3)
def fit(p):
    if p.y<10:return [(2,1.)]
    hit,n,idx,dist=tree.find_nearest(p)
    a,b,c=[pt[i] for i in faces[idx]]
    w=[(b-hit).cross(c-hit).length,(c-hit).cross(a-hit).length,(a-hit).cross(b-hit).length]
    mixes=defaultdict(float)
    for i,fac in zip(faces[idx],w):
        for j,v in skin[i]:mixes[j]+=fac*v
    return sorted(mixes.items(),key=lambda pair:-pair[1])[:4]
def make(name,verts,tris,weights,color,zone=0):
    m=bpy.data.meshes.new(name);m.from_pydata(verts,[],tris);m.update()
    obj=bpy.data.objects.new(name,m);bpy.context.collection.objects.link(obj)
    obj['swatch']=list(color);obj['digit']=zone
    groups={}
    for i,values in enumerate(weights):
        total=sum(v for _,v in values)
        for j,v in values:
            if j not in groups:groups[j]=obj.vertex_groups.new(name='Elena_%02d'%j)
            if v>0:groups[j].add([i],v/total,'REPLACE')
    matname='%02x%02x%02x'%color
    mat=bpy.data.materials.get(matname) or bpy.data.materials.new(matname)
    mat.diffuse_color=[(v/255)**2.2 for v in color]+[1.]
    mat.roughness=.86 if color[0]<60 else .38
    m.materials.append(mat)
    for f in m.polygons:f.use_smooth=True

def loft(name,N,M,section,color,zone=0,loop=False):
    verts=[];weights=[];faces=[]
    for j in range(N+1):
        centre,point,anchor=section(j/N)
        for k in range(M):
            p=point(2*pi*k/M)
            verts.append(p)
            weights.append(fit(anchor(p) if callable(anchor) else anchor))
    for j in range(N):
        for k in range(M):
            a=j*M+k;b=j*M+(k+1)%M
            faces.append((a,b,b+M,a+M))
    if not loop:faces.extend([tuple(reversed(range(M))),tuple(range(M*N,M*(N+1)))])
    # Orient the entire sweep, including caps.
    vol=sum(verts[f[0]].dot(verts[f[k]].cross(verts[f[k+1]])) for f in faces for k in range(1,len(f)-1))
    if vol<0:faces=[f[::-1] for f in faces]
    make(name,verts,faces,weights,color,zone)
def power(x,p=.62):return math.copysign(abs(x)**p,x)
def tube(name,path,r,color,N=36,up=Z,loop=False):
    def section(t):
        c=path(t);u=(path(min(1,t+.0005))-path(max(0,t-.0005))).normalized()
        x=u.cross(up).normalized();y=u.cross(x)
        return c,lambda f:c+r*(x*cos(f)+y*sin(f)),c
    loft(name,N,10,section,color,loop=loop)
def cloth():
    # Clip the original surface to the pattern. Retain EXACT weights at each knuckle.
    # A continuous cutout runs below the distal palm. The thumb remains independent.
    def field(p):
        xx=(p.x-5)/(P['openingWidth']/2);yy=(p.y-83+max(0,p.x)*.23)/(P['openingLength']/2)
        return max((abs(xx)**3+abs(yy)**3-1)*12,p.z+9)
    def offset(i):
        p=pt[i]
        amount=P['cloth']+.45*smooth((93-p.y)/28)+.76*smooth((p.z+9)/10)*smooth((125-p.y)/54)
        return p+norm[i]*amount
    coords=[offset(i) for i in range(len(pt))]
    fieldval=[field(p) for p in pt]
    for side in [False,True]:
        verts=[];weights=[];tris=[];old={}
        def idx(i):
            if i not in old:
                old[i]=len(verts);verts.append(coords[i]);weights.append(skin[i])
            return old[i]
        for face in faces:
            ctr=sum((pt[i] for i in face),V())/3
            if (ctr.y>86 and (ctr.z<0 or ctr.x<-40))!=side:continue
            ring=[]
            for j,i in enumerate(face):
                a=face[j-1]
                if (fieldval[a]<0)!=(fieldval[i]<0):
                    key=(min(i,a),max(i,a))
                    if key not in old:
                        p=coords[a].lerp(coords[i],fieldval[a]/(fieldval[a]-fieldval[i]))
                        old[key]=len(verts);verts.append(p);weights.append(fit(p))
                    ring.append(old[key])
                if fieldval[i]>=0:ring.append(idx(i))
            if len(ring)>2:tris.append(tuple(ring))
        make('02 Grip pads' if side else '01 Stretch knit',verts,tris,weights,pad if side else black)
    # The full opening border follows a clipped contour (no bridging between fingers).
    rim=[];ww=[];ff=[]
    for face in faces:
        seg=[]
        for j,i in enumerate(face):
            a=face[j-1]
            if (fieldval[a]<0)!=(fieldval[i]<0):
                seg.append(coords[a].lerp(coords[i],fieldval[a]/(fieldval[a]-fieldval[i])))
        if len(seg)!=2:continue
        a,b=seg;u=(b-a).normalized();n=tree.find_nearest((a+b)*.5)[1]
        x=u.cross(n).normalized();y=u.cross(x);k=len(rim)
        for p in seg:
            for j in range(6):
                f=j*pi/3;rim.append(p+.36*(cos(f)*x+sin(f)*y));ww.append(fit(p))
        for j in range(6):
            q=k+(j+1)%6;ff.append((k+j,q,q+6,k+j+6))
    make('03 Cut edge piping',rim,ff,ww,edge)
def hardware():
    # Variable-section woven cuff and overlapping closure.
    def cuff(t,offset=0):
        y=P.get('cuffDistalY',9)-P['cuffWidth']*(1-t)
        f=smooth((y+21)/30)
        return V((-2+3*f,y,-2+2*f)),35+6*f+offset,29+offset
    def band(t):
        c,a,b=cuff(t)
        d=1.75*min(1,t*11,(1-t)*11)
        return c,lambda u:c+X*(a+d)*cos(u)+Z*(b+d)*sin(u),c
    loft('10 Padded cuff',12,56,band,black)
    def cuffline(t,a,r):
        c,w,h=cuff(t,r);return c+X*w*cos(a)+Z*h*sin(a)
    for i,t in enumerate([.08,.92]):
        tube('11 Binding %d'%i,lambda u:cuffline(t,2*pi*u,1.8),.92,edge,64,Y,True)
    def tab(t):
        a=-1.8+3.0*t
        c=cuffline(.5,a,3)
        return c,lambda u:cuffline(.5+.32*power(cos(u))*min(1,.25+(1-t)*9),a,3+2*power(sin(u))),c
    loft('12 Cuff closure',32,16,tab,(29,29,36))
    # Broad palm sling, conformed to soft tissue across the entire width.
    def sling(t):
        a=-.02-pi*t
        def at(v,r):
            y=35+v*P['bandWidth']*.5+5*sin(pi*t)
            u=V((cos(a),0,sin(a)))
            start=V((1,y,-6))
            hit=tree.ray_cast(start,u,90)[0]
            return (hit or start+u*40)+u*r
        c=at(0,2.15)
        return c,lambda f:at(power(cos(f),.45),2.15+1.65*power(sin(f),.55)),lambda p:p
    loft('13 Cross palm strap',42,22,sling,(28,29,37))
    for i,a in enumerate([0,pi]):
        tube('14 Palm welt %d'%i,lambda t:sling(t)[1](a),1.02,edge,54,Y)
    # One continuous white arched cover and a separate, oblique thumb return.
    def dome(x,y):
        return 28.3-.101*y-6.5*((x-5)/45)**2+1.6*sin(.036*y)+.06*x
    def cover(t):
        y=7+78*t
        r=P['palmWidth']*.5*(.85+.15*sin(2*t))*(.84+.16*smooth(min(t,1-t)*10))
        def front(x):return y+max(0,t-.5)*2*(8-13*((x-3)/46)**2-.14*x)
        def pt(f):
            x=3+r*power(cos(f),.64);v=front(x)
            return V((x,v,dome(x,v)+5.1*power(sin(f),.54)*(.19+.81*smooth(min(1-t,t)*12))))
        return V((3,y,dome(3,y))),pt,lambda p:p-Z*4
    loft('20 Dorsal housing',25,48,cover,apron)
    def rail(name,path,width,height,color,normal=Z,zone=0,steps=42,cap=.076,anchor=None):
        def section(t):
            pos=path(t)
            axis=(path(min(1,t+.001))-path(max(0,t-.001))).normalized()
            up=normal(t) if callable(normal) else normal
            x=axis.cross(up).normalized();z=x.cross(axis).normalized()
            b=min(1,min(t,1-t)/cap)
            r=sqrt(max(.002,1-(1-b)**2))
            # Narrow the distal rail towards the nail to clear the lateral pinch surface.
            span=width*(1-P['distalTaper']*smooth((t-.60)/.25)) if zone else width
            return pos,lambda f:pos+r*(x*span*.5*power(cos(f),.86)+z*height*.5*power(sin(f),.84)),anchor(t) if anchor else pos-z*height*.42
        loft(name,steps,16,section,color,zone)
    thumb=[(-24,9,22),(-31,23,21),(-43,39,15),(-47,53,8),(-53,64,2)]
    def path(arr):return lambda t:curve([V(p) for p in arr],t)
    normal=lambda t:V((-.35-.6*t,0,1-.5*t)).normalized()
    rail('21 Thumb housing',path(thumb),30,12,apron,normal,cap=.22)
    for j,x in enumerate([-23,-4,15,33]):
        def line(t):
            xx=x+(t-.5)*(j-1.5)*3
            y=48+6*sin(j*pi/3)-4*(j==3)+(t-.5)*P['orangeLength']
            return V((xx,y,dome(xx,y)+5))
        rail('22 Inlay %d'%j,line,P['orangeWidth'],3.5,amber,steps=22,cap=.46)
    rail('23 Thumb inlay',lambda t:path(thumb)(.22+.59*t)+normal(.22+.59*t)*5.8,7.6,3.4,amber,normal,steps=24,cap=.41)
    # Catenary-like free tail in wrist space, not connected to a simulated pump.
    pipe=path([(1,15,28),(1,1,34),(-2,-22,38),(-8,-48,39),(-17,-77,38),(-26,-109,38),(-39,-144,32)])
    if 'hoseOutlet' in P:
        base=pipe
        shift=V(P['hoseOutlet'])-base(0)
        pipe=lambda t:base(t)+shift
    tube('30 Supply line',pipe,P['hoseDiameter']*.5,hose,42)
    rail('31 Strain relief',lambda t:pipe(.01+t*.135),11,10,socket,steps=12)
    # Individual soft rails. The thumb twists onto the radial side of the hand.
    profiles=[
      [(-47,48,8),(-55,62,1),(-61,76,-8),(-68,94,-17),(-73.5,107,-26),(-74,122,-34)],
      [(-21,73,14),(-23,100,10),(-22,124,8),(-21,153,6),(-22,180,7),(-21,206,8)],
      [(-2,74,20),(0,101,19),(2,127,16),(4,155,12),(5,184,12),(6,216,12)],
      [(18,73,21),(22,97,20),(29,121,18),(33,148,15),(38,174,12),(40,201,9)],
      [(35,66,17),(41,84,17),(48,104,15),(55,124,14),(60,140,15),(65,161,14)]]
    for d,profile in enumerate(profiles):
        up=(lambda t:V((-.56-.56*t,.05,.8-.56*t)).normalized()) if not d else Z
        curvepath=path(profile)
        distance=sum((V(a)-V(b)).length for a,b in zip(profile,profile[1:]))
        height=P['railHeights'][d] if 'railHeights' in P else P['railHeight']
        def centre(t):
            q=curvepath(t*(P['lengthScale']-P['tipSetback']/distance))
            v=up(t) if callable(up) else up
            return q+v*(height-10.5)*.5
        rail('40 Flex '+str(d),centre,P['fingerWidth'][d],height,white,up,d+1,steps=38,cap=.093)
def export():
    # Read edited Blender objects back, including their vertex groups.
    packed=[];tri=[]
    for obj in bpy.context.scene.objects:
        if obj.type!='MESH' or 'swatch' not in obj:continue
        start=len(packed);m=obj.data
        for v in m.vertices:
            p=obj.matrix_world@v.co
            ids=sorted([(int(obj.vertex_groups[g.group].name[6:]),g.weight) for g in v.groups if g.weight>0],key=lambda pair:-pair[1])[:4]
            total=sum(v for _,v in ids)
            if not total:raise ValueError('unweighted vertex '+obj.name)
            ids+=[(0,0)]*(4-len(ids))
            packed.append(struct.pack('<3f4B2f4B4f',*p,*obj['swatch'],obj['digit']*32,p.x+.24*p.z,p.y+.4*p.z,*[i for i,_ in ids],*[w/total for _,w in ids]))
        for t in m.loop_triangles:tri.extend(i+start for i in t.vertices)
    assert 0<len(packed)<65535
    with open(out/'shell.bin','wb') as f:
        f.write(struct.pack('<ii',30001,len(packed)));f.writelines(packed)
        f.write(struct.pack('<i',len(tri)));f.write(struct.pack('<%di'%len(tri),*tri))
    print('SHELL',len(packed),len(tri)//3)
if len(args)==1:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    load();cloth();hardware()
    scene=bpy.context.scene
    scene.unit_settings.system='METRIC';scene.unit_settings.scale_length=.001;scene.unit_settings.length_unit='MILLIMETERS'
    scene['dimensions_are_estimates']=True
    candidate=(out/'calibration.json').exists()
    if candidate:
        scene['profile_kind']=json.loads((out/'calibration.json').read_text(encoding='utf-8'))['dimensions']['kind']
    for k,v in P.items():scene[k]=[float(x) for x in v] if isinstance(v,list) else v
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type=='VIEW_3D':
                space=area.spaces.active
                space.region_3d.view_distance=420
                space.region_3d.view_location=(0,40,0)
                space.region_3d.view_rotation=(1,0,0,0)
                space.clip_end=3000
                space.shading.color_type='MATERIAL'
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(out/('CandidateFit.blend' if candidate else 'ReferenceFit.blend')))
    (out/'parameters.json').write_text(json.dumps(P,indent=2))
export()
