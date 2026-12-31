"""Verify the static Jade 06A proof and collect its inputs, authored files and render provenance."""
from pathlib import Path
from html.parser import HTMLParser
import json,hashlib
from PIL import Image
import sys
sys.dont_write_bytecode=True
from base06 import OUT,DEST05,REFERENCE,SIX
HERE=Path(__file__).resolve().parent
def sha(p):
 with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def info(p):return dict(file=p.name,bytes=p.stat().st_size,sha256=sha(p))
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def save(p,v):p.write_text(json.dumps(v,indent=2,ensure_ascii=False,allow_nan=False),encoding='utf8')
def release():
 old=read(DEST05/'sources.json')
 src=info(DEST05/'Jade-05.blend')
 assert src['sha256']==old['high']['sha256']
 path=OUT/'Jade-06A.blend'
 high=info(path)
 check,ears,tail=[read(OUT/x) for x in ['checks.json','ear-check.json','tail-check.json']]
 assert check['sha256']==high['sha256']==ears['sha256']==tail['blendSHA256']
 assert not check['unpackedImages'] and not check['linkedLibraries'] and not check['activeHeadShapeKeys']
 assert len(check['images'])==12
 for key,mesh in check['geometry'].items():
  for issue in ['nonAdjacentTriangleContacts','zeroArea','moreThanTwoFacesPerEdge','sharedTriangleEdgeWindingConflicts','duplicateIndexedTriangles']:
   assert not mesh.get(issue,0),(key,issue,mesh.get(issue))
 for key,item in check['intersections'].items():
  assert item.get('withoutMatchedSeamVertices',item['raw'])==0,(key,item)
 assert check['seam']['world']['maxMm']<=.001
 assert ears['symmetryMaxDeltaMm']<=.001
 assert len(tail['parts'])==6 and tail['tieContacts']==0
 for part in tail['parts'].values():
  assert not any(part.get(s,0) for s in ['contacts','headCrossings','selfIntersections','zero'])
 for ear in ears['ears']:
  assert not any(ear[x] for x in ['exposedRimSamples','degenerate','localSelfCrossingPairs','worldSelfCrossingPairs'])
 assert min(item['outerBelowInnerMm'] for item in check['facial']['eyeGapsWorld'].values())>0.
 nearest=min(r['nearestVertexBelow1515mm'] for r in tail['parts'].values() if r['nearestVertexBelow1515mm'] is not None)
 print('PASS: neck, eyes, ears, packed images, core geometry, tail. Sampled tail-to-shirt separation (mm):',nearest*tail['millimetresPerLocalMm'])
 items=[old['localWork'][i] for i in [0,3,4,5]]
 items[0].update(version='04–06A',changes='C eye shape refitted to A, paired lid arc and wet margin, corneal bulge, brown iris, tapered eyelashes and individually laid brow hairs.')
 for a in items[1:3]:
  a['changes']+=' In 06A the collar, zipper, tape and stitching move together to the higher neckline. Knit relief adjusted.'
  a['version']='05–06A'
 items.append(dict(asset='Swept crown, wisp layers and separate ponytail with double hair tie',source='comb06.py and tail06.py',version='06A',licensing='Local procedural construction for the fitted Jade portrait. No outside hair mesh or texture.',changes='Root tracing, raised asymmetric part, wisps, chestnut strands, wrapped band and raised falling bundle, clearance at rear shoulder.'))
 head=old['head']
 head['modifications']+=' 06A resampled the 05 facial relief on a bilateral ring mesh, rebuilt the cranium, neck, chin, cheeks, orbital relief and closed smile, added two relax-smile keys and meridian UVs. Facial colour replaced.'
 body=old['body']
 body['modifications']+=' 06A fits paired auricles to the head using AF pinna topology, separate colour and relief.'
 reference=dict(**info(REFERENCE),source='../Ponytail06/A.png',prompts='../Ponytail06/Prompts.md',version='A, 2026-12-30',authoring='Project-local AI design generated with image_gen from the 05 renders. See source credits for 05.',changes='The approved design guides the three-dimensional sculpt and hairstyle. Local facial colour samples were filtered, mixed with procedural pigmentation and stored on the 06A head as material attributes. Retained gradients can differ between views. Not shipped as a reference picture plane.',licensing='Local project material. No additional public asset or commercial likeness license is represented.')
 images={}
 for name in ['front','side','angle','rear','full','pair','Clay/Jade06-front','Clay/Jade06-side','Clay/Jade06-pair']:
  p=OUT/((name if '/' in name else 'Jade06-'+name)+'.png')
  assert p.stat().st_mtime_ns>=path.stat().st_mtime_ns,p
  with Image.open(p) as im:
   wh=im.size
   im.verify()
  if name.endswith('pair'):assert wh==(1536,1024)
  images[p.relative_to(OUT).as_posix()]={**info(p),'resolution':wh}
 files=['base06.py','fit06.py','comb06.py','tail06.py','ear06.py','jade06.py','pair06.py','check06.py','ear06check.py','tail06check.py','notes06.txt','release06.py']
 out=dict(project='LL01-H02 · Jade',version='06A',authoring='Blender '+check['blender']+' / Cycles',high=high,derivedFrom=src,previousManifest='../Studio05/sources.json',
          scope='Local editable A-pose portrait and outfit. Visual sign-off is pending. No new runtime LOD, controller, rig, clinical, movement or device results. The component source licenses apply individually. No independent portrait or commercial use clearance is claimed.',
          head=head,body=body,bodyTextures=old['bodyTextures'],facialPigment=reference,localWork=items,
          camera='Orthographic. Front at 2.55 comparison pixels per local millimetre, 2.85 degrees down. Lateral at 2.52 pixels per local millimetre. The Blender pair contains resized native camera renders only. Clay retains brows and lashes and a monochrome corneal relief. The comparison page uses the design in a separate layer.',
          limitations='Two views constrain the appearance without defining a unique head or ponytail. The profile crest remains higher and the tip is set farther back for clothing clearance. The static tests do not cover all hair or ocular contacts. The 05 hair-card and LOD assets are excluded.',
          renderProof=images,sourceScripts={n:sha(HERE/n) for n in files},workInputs={n:sha(SIX/n) for n in ['surface.npy','skin.npz']})
 save(OUT/'sources.json',out)
 class Links(HTMLParser):
  def handle_starttag(self,tag,attrs):
   for k,v in attrs:
    if k in ['src','href'] and not v.startswith('#'):
     assert (OUT/v).is_file(),v
 Links().feed((OUT/'index.html').read_text(encoding='utf8'))
 print('PASS: page links, original 05 digest,',len(images),'image files,',len(files),'scripts and notes.',high)
if __name__=='__main__':release()
