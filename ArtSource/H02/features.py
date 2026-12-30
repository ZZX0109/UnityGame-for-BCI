# Transfer expression deformations to individual brow and eyelash fibres.
# They belong to the face renderer so a blink moves both the eyelid and the lash.
from mathutils.kdtree import KDTree
browpts=[];browfaces=[];anchors=[]
faceVerts=set(i for q in m.polygons if orig[q.index]==4 for i in q.vertices if base[i,2]>1.54)
tree=KDTree(len(faceVerts))
for i in faceVerts:tree.insert(verts[i],int(i))
tree.balance()
def fibre(path,width):
    start=len(browpts)
    for k,p in enumerate(path):
        a=tree.find_n(path[0],3)
        n=np.array([v[1] for v in a])
        w=1/(.00004+np.array([v[2] for v in a])**2)
        anchors.extend([(n,w/w.sum())]*2)
        axis=Vector((0,-1,0)).cross(path[-1]-path[0]).normalized()
        size=width*(1.-.94*k/(len(path)-1))
        browpts.extend([p-axis*size,p+axis*size])
        if k:
            j=start+2*k;browfaces.append([j-2,j,j+1,j-1])
for sign in (-1,1):
    for i in range(105):
        u=(i+rng.random())/105
        x=sign*(.012+.040*u)*scale
        z=fit(np.array([[0,0,(1.6516 if female else 1.6495)+.0051*sin(3.08*u)-.003*u]]))[0,2]
        z+=rng.uniform(-.00245,.00235)*(1.24 if not female else .97)*(1-.52*u)
        path=[]
        for j in range(3):
            t=j*.5
            hit=facepos(x+sign*t*.0058,z+t*(.0033-.0067*u))
            if hit is not None:path.append(hit+Vector((0,-.00065,0)))
        if len(path)==3:fibre(path,.00031 if female else .00039)
    eye=[i for i in range(len(base)) if sign*base[i,0]>.020 and sign*base[i,0]<.047 and 1.623<base[i,2]<1.646 and -.062<base[i,1]<-.035]
    zc=fit(np.array([[0,0,1.6345]]))[0,2]
    for i in range(37):
        u=i/36
        x=sign*(.0215+.0225*u)*scale
        hits=[facepos(x,zc+v) for v in np.arange(-.0005,.009,.00025)]
        k=next((j for j in range(1,len(hits)) if hits[j] is not None and
               (hits[j-1] is None or hits[j-1].y-hits[j].y>.0025)),None)
        if k is None:continue
        rootpoint=hits[k]+Vector((0,-.0005,0))
        size=.0026+.002*(sin(pi*u)**.8)
        fibre([rootpoint,rootpoint+Vector((sign*.0006,-size*.57,-.00013)),
               rootpoint+Vector((sign*.0013,-size,.0017))],.00032)
feature=geometry('Eye detail',browpts,browfaces,[material('BrowLash',(.034,.014,.009),.64)],[0]*len(browfaces))
uvf=feature.data.uv_layers.new(name=m.uv_layers[0].name)
for li,l in enumerate(feature.data.loops):uvf.data[li].uv=(l.vertex_index%2,(l.vertex_index%6)//2*.5)
rigid(feature)
idx=np.array([a[0] for a in anchors]);wt=np.array([a[1] for a in anchors])
for key in list(body.data.shape_keys.key_blocks)[1:]:
    arr=np.empty((len(key.data),3),'f');key.data.foreach_get('co',arr.ravel())
    diff=arr-verts
    shapekey(feature,key.name,(diff[idx]*wt[:,:,None]).sum(axis=1))
activate(body);feature.select_set(True);bpy.ops.object.join()
