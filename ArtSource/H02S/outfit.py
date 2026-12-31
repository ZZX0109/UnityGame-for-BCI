"""H02S fitted sportswear for Vitruvian v.c252d1fc (CC0).
Original garment cuts, stitched finishing, textile shader and equipment.
Requires Blender's bpy, bmesh and NumPy. No textures or external outfits.
Axes in metres, frontal view along +Y. Static A pose only.
"""
import bpy, bmesh, numpy as np
from mathutils import Vector
from math import pi, sin, cos, exp, sqrt


def ramp(u):
    u=np.clip(u,0.,1.)
    return u*u*(3-2*u)


def bell(a,c,w):
    return np.exp(-((a-c)/w)**2)


def fabric(name,colour,rough=.62):
    mat=bpy.data.materials.new(name)
    mat.diffuse_color=(*colour,1)
    mat.use_nodes=True
    nodes=mat.node_tree.nodes
    wire=mat.node_tree.links.new
    bs=nodes.get('Principled BSDF')
    bs.inputs['Base Color'].default_value=(*colour,1)
    bs.inputs['Roughness'].default_value=rough
    bs.inputs['Sheen Weight'].default_value=.064
    bs.inputs['Specular IOR Level'].default_value=.29
    coords=nodes.new('ShaderNodeTexCoord')
    coords.location=(-1000,135)
    grain=nodes.new('ShaderNodeTexNoise')
    grain.location=(-775,120)
    grain.inputs["Scale"].default_value=1370
    grain.inputs["Detail"].default_value=1.8
    wire(coords.outputs["Object"],grain.inputs["Vector"])
    weave=nodes.new('ShaderNodeTexWave')
    weave.location=(-775,-220)
    weave.wave_type='BANDS'
    weave.bands_direction='DIAGONAL'
    weave.inputs['Scale'].default_value=420
    weave.inputs['Distortion'].default_value=.42
    wire(coords.outputs["Object"],weave.inputs["Vector"])
    product=nodes.new('ShaderNodeMath')
    product.location=(-480,-100)
    product.operation='MULTIPLY'
    wire(grain.outputs["Fac"],product.inputs[0])
    wire(weave.outputs['Fac'],product.inputs[1])
    bump=nodes.new('ShaderNodeBump')
    bump.location=(-270,-45)
    bump.inputs['Distance'].default_value=.00019
    bump.inputs['Strength'].default_value=.38
    wire(product.outputs[0],bump.inputs['Height'])
    wire(bump.outputs[0],bs.inputs['Normal'])
    return mat


def mesh(name,P,F,materials):
    m=bpy.data.meshes.new(name)
    m.from_pydata(P,[],F)
    m.update()
    for mat in materials:m.materials.append(mat)
    o=bpy.data.objects.new(name,m)
    bpy.context.scene.collection.objects.link(o)
    return o


def finish(obj,level=2):
    for f in obj.data.polygons:f.use_smooth=True
    sub=obj.modifiers.new("Pattern fairing","SUBSURF")
    sub.levels=sub.render_levels=level
    sub.boundary_smooth="PRESERVE_CORNERS"
    solid=obj.modifiers.new("Knitted shell","SOLIDIFY")
    solid.thickness=.0013
    solid.offset=-.3
    solid.use_rim=True
    solid.material_offset_rim=1


def pattern(polys,mats,base,verts,field):
    """Clip garment endpoints continuously in the reference coordinate system."""
    ids={}; V=[]; R=[]; F=[]
    def vert(a,b=-1):
        k=(a,b) if b<0 or a<b else (b,a)
        if k not in ids:
            t=0. if b<0 else field[a]/(field[a]-field[b])
            ids[k]=len(V)
            V.append(verts[a]+t*(verts[b]-verts[a]))
            R.append(base[a]+t*(base[b]-base[a]))
        return ids[k]
    for face in polys:
        if mats[face.index] not in (4,5):continue
        ring=list(face.vertices); cut=[]
        for a,b in zip(ring,ring[1:]+ring[:1]):
            if field[a]>=0:cut.append(vert(a))
            if (field[a]>=0)!=(field[b]>=0):cut.append(vert(a,b))
        if len(cut)>=3:F.append(cut)
    return np.array(V,dtype=float),np.array(R,dtype=float),F


def adjacency(P,F):
    e=np.array([(i,j)for f in F for i,j in zip(f,f[1:]+f[:1])])
    ii,jj=np.concatenate([e,e[:,::-1]]).T
    def mean(pts):
        return np.stack([np.bincount(ii,weights=pts[jj,k],minlength=len(P))
                         for k in range(3)],axis=1)/np.maximum(1,np.bincount(ii,minlength=len(P)))[:,None]
    return mean


def make(body,base,verts,mats,code):
    mode=code[0]
    woman=code[1]=='F'
    kit={
        'AF':((.047,.172,.168),(.026,.101,.105),(.022,.045,.054),(.35,.58,.52)),
        'AM':((.039,.084,.129),(.016,.038,.069),(.018,.029,.041),(.45,.55,.58)),
        'BF':((.31,.167,.144),(.23,.096,.089),(.062,.04,.049),(.74,.54,.45)),
        'BM':((.116,.158,.127),(.058,.094,.075),(.024,.041,.033),(.49,.54,.38)),
        'CF':((.57,.493,.374),(.42,.298,.208),(.105,.056,.038),(.78,.69,.53)),
        'CM':((.35,.39,.42),(.18,.24,.27),(.033,.043,.061),(.72,.77,.76))}
    colours=kit[code]
    yarn,contrast,trouser,tape=[fabric(code+" · "+tag,c) for tag,c in zip(
        ("Interlock","Side mesh","Stretch twill","Binding"),colours)]
    seam=fabric(code+" · Bonded thread",tuple(.42*a+.58*b for a,b in zip(colours[0],colours[1])))
    X,Y,Z=np.asarray(base).T
    A=abs(X)
    waist=1.078 if woman else 1.058
    hem=waist-.012
    edge={'A':.695,'B':.720,'C':.701}[mode]+(.014 if woman else 0)
    neck={'A':1.471,'B':1.457,'C':1.449}[mode]+.20*(Y-.042)
    neck-=bell(X,0,.078)*ramp((.053-Y)/.070)*(.006 if mode=='A' else .035)
    sleeve=np.maximum(.197-A,Z-A-{'A':1.018,'B':1.044,'C':1.119}[mode])
    if mode=='C':sleeve=np.minimum(.190-A,np.maximum(.133-A+.016*ramp((Z-1.29)/.089),1.274-Z-.36*(A-.15)))
    neck+=.033*ramp((A-.075)/.042)*ramp((1.521-Z)/.024)
    top=np.minimum.reduce((neck-Z,sleeve,Z-hem+.004*np.sin(19*X)))
    lower=np.minimum.reduce((waist+.036-Z,Z-edge-.012*bell(A,.18,.035),.226-A))
    P,R,F=pattern(body.data.polygons,mats,base,verts,top)
    x,y,z=R.T
    ax=abs(x)
    upper=mesh(code+' · Training jersey',P,F,[yarn,contrast,tape])
    mean=adjacency(P,F)
    norm=np.array([v.normal[:] for v in upper.data.vertices])
    for _ in range(6): norm=.54*norm+.46*mean(norm)
    norm/=np.maximum(np.linalg.norm(norm,axis=1),.01)[:,None]
    ease=.009+.01*bell(z,1.14,.107)+.011*bell(z,hem,.060)
    ease+=.004*bell(ax,.24,.055)-.004*bell(z,1.465,.053)
    ease+=.008*bell(ax,.257,.044)*ramp((y-.014)/.064)+.010*bell(z,1.457,.030)*bell(ax,0,.103)
    if mode=='B':ease+=.006*bell(ax,.227,.037)*bell(z,1.292,.069)
    if mode=='C':ease+=.009*bell(ax,.158,.054)*bell(z,1.395,.085)
    ease-=.007*bell(z,1.315,.059)*bell(ax,.176,.042)
    # Fit a woven envelope across the rib cage, floating over the sternum.
    for _ in range(7): P+=(mean(P)-P)*.32
    P+=norm*ease[:,None]
    face=np.flatnonzero((y<.008)&(ax<.167)&(z>1.079)&(z<1.425))
    source=P.copy()
    for i in face:
        weights=bell(z[face],z[i],.023)*bell(ax[face],.074,.036)
        if sum(weights)<.001:continue
        front=np.average(source[face,1],weights=weights)
        P[i,1]+=min(0,front-P[i,1]-.006)*bell(ax[i],0,.08)*bell(z[i],1.290,.117)
    for _ in range(9):P+=(mean(P)-P)*.29
    # Fit a continuous convex front yoke using the dressed body as a sizing block.
    heights=np.linspace(1.055,1.437,39)
    profile=[]
    for h in heights:
        pick=(abs(P[:,2]-h)<.025)&(abs(P[:,0])<.116)&(P[:,1]<.04)
        profile.append(np.percentile(P[pick,1],11) if np.any(pick) else np.nan)
    valid=np.isfinite(profile)
    profile=np.interp(heights,heights[valid],np.array(profile)[valid])
    for _ in range(9):profile[1:-1]=.25*(profile[:-2]+2*profile[1:-1]+profile[2:])
    fair=np.interp(P[:,2],heights,profile)-.008+.028*(P[:,0]/.125)**2
    blend=ramp((.029-y)/.046)*ramp((.170-ax)/.070)*ramp((1.442-z)/.068)*ramp((z-1.062)/.065)
    P[:,1]+=(fair-P[:,1])*blend
    for _ in range(8):
        smooth=mean(P)
        P[:,1]+=(smooth[:,1]-P[:,1])*.27*ramp((1.43-z)/.05)*ramp((z-hem)/.045)
    # Fold ridges emerge near the side seam and terminate toward centre front.
    fold=np.zeros(len(P))
    for k,(h,slope,rise) in enumerate(((1.096,.145,.0038),(1.141,-.17,.0031),
                          (1.176,.28,.0036),(1.215,.19,.0028),(1.236,-.31,.0026))):
        t=z-h+slope*(ax-.10)+.0035*np.sin(x*36+k)+.010*np.sin(y*21+k)
        fold+=rise*(bell(t,0,.009)-.67*bell(t,.011,.012))*bell(ax,.11,.079)
    fold+=.0025*bell(z,1.331,.05)*bell(ax,.154,.043)*np.sin(161*ax+126*z+38*y)
    P+=norm*fold[:,None]
    upper.data.vertices.foreach_set("co",P.astype("f").ravel())
    upper.data.update()
    if mode=="A":
        panel=ax-np.minimum(.059+.58*(1.469-z),.108+.034*bell(z,1.314,.060))
    elif mode=="B":
        panel=ax-.158+.031*bell(z,1.374,.069)
    else:
        panel=ax-.111-.010*np.sin(z*28)-.035*ramp((z-1.285)/.098)
    panel_shader(upper,yarn,contrast,panel)
    trim(upper,contrast,seam,mode,True,verts[(Z>1.489)&(Z<1.506)&(A<.073)])
    finish(upper)
    upper.data.materials.append(contrast)
    upper.modifiers[-1].material_offset=4
    bpy.context.view_layer.update()
    shell=upper.evaluated_get(bpy.context.evaluated_depsgraph_get())
    topstitch=stitch_path(shell.data,.00135)+stitch_path(shell.data,-.00135)
    needle=fabric(code+" · Lockstitch",tuple(.71*a+.29*b for a,b in zip(colours[0],colours[3])))
    thread(code+" · Flatlock double seam",topstitch,needle,.00036,0)
    if mode=="A":zipper(shell,code,contrast,needle)
    shorts=make_shorts(body,base,verts,mats,lower,waist,edge,code,[trouser,contrast,tape])
    group=body.vertex_groups.new(name='Kit · occluded skin')
    covered=(top>.012)|(lower>.021)|((A<.202)&(Z>1.012)&(Z<1.107))
    inner=covered.copy()
    for f in body.data.polygons:
        keys=list(f.vertices)
        if not covered[keys].all():inner[keys]=False
    group.add(np.flatnonzero(inner).tolist(),1.0,'REPLACE')
    mask=body.modifiers.new('Clothed interior','MASK')
    mask.vertex_group=group.name
    mask.invert_vertex_group=True
    return upper,shorts


def relax(Q,times):
    for _ in range(times):Q=.5*Q+.25*(np.roll(Q,1,axis=0)+np.roll(Q,-1,axis=0))
    return Q


def trim(obj,panel,stitch,mode,is_top,neck_pts=None):
    """Build manifold cuff and hem rolls with a separately coloured coverstitch."""
    bm=bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm,verts=list(bm.verts),dist=.000025)
    bm.normal_update()
    ring={}
    for e in bm.edges:
        if not e.is_boundary:continue
        v=e.link_loops[0].vert
        ring[v]=e.other_vert(v)
    obj.data.materials.append(stitch)
    while ring:
        start=next(iter(ring));v=start;loop=[]
        while v in ring:
            loop.append(v);v=ring.pop(v)
        if len(loop)<5 or v!=start:continue
        q=np.array([v.co[:] for v in loop])
        center=q.mean(axis=0)
        collar=is_top and abs(center[0])<.06 and center[2]>1.25
        sleeve=is_top and abs(center[0])>.065
        pts=relax(q,4 if is_top else 1)
        for v,co in zip(loop,pts):v.co=co
        bm.normal_update()
        n=relax(np.array([v.normal[:] for v in loop]),3)
        n/=np.maximum(np.linalg.norm(n,axis=1),.001)[:,None]
        direction=np.cross(np.roll(pts,-1,axis=0)-np.roll(pts,1,axis=0),n)
        direction/=np.maximum(np.linalg.norm(direction,axis=1),.001)[:,None]
        if collar:
            # Refer to the actual neck rather than projecting a planar disk.
            direction[:,2]=np.maximum(direction[:,2],.4)
            if mode=='A':
                direction=np.tile((0.,0.,1.),(len(n),1))
                n[:,2]=0
        amount=.033 if collar and mode=='A' else .009 if collar else .006 if sleeve else .006
        if not is_top and center[2]>1:amount=.003
        taper=np.zeros_like(pts)
        if collar and mode=='A':
            center=np.median(neck_pts,axis=0)
            center[:2]=(np.min(neck_pts[:,:2],axis=0)+np.max(neck_pts[:,:2],axis=0))*.5
            vec=pts[:,:2]-center[:2]
            radii=np.linalg.norm(vec,axis=1)
            unit=vec/radii[:,None]
            rx=np.percentile(abs(neck_pts[:,0]),94)+.0055
            ry=(np.max(neck_pts[:,1])-np.min(neck_pts[:,1]))*.5+.005
            target=1./np.sqrt((unit[:,0]/rx)**2+(unit[:,1]/ry)**2)
            target+=.0009*np.sin(39*pts[:,0]+1.7)*np.cos(72*pts[:,1])
            taper[:,:2]=unit*(target-radii)[:,None]
            taper[:,2]=-.004-.003*np.exp(-(pts[:,0]/.023)**2)+.0014*np.cos(58*pts[:,0])
        prev=loop
        for t,d,mid in ((.0,.00065,1),(.08,.00115,1),(.17,.0012,3),(.24,.00112,1),
                        (.39,.00118,3),(.48,.00108,1),(.90,.0011,1),(1.,.00065,1),(1.01,-.00025,1)):
            row=[bm.verts.new(co) for co in pts+direction*(amount*t)+n*d+taper*t]
            for i in range(len(loop)):
                f=bm.faces.new([prev[i],prev[i-1],row[i-1],row[i]])
                f.material_index=mid
            prev=row
    bm.normal_update()
    bm.to_mesh(obj.data);bm.free()
    obj.data.update()


def make_shorts(body,base,verts,mats,field,waist,edge,code,materials):
    """Custom quad loft with common centre rise and continuous saddle gusset."""
    mode=code[0]
    z=base[:,2]
    us=abs(base[:,0])<.214
    n,m=48,18
    rise=.823
    length=np.linspace(edge,rise,19).tolist()+np.linspace(rise,waist+.018,37).tolist()[1:]
    coords=[]; faces=[];ids=[]
    refs=np.arange(.685,1.155,.009)
    envelope=[]
    for h in refs:
        pick=verts[(abs(z-h)<.018)&us]
        envelope.append([np.max(abs(pick[:,0])),np.min(pick[:,1]),np.max(pick[:,1]),np.mean(pick[:,2])-h])
    dims=np.array(envelope)
    for _ in range(4):dims[1:-1]=.25*(dims[:-2]+2*dims[1:-1]+dims[2:])
    for side in (-1,1):
        prev=[]
        for h in length:
            w,front,back,offset=[np.interp(h,refs,col) for col in dims.T]
            slack=.014-.011*ramp((h-waist+.091)/.10)
            w+=slack
            front-=slack+.009*bell(h,.867,.091)
            back+=slack
            u=(front+back)*.5
            v=(back-front)*.5
            q=ramp((.944-h)/.147)
            row=[]
            for k in range(n+(m if h<=rise else 1)):
                a=k*pi/n
                if k<=n:
                    U=w*max(0.,sin(a))**.91
                    V=u-v*cos(a)*(1.-.21*bell(h,.824,.045)*cos(a)**6)
                    b=-.79+(pi+1.58)*k/n
                else:
                    U=0.
                    V=u+v*(1-.21*bell(h,.824,.045))*cos(pi*(k-n)/m)
                    b=pi+.79+(pi-1.58)*(k-n)/m
                inner=.012*ramp((rise-h)/.074)
                inner_arc=.5*(1+sin(b))
                if k<=n:
                    t=(sin(b)+sin(.79))/(1+sin(.79))
                    X=inner+(w-inner)*(t*q+(1-q)*U/w)
                else:
                    X=inner*(.67+inner_arc)
                    V=u+v*(1-.21*bell(h,.824,.045))*cos(pi*(k-n)/m)
                Y=(u-v*cos(b))*q+(1-q)*V
                strain=.0011*sin(116*h+3.6*b+side)+.0008*sin(159*h-5*b+.5*side)
                X+=strain*bell(h,.887,.071)*sin(a)**2
                Y+=.0026*sin(b*13+2*sin(31*h)+side)*bell(h,.77,.09)*sin(a)**2*ramp((rise-h)/.027)
                Y+=.0017*sin(95*h+9*a+1.6*sin(8*a))*bell(h,.951,.064)*bell(a,.73,.39)*sin(a)
                Z=h+offset+.014*bell(a,pi/2,.29)*bell(h,edge,.045)+.0025*sin(5*b)*bell(h,edge,.041)
                if abs(h-rise)<1.e-6 and (k>=n or k==0):
                    X=0.;Y=(u-v*cos(b))*q+(1-q)*V;Z=rise+offset
                if h>rise and k in (0,n):X=0.
                row.append(len(coords))
                coords.append((side*X,Y,Z))
            if prev:
                for j in range(len(row) if h<=rise else n):
                    k=(j+1)%len(row)
                    f=[prev[j],prev[k],row[k],row[j]]
                    faces.append(f if side==1 else f[::-1])
                    if j in (19,28):ids.append(1)
                    elif mode=='C' and 20<=j<=27:ids.append(1)
                    else:ids.append(0)
            prev=row
    ob=mesh(code+" · Split running short",coords,faces,materials)
    for f,i in zip(ob.data.polygons,ids):f.material_index=i
    smooth=adjacency(coords,faces)
    coords=np.array(coords)
    ws=ramp(np.abs(coords[:,0])/.007)*bell(coords[:,2],rise,.094)
    for _ in range(12):coords+=(smooth(coords)-coords)*.35*ws[:,None]
    ob.data.vertices.foreach_set('co',coords.astype('f').ravel())
    ob.data.update()
    trim(ob,materials[1],materials[1],mode,False)
    finish(ob)
    return ob


def panel_shader(obj,slot,other,dist):
    """Use interpolated cut distance to maintain a smooth raglan join after subdivision."""
    cut=obj.data.attributes.new(name='Raglan',type='FLOAT',domain='POINT')
    cut.data.foreach_set("value",np.asarray(dist,dtype='f').ravel())
    nodes=slot.node_tree.nodes
    wire=slot.node_tree.links.new
    attr=nodes.new("ShaderNodeAttribute")
    attr.attribute_name=cut.name
    attr.location=(-1000,430)
    mix=nodes.new("ShaderNodeMixRGB")
    mix.inputs[1].default_value=slot.diffuse_color
    mix.inputs[2].default_value=other.diffuse_color
    mix.location=(-300,440)
    edge=nodes.new("ShaderNodeMapRange")
    edge.inputs['From Min'].default_value=-.0004
    edge.inputs['From Max'].default_value=.0004
    edge.location=(-690,450)
    wire(attr.outputs["Fac"],edge.inputs["Value"])
    wire(edge.outputs[0],mix.inputs[0])
    wire(mix.outputs[0],nodes.get("Principled BSDF").inputs['Base Color'])


def thread(name,paths,mat,radius=.00042,resolution=1):
    curves=bpy.data.curves.new(name,'CURVE')
    curves.dimensions='3D'
    curves.bevel_depth=radius
    curves.resolution_u=1
    curves.bevel_resolution=resolution
    curves.use_fill_caps=True
    curves.materials.append(mat)
    for pts in paths:
        if len(pts)<2:continue
        crv=curves.splines.new("POLY")
        crv.points.add(len(pts)-1)
        coords=np.column_stack((pts,np.ones(len(pts),dtype='f'))).astype('f')
        crv.points.foreach_set("co",coords.ravel())
    obj=bpy.data.objects.new(name,curves)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def stitch_path(mesh,offset,span=.0028):
    """Resolve opposing straight-stitch rows directly against the limit surface."""
    def get(collection,k,size=1,T='f'):
        out=np.empty((len(collection),size),dtype=T)
        collection.foreach_get(k,out.ravel());return out
    dist=get(mesh.attributes['Raglan'].data,'value').ravel()-offset
    ids=get(mesh.loops,"vertex_index",1,"i").ravel()
    starts=get(mesh.polygons,"loop_start",1,"i").ravel()
    faces=get(mesh.polygons,"material_index",1,"i").ravel()==0
    signs=dist[ids]>=0
    mixed=faces & np.maximum.reduceat(signs,starts) & np.maximum.reduceat(~signs,starts)
    co=get(mesh.vertices,"co",3)
    co+=.00016*get(mesh.vertices,"normal",3)
    points={};graph={}
    for i in np.flatnonzero(mixed):
        ring=ids[starts[i]:starts[i+1]].tolist()
        hits=[]
        for a,b in zip(ring,ring[1:]+ring[:1]):
            if (dist[a]>=0)==(dist[b]>=0):continue
            key=(min(a,b),max(a,b))
            points[key]=co[a]+dist[a]/(dist[a]-dist[b])*(co[b]-co[a])
            hits.append(key)
        if len(hits)==2:
            a,b=hits
            graph.setdefault(a,[]).append(b)
            graph.setdefault(b,[]).append(a)
    result=[]
    for first in sorted(graph,key=lambda key:len(graph[key])):
        if first not in graph:continue
        path=[];key=first
        while key in graph:
            path.append(points[key])
            links=graph.pop(key)
            nxt=next((x for x in links if x in graph),None)
            if nxt is None: break
            key=nxt
        if len(path)<3:continue
        path=np.array(path)
        dist0=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(path,axis=0),axis=1))]
        for length in np.arange(0,dist0[-1]-span,span):
            result.append(np.array([np.interp(np.array([0.,.43,.88])*span+length,dist0,v) for v in path.T]).T)
    return result


def zipper(front,name,band,shine):
    """Generate a closed coil zipper in a faced placket following the garment relief."""
    def probe(x,z):
        hit,pt,n,_=front.ray_cast((float(x),-.36,float(z)),(0,1,0),distance=.52)
        if not hit:return None
        return np.array(pt)
    center=max(v.co.z for v in front.data.vertices if abs(v.co.x)<.014 and v.co.y<.035)-.002
    def yvalue(z):
        hit=probe(0,z)
        return hit[1] if hit is not None else .2
    while yvalue(center)>.05 and center>1.399:center-=.001
    if center<1.4:return
    tape=[];faces=[]
    run=np.linspace(center-.19,center,161)
    widths=np.array([-.0086,-.0082,-.0078,-.005,-.0032,-.0024,-.0016,0,.0016,.0024,.0032,.005,.0078,.0082,.0086])
    for i,z in enumerate(run):
        for j,x in enumerate(widths):
            pt=probe(x,z)
            if pt is None:
                pt=np.array([x,yvalue(z),z])
            pt[1]-=.00055+.00037*exp(-((abs(x)-.0026)/.00073)**2)
            a=len(tape)
            tape.append(pt)
            if i and j:faces.append((a-len(widths)-1,a-len(widths),a,a-1))
    obj=mesh(name+' · Recessed placket',tape,faces,[band])
    finish(obj,1)
    sides=[]
    for x in (-.0069,.0069):
        for z in run[1:-4:3]:
            ends=[]
            for p in (z,z+.00255):
                q=probe(x,p)
                if q is not None:
                    q[1]-=.00116
                    ends.append(q)
            sides.append(ends)
    thread(name+" · Placket topstitch",sides,shine,.00027,0)
    metal=bpy.data.materials.new(name+" · Brushed alloy")
    metal.use_nodes=True
    shader=metal.node_tree.nodes.get("Principled BSDF")
    shader.inputs['Base Color'].default_value=(.16,.19,.195,1)
    shader.inputs['Metallic'].default_value=.72
    shader.inputs['Roughness'].default_value=.34
    metal.diffuse_color=(.16,.19,.195,1)
    coil=[]
    for i,z in enumerate(np.arange(center-.188,center-.008,.00165)):
        p=yvalue(z)-.00156
        d=1 if i%2 else -1
        coil.append([[d*.0019,p,z],[d*.00022,p-.0004,z-.0002],[-d*.001,p,z]])
    thread(name+" · Interlocking coil",coil,metal,.00071,0)
    z=center-.008
    y=yvalue(z)-.0027
    sliders=[]
    for x in [-.0026,.0026]:
        sliders.append([[x,y,z+.0036],[x,y-.0015,z],[x,y-.0036,z-.006],[x,y-.008,z-.024]])
    sliders.append([[-.0026,y-.008,z-.024],[.0026,y-.008,z-.024]])
    sliders.append([[-.0026,y,z+.0036],[.0026,y,z+.0036]])
    sliders.append([[-.0026,y-.0015,z],[.0026,y-.0015,z]])
    thread(name+" · Zip slider",sliders,metal,.0014,2)
