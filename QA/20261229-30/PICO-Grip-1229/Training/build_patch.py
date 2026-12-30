"""Rebuild A-Continuation.patch from the exact A base, in this evidence folder only."""
import subprocess as sp,difflib,json,hashlib
from pathlib import Path
from datetime import datetime
here=Path(__file__).resolve().parent
qa=here.parents[1]/'A-Sim-1229'
a='3be97272829c2432a6ebb1cf743b332bb61661af'
runtime='Assets/VirtualHand/Scripts/Runtime/'
interaction=runtime+'Interaction/'
original={}
changed={}
def read(path):
 raw=sp.check_output(['git','-C',qa,'show',a+':'+path])
 assert not raw.startswith(b'\xef\xbb\xbf'),path
 original[path]=raw.decode('utf8')
 return original[path]
def change(path,replacements):
 s=read(path)
 for old,new in replacements:
  assert s.count(old)==1,(path,repr(old))
  s=s.replace(old,new)
 changed[path]=s
change(interaction+'FingerContactEvent.cs',[
 ('        public FingerContactCancelReason CancelReason;','''        public FingerContactCancelReason CancelReason;
        // A pending Up still emits Held, but cannot establish a new supporting pair.
        internal bool ConfirmedInBand;''')])
change(interaction+'FingerContactStateMachine.cs',[
 ('                CancelReason = reason,','''                CancelReason = reason,
                ConfirmedInBand = st.Phase == Phase.Down &&
                    (type == FingerContactEventType.Down || type == FingerContactEventType.Held),''')])
change(interaction+'Grasp/BimanualGraspCoordinator.cs',[
 ('/// <summary>Thumb + Index.</summary>','/// <summary>Thumb + Index to acquire. Opt-in vessels may continue on another opposed digit.</summary>'),
 ('        int _frameIndex;','''        int _frameIndex;
        ulong _frameStartSequence;
        int _vesselContinuationMask;

        /// <summary>Configure an ADL cup or jug between trials. Never changes acquisition or receiver policy.</summary>
        public void ConfigureVesselContinuation(int objectId, bool enabled)
        {
            if (objectId != 1 && objectId != 2) throw new ArgumentOutOfRangeException(nameof(objectId));
            int bit = 1 << objectId;
            if (((_vesselContinuationMask & bit) != 0) == enabled) return;
            if (_busy || TryGetOwner(objectId, out _))
                throw new InvalidOperationException("Release the vessel before changing continuation policy.");
            if (enabled) _vesselContinuationMask |= bit;
            else _vesselContinuationMask &= ~bit;
        }'''),
 ('            _frame = contacts;','''            _frame = contacts;
            _frameStartSequence = _lastContactSequence;'''),
 ('            var remaining = MakeGrasp(state, objectId);','''            var remaining = MakeGrasp(state, objectId);
            if (remaining == null && !cancelled && state.Receiver == null && _frame != null &&
                (objectId == 1 || objectId == 2) && (_vesselContinuationMask & (1 << objectId)) != 0)
                remaining = ContinueVessel(e.Hand, state, objectId);'''),
 ('        int WithdrawnInFrame(FingerContactHand receiver, int objectId)','''        // Only an existing owner losing a finger through Up can reach this path.
        // Inspect the complete authorized observation: an incoming Down may follow
        // the outgoing Up in finger order. A stale contact or PendingUp is insufficient.
        ActiveGrasp ContinueVessel(FingerContactHand hand, HandState state, int objectId)
        {
            if (!CurrentSupport(0, out var thumb)) return null;
            int bits = 1;
            for (int finger = 1; finger < 5; finger++)
                if (CurrentSupport(finger, out var other) && UnityEngine.Vector3.Dot(thumb, other) < -.1f)
                    bits |= 1 << finger;
            return bits == 1 ? null : new ActiveGrasp(objectId, GraspMode.Pinch, bits);

            bool CurrentSupport(int finger, out UnityEngine.Vector3 normal)
            {
                normal = default;
                bool valid = false;
                ulong seen = _frameStartSequence;
                for (int i = 0; i < _frame.Count; i++)
                {
                    var evt = _frame[i];
                    if (evt.Sequence <= seen || (uint)evt.Hand >= 2 || (uint)evt.Finger >= 5 ||
                        double.IsNaN(evt.Time) || double.IsInfinity(evt.Time))
                        continue;
                    seen = evt.Sequence;
                    if (evt.Hand != hand || (int)evt.Finger != finger || evt.Type == FingerContactEventType.Contact)
                        continue;
                    valid = evt.ObjectId == objectId && evt.ConfirmedInBand &&
                        (state.Contacts[finger] == objectId ||
                         (evt.Type == FingerContactEventType.Down && !state.Contacts[finger].HasValue));
                    normal = evt.Normal;
                }
                return valid;
            }
        }

        int WithdrawnInFrame(FingerContactHand receiver, int objectId)''')])
change(runtime+'Integration/VirtualHandHost.cs',[
 ('        // Convex Collider.ClosestPoint returns the input itself inside a solid.','''        /// <summary>Opt in only for ADL vessel practice, after clearing the previous trial.</summary>
        public void ConfigureVesselContinuation(bool enabled)
        {
            if (_grasps.TryGetOwner(1, out _) || _grasps.TryGetOwner(2, out _))
                throw new InvalidOperationException("Release both vessels before changing continuation policy.");
            _grasps.ConfigureVesselContinuation(1, enabled);
            _grasps.ConfigureVesselContinuation(2, enabled);
        }

        // Convex Collider.ClosestPoint returns the input itself inside a solid.''')])
test='Assets/VirtualHand/Tests/VesselContinuationTests.cs'
changed[test]=(here/'VesselContinuationTests.cs').read_text(encoding='utf-8-sig')
changed[test+'.meta']='''fileFormatVersion: 2
guid: d1c03a43733c4fb78ad618db8196eabd
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
'''
def generate():
 lines=[]
 for path,new in changed.items():
  lines.append('diff --git a/'+path+' b/'+path+'\n')
  if path not in original: lines.append('new file mode 100644\n')
  lines.extend(difflib.unified_diff(original.get(path,'').splitlines(True),new.splitlines(True),'a/'+path if path in original else '/dev/null','b/'+path))
 patch=here/'A-Continuation.patch'
 patch.write_text(''.join(lines),encoding='utf8',newline='\n')
 print(patch)
 sp.run(['git','-C',qa,'apply','--stat',str(patch)],check=True)
 sp.run(['git','-C',qa,'apply','--check','--whitespace=error',str(patch)],check=True)
if __name__=='__main__':generate()

