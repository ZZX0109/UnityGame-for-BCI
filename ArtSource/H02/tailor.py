# In the calibrated body domain, cut two independent patterns with common boundary IDs.
# The original full body and its expressions remain in the editable build.
x0,y0,z0=base.T
xabs=np.abs(x0)
neckline=1.465+.11*y0-.029*fall(xabs,0,.077)*np.clip((.035-y0)*14,0,1)
sleeve=np.maximum(.198-xabs,z0-xabs-(1.112 if female else 1.046))
belt=1.083 if female else 1.066
hem=(.726 if female else .702)+.003*np.sin(xabs*28)+.022*np.clip((y0-.02)*18,0,1)
top=np.minimum.reduce([neckline-z0,sleeve,z0-belt+.018])
pants=np.minimum.reduce([belt+.018-z0,z0-hem,.212-xabs])
# Only use the connected body's outer panels.
def geometry(label,points,faces,mats,ids):
    mesh=bpy.data.meshes.new(label)
    mesh.from_pydata(points,[],faces)
    for mat in mats:mesh.materials.append(mat)
    for q,mid in zip(mesh.polygons,ids):q.material_index=int(mid);q.use_smooth=True
    mesh.update()
    o=bpy.data.objects.new(label,mesh);scene.collection.objects.link(o)
    return o
def garment(upper):
    field=top if upper else pants
    faces=[];loops=[];idx={};Vnew=[];Wnew=[];ref=[]
    def get(i,j=None):
        key=(i,) if j is None else tuple(sorted((i,j)))
        if key in idx:return idx[key]
        if j is None:j=i;t=0.
        else:t=field[i]/(field[i]-field[j])
        idx[key]=len(Vnew)
        Vnew.append(verts[i]*(1-t)+verts[j]*t)
        ref.append(base[i]*(1-t)+base[j]*t)
        Wnew.append(weights[i]*(1-t)+weights[j]*t)
        return idx[key]
    for q in m.polygons:
        if orig[q.index] not in (4,5):continue
        poly=list(q.vertices)
        pts=[]
        for i,j in zip(poly,poly[1:]+poly[:1]):
            if field[i]>=0:pts.append(get(i))
            if (field[i]>=0)!=(field[j]>=0):pts.append(get(i,j))
        if len(pts)>=3:faces.append(pts)
    P=np.array(Vnew)
    x,y,z=np.array(ref).T
    # Smooth high-frequency anatomy beneath knit. Shoulder cuts and leg openings remain fixed.
    edges=np.array([(a,b) for f in faces for a,b in zip(f,f[1:]+f[:1])])
    a,b=edges.T
    n=len(P)
    cnt=np.bincount(np.r_[a,b],minlength=n)
    ease=np.clip(np.minimum((z-belt+.018)*30,(1.46-z)*22) if upper else np.minimum((belt+.018-z)*38,(z-.71)*23),0,1)
    hold=P.copy()
    for _ in range(9 if upper else 14):
        mean=np.array([np.bincount(np.r_[a,b],weights=np.r_[P[b,i],P[a,i]],minlength=n)/cnt for i in range(3)]).T
        P+=(mean-P)*ease[:,None]*.41
    P=.16*hold+.84*P
    if upper:
        # Knit bridges the sternum instead of duplicating two breast surfaces.
        front=P.copy()
        for i in np.flatnonzero((abs(x)<.127)&(y<.012)&(z>1.12)&(z<1.431)):
            diff=z-z[i]
            w=fall(diff,0,.022)*fall(abs(x),.073,.033)*np.clip((.004-y)*25,0,1)
            if w.sum()>.01:
                target=np.average(front[:,1],weights=w)-.009
                P[i,1]+=min(0,target-P[i,1])*fall(x[i],0,.079)*fall(z[i],1.293,.094)
    else:
        # Crotch gusset, relaxed inseam and modest waistband ease.
        P[:,1]-=.013*fall(x,0,.078)*fall(z,.882,.085)*(y<.02)
    for _ in range(7):
        mean=np.array([np.bincount(np.r_[a,b],weights=np.r_[P[b,i],P[a,i]],minlength=n)/cnt for i in range(3)]).T
        P+=(mean-P)*ease[:,None]*.32
    name=sex+'Shirt' if upper else 'Shorts'
    basecloth=material(name,(.024,.24,.22) if upper and female else (.025,.115,.232) if upper else (.022,.039,.067),.71)
    trim=material('Binding',(.021,.043,.071),.72)
    piping=material('SeaGlass',(.36,.79,.66),.58)
    o=geometry(('Shirt' if upper else 'Shorts')+'_LOD0',P,faces,[basecloth,trim,piping],[0]*len(faces))
    N=np.array([v.normal[:] for v in o.data.vertices])
    if upper:
        tension=fall(z,1.153,.101)*(.0021*np.sin(107*z+24*x+6*np.sin(y*15))+.0018*np.cos(181*z-39*abs(x)))
        tension+=.0018*fall(abs(x),.14,.045)*np.sin(121*z+17*y)*fall(z,1.25,.14)
        ease=.0085+.005*fall(z,1.17,.125)+.003*fall(z,1.3,.063)
        ease+=.013*fall(z,belt,.048)
        ease+=.0035*fall(abs(x),.202,.056)*fall(z,1.312,.08)
    else:
        tension=.0022*fall(z,.87,.084)*np.sin(113*z+26*abs(x)+2*np.sin(41*x))
        ease=.011+.004*fall(z,.82,.15)+.002*fall(z,.755,.07)
        ease+=.003*fall(z,.932,.095)*(y>.07)
    P+=N*(ease+tension)[:,None]
    if upper:
        P-=N*(.0045*fall(z,1.463,.033)+.004*fall(z,belt-.019,.018))[:,None]
        # A smooth tension field across the front panel suppresses detail transferred
        # from the underlying scan. Fit against neighbouring knit, not a flat plane.
        region=np.flatnonzero((np.abs(x)<.148)&(y<.018)&(z>1.064)&(z<1.402))
        for _ in range(2):
            q=P.copy()
            for k in region:
                same=fall(x[region],x[k],.026)*fall(z[region],z[k],.028)
                t=np.clip((.145-abs(x[k]))/.035,0,1)*np.clip((1.41-z[k])/.065,0,1)
                P[k,1]+=t*(np.average(q[region,1],weights=same)-q[k,1]-.0013)
    else:
        # Tuck the waistband underneath the independent top instead of intersecting it.
        P-=N*(.008*np.clip((z-belt+.045)/.051,0,1))[:,None]
        P[:,2]=np.where(z<hem.mean()+.035,P[:,2]+((hem.mean()-z)*.39*fall(z,hem.mean(),.017)),P[:,2])
    coords(o,P)
    Wnew=np.array(Wnew)
    for i,(nm,_,_) in enumerate(wg):
        g=o.vertex_groups.new(name=bone_name(nm))
        for k in np.flatnonzero(Wnew[:,i]>.00001):g.add([int(k)],float(Wnew[k,i]),'REPLACE')
    # Finish raw borders with turned binding and a narrow, raised accent thread.
    bm=bmesh.new();bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm,verts=list(bm.verts),dist=.00009)
    bm.normal_update()
    boundary=[e for e in bm.edges if e.is_boundary]
    for iteration in range(5):
        update={}
        for v in set(v for edge in boundary for v in edge.verts):
            adjacent=[e.other_vert(v).co for e in v.link_edges if e.is_boundary]
            if len(adjacent)==2:update[v]=v.co.lerp((adjacent[0]+adjacent[1])*.5,.39)
        for v,p in update.items():v.co=p
    bm.normal_update()
    for dist,drop,mid in [(.0003,.0027,1),(.0004,.0016,2),(-.0015,.0012,1),(-.0011,-.0003,1)]:
        if not boundary:break
        old=set(v for e in boundary for v in e.verts)
        source={v:v.normal.copy() for v in old}
        direct={}
        for v in old:
            nbr=[e.other_vert(v).co for e in v.link_edges if e.is_boundary]
            vec=sum((v.co-e.other_vert(v).co for e in v.link_edges if not e.is_boundary),Vector())
            if len(nbr)==2:
                along=(nbr[1]-nbr[0]).normalized()
                vec=vec-along*vec.dot(along)
            direct[v]=vec.normalized()
        for _ in range(3):
            direct={v:(direct[v]*2+sum((direct[e.other_vert(v)] for e in v.link_edges if e.is_boundary and e.other_vert(v) in direct),Vector())).normalized() for v in old}
        g=bmesh.ops.extrude_edge_only(bm,edges=boundary)['geom']
        for v in [v for v in g if isinstance(v,bmesh.types.BMVert)]:
            srcv=next((e.other_vert(v) for e in v.link_edges if e.other_vert(v) in old),None)
            if srcv is not None:v.co+=source[srcv]*dist+direct[srcv]*drop
        for f in g:
            if isinstance(f,bmesh.types.BMFace):f.material_index=mid;f.smooth=True
        boundary=[e for e in g if isinstance(e,bmesh.types.BMEdge) and e.is_boundary]
        bm.normal_update()
    bmesh.ops.remove_doubles(bm,verts=list(bm.verts),dist=.00009)
    bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
    bmesh.ops.split_edges(bm,edges=[e for e in bm.edges if len(e.link_faces)>2])
    bm.to_mesh(o.data);bm.free()
    uvmap=o.data.uv_layers.new(name='Knit')
    for f in o.data.polygons:
        x,y,z=f.center
        for k in f.loop_indices:
            x,y,z=o.data.vertices[o.data.loops[k].vertex_index].co
            uvmap.data[k].uv=(.5+x/scale,(z/scale-.55))
    skin(o);corrective(o)
    return o
shirt=garment(True)
shorts=garment(False)
hidden=body.vertex_groups.new(name='UnderCloth')
# The waist is fully covered in both patterns. Keep the arm opening and neckline
# conservative and leave skin behind the moving cuffs.
waist=(np.abs(z0-belt)<.08)&(xabs<.21)
underarm=(z0>1.19)&(z0<1.412)&(xabs>.093)&(top>.004)
coverage=(top>.016)|(pants>.036)|waist|underarm
# The Blender mask discards every face touching a hidden vertex, whereas the
# runtime cut only removes fully occluded faces. Erode the mask by one ring.
interior=coverage.copy()
for poly in m.polygons:
    ids=list(poly.vertices)
    if not coverage[ids].all():interior[ids]=False
hidden.add(np.flatnonzero(interior).tolist(),1.,'REPLACE')
# Local soft-tissue compression beneath the fabric. Fade to zero at each edge.
ease_arm=.009*fall(z0,1.30,.128)*fall(xabs,.18,.107)*np.clip((top+.010)/.022,0,1)
ease_thigh=.010*fall(z0,.765,.092)*np.clip((pants+.002)/.032,0,1)
compression=-(ease_arm+ease_thigh)[:,None]*np.array([v.normal[:] for v in m.vertices])
for key in body.data.shape_keys.key_blocks:
    vals=np.empty_like(verts)
    key.data.foreach_get('co',vals.ravel())
    key.data.foreach_set('co',(vals+compression).astype('f').ravel())
coords(body,verts+compression)
mask=body.modifiers.new('Occluded by training kit','MASK')
mask.vertex_group=hidden.name;mask.invert_vertex_group=True
