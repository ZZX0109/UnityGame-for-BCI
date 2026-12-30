"""Generate reviewed per-module patches only. Does not modify worktrees."""
import subprocess, difflib, csv, hashlib, json
from pathlib import Path

out = Path(__file__).resolve().parent
root = out.parents[1]
A, B = root / 'A-Sim-1229', root / 'Dual'
BASE = '4a1978179b7b567825265894774f795ec1b04c03'
OLD = 'edfc11696b4022185220b89b3fcb1033dd812a86'
NEW = '0e32622ae279fec3f7d349266098918447cbbc93'

def git(repo,*args):
    return subprocess.check_output(['git','-C',str(repo),*args])

def files(repo,rev):
    return set(git(repo,'ls-tree','-r','--name-only',rev).decode().splitlines())

def text(repo,rev,p):
    return git(repo,'show',f'{rev}:{p}').decode('utf8')

def sha(s):return hashlib.sha256(s.encode('utf8')).hexdigest() if s else ''

def once(s,old,new):
    assert s.count(old)==1, old
    return s.replace(old,new)

paths=git(B,'diff','--name-only',OLD,NEW).decode().strip().splitlines()
assert len(paths)==23 and sum(p.endswith('.cs') for p in paths)==18
exist=files(A,BASE)
oldnames=files(B,OLD)
cases={Path(p).stem:p for p in paths}
a={k:(text(A,BASE,p) if p in exist else '') for k,p in cases.items()}
b={k:text(B,NEW,p) for k,p in cases.items()}
old={k:(text(B,OLD,p) if p in oldnames else '') for k,p in cases.items()}
assert sum(a[k]==b[k] for k,p in cases.items() if p.endswith('.cs'))==3

modules={}
def generate(name,changes):
    body=[]
    entries=[]
    for k,new in changes.items():
        p=cases[k]
        assert a[k]!=new and p.startswith(('Assets/VirtualHand/','Tools/DualTrack/'))
        assert all(not t.endswith((' ', '\t')) for t in new.splitlines() if t not in a[k].splitlines()),k
        body.append(f'diff --git a/{p} b/{p}\n')
        if not a[k]:body.append('new file mode 100644\n')
        body.extend(difflib.unified_diff(a[k].splitlines(True),new.splitlines(True),
                    'a/'+p if a[k] else '/dev/null','b/'+p,n=3))
        entries.append(dict(path=p,originalSHA256=sha(a[k]),patchedSHA256=sha(new)))
    (out/(name+'.patch')).write_bytes(''.join(body).encode())
    modules[name]=entries

def bybase(keys):
    for k in keys:assert old[k]==a[k] and b[k]!=a[k],k
    return {k:b[k] for k in keys}

g2=bybase(['Bench','CarryPanel','ContactOverlay','Transport','WrapReturnTests','CarrySceneTests'])
# Never switch the original one-argument cylinder scenario to a different degree of freedom.
g2['CarryPanel']=once(g2['CarryPanel'],'=>StartCarry(cylinder,cylinder);','=>StartCarry(cylinder,false);')
s=once(a['BenchView'],'var attitude=solid?.wristQ??Quaternion.identity;','var attitude=activeBody?motion.Attitude:(solid?.wristQ??Quaternion.identity);')
s=once(s,'World(hand+fk.pad[i]+fk.normal[i]*FK.Radius)','World(hand+attitude*(fk.pad[i]+fk.normal[i]*FK.Radius))')
assert 'OpenGeometry("G2Geometry"' in s and 'NEURALIFE_G2_GEOMETRY' not in s
g2['BenchView']=s
generate('01-g2',g2)
generate('02-audit',bybase(['b_compare','b_pour','test_b_pour']))
cases['AdlPresetChecks']='Assets/VirtualHand/Tests/PlayMode/AdlPresetChecks.cs'
a['AdlPresetChecks']=text(A,BASE,cases['AdlPresetChecks'])
new_test="""  // Release the secondary intent at an observed two-hand support. The
  // next soft target may follow the owner, but must not snap back to the
  // original one-hand pose. Never seed a grip or move a physical object.
  [UnityTest,Timeout(120000)]
  public IEnumerator TraySecondaryReleaseKeepsOwnerReference(){
   yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
       new LoadSceneParameters(LoadSceneMode.Single));
   yield return null;
   var menu=Object.FindObjectOfType<BilateralTaskMenu>();
   Assert.True(menu.BeginTask(BilateralTaskId.CarryTray));
   yield return new WaitForSeconds(1.2f);
   var lab=menu.lab;
   var player=menu.GetComponent<AdlPresetPlayer>();
   Assert.True(player.Play(),player.Message);
   var tick=new WaitForFixedUpdate();
   Pose Relative(PhysicalGraspBindingSnapshot x){
     Assert.True(lab.contactDriver.TryGetLatestAuthorizedPalm(x.OwnerHand,out var key,out var raw,out _));
     Assert.AreEqual(x.SourceEpoch,key.Epoch);
     var inv=Quaternion.Inverse(raw.rotation);
     return new Pose(inv*(x.DesiredWorldPositionM-raw.position),inv*x.DesiredWorldRotationXyzw);
   }
   bool exercised=false;
   try {
     while(player.Running && !player.Completed){
       yield return null;
       if(player.Completed || !menu.TwoSupports || menu.HasScored ||
          !lab.executor.TryGetBinding(610,out var held) || !held.Valid || held.Separated ||
          !lab.TryGetManualGraspFeedback(610,out var state) || state.State!=ManualGraspState.Lifted)continue;
       var before=Relative(held);
       float offset=Vector3.Distance(before.position,held.PalmRelativePositionM);
       if(offset<.00001f)continue;
       int step=lab.ManualStep;
       int primary=(int)held.OwnerHand;
       var intent=lab.contactDriver.ManualIntent;
       Assert.True(intent[primary] && intent[1-primary]);
       // Stop only the input routine, as in AbortTray. Cancel must leave
       // the current contacts, clock and ownership available for a live step.
       player.enabled=false;
       Assert.False(player.Running);
       Assert.True(lab.ManualContactReady && menu.TwoSupports && Time.timeScale>0f);
       Assert.AreEqual(step,lab.ManualStep);
       Assert.True(lab.executor.TryGetBinding(610,out var preserved) && preserved.Valid && !preserved.Separated);
       Assert.AreEqual(held.BindingGeneration,preserved.BindingGeneration);
       Assert.AreEqual(held.OwnerHand,preserved.OwnerHand);
       Assert.AreSame(intent,lab.contactDriver.ManualIntent);
       Assert.True(intent[primary] && intent[1-primary],"Stopping the input player revoked hand intent");
       intent[1-primary]=false;
       yield return tick;
       Assert.AreEqual(step+1,lab.ManualStep);
       Assert.True(lab.executor.TryGetBinding(610,out var one) && one.Valid && !one.Separated);
       Assert.AreEqual(held.BindingGeneration,one.BindingGeneration);
       Assert.AreEqual(held.OwnerHand,one.OwnerHand);
       Assert.Greater(one.SourceRevision,held.SourceRevision);
       Assert.AreEqual(1,lab.executor.ActiveBindingCount);
       Assert.False(menu.TwoSupports || menu.HasScored);
       var after=Relative(one);
       float jump=Vector3.Distance(before.position,after.position);
       float angle=Quaternion.Angle(before.rotation,after.rotation);
       Debug.Log($"[TrayRelease] step={step} owner={one.OwnerHand} generation={one.BindingGeneration} rawOffsetMm={offset*1000:F6} jumpMm={jump*1000:F6} angleDeg={angle:F6} before={before.position:F7} after={after.position:F7}");
       Assert.LessOrEqual(jump,.000001f,"Single-hand fallback lost the current relative target");
       Assert.LessOrEqual(angle,.06f);
       intent[primary]=false;
       for(int i=0;i<16;i++)yield return tick;
       Assert.False(menu.HasAnyBinding || menu.HasScored);
       exercised=true;
       break;
     }
     Assert.True(exercised,"Missing lifted two-hand evidence distinct from initial one-hand pose");
   }
   finally {
     if(player.Running)player.ResetDesk(false);
     player.enabled=true;
     lab.contactDriver.ManualIntent[0]=lab.contactDriver.ManualIntent[1]=false;
   }
  }

"""
mark='  [UnityTest,Timeout(900000)] public IEnumerator B_Tray()=>Run(BilateralTaskId.CarryTray);'
generate('03a-tray-test',{'AdlPresetChecks':once(a['AdlPresetChecks'],mark,new_test+mark)})
# Adapt B's retained owner frame (f870c765), adding invalidation by source epoch
# and owner identity. Keep A's tray geometry, thresholds and ownership unmodified.
k='BilateralTaskMenu'
s=once(a[k],'        Pose _owner;','''        Pose _owner;
        // Relative soft driver only. It cannot grant a binding or a score.
        Pose _sharedInPalm;
        long _trayEpoch;
        FingerContactHand _trayOwner;
        bool _hasTrayFrame;''')
s=once(s,'_paired=FreeCup=leftGrip=rightGrip=false;', '_hasTrayFrame=_paired=FreeCup=leftGrip=rightGrip=false;')
s=once(s,'''            if(!lab.executor.TryGetBinding(_suite.Tray.Id,out var binding) || !binding.Valid ||
                !_suite.Support(lab,SeatedHandSide.Left,out var a) || !_suite.Support(lab,SeatedHandSide.Right,out var b) ||''',
'''            if(!lab.executor.TryGetBinding(_suite.Tray.Id,out var binding) || !binding.Valid || binding.Separated)
            {
                _hasTrayFrame=_paired=false;
                return;
            }
            if(binding.OwnerHand!=hand) return;
            // RefreshAuthorizedAnchors supplies the current authorized owner palm.
            // Drop the offset across release, transfer, session change and re-entry.
            var raw=pose;
            if(!_hasTrayFrame || _generation!=binding.BindingGeneration ||
                _trayOwner!=hand || _trayEpoch!=binding.SourceEpoch)
            {
                _generation=binding.BindingGeneration;
                _trayOwner=hand;
                _trayEpoch=binding.SourceEpoch;
                _hasTrayFrame=_paired=false;
            }
            else
                pose=new Pose(raw.position+raw.rotation*_sharedInPalm.position,
                              raw.rotation*_sharedInPalm.rotation);
            if(!_suite.Support(lab,SeatedHandSide.Left,out var a) || !_suite.Support(lab,SeatedHandSide.Right,out var b) ||''')
s=once(s,'''            if(binding.OwnerHand!=hand) return;
            var left=lab.ManualWrist''','''            var left=lab.ManualWrist''')
s=once(s,'            if(!_paired || _generation!=binding.BindingGeneration)','            if(!_paired)')
s=once(s,'''                _owner=pose;
                _generation=binding.BindingGeneration;
                _paired=true;''','''                _owner=pose;
                _paired=true;''')
mark='            pose=new Pose(mid+rotation*(_owner.position-_center),rotation*_owner.rotation);'
s=once(s,mark,mark+'''
            // Loss of the secondary grip should change only who drives the
            // anchor, not the last valid relative pose in the owner's frame.
            var inverse=Quaternion.Inverse(raw.rotation);
            _sharedInPalm=new Pose(inverse*(pose.position-raw.position),inverse*pose.rotation);
            _hasTrayFrame=true;''')
generate('03b-tray-owner',{k:s})
