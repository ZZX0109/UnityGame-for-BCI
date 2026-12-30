"""Dry run by default. Apply the A desktop rehearsal to a named Unity root."""
from pathlib import Path
import argparse
import difflib

parser = argparse.ArgumentParser()
parser.add_argument("unity",type=Path)
parser.add_argument("--apply",action="store_true")
args=parser.parse_args()
root=args.unity.resolve()
scripts=Path(__file__).resolve().parent
chair=root/'Assets/Neuralife/Wheelchair/Runtime/WheelchairIndoor.cs'
folder=root/'Assets/VirtualHand/Experiments/R6/Shared'
station=folder/'BreakfastStation.cs'
table=root/'Assets/GooseCove/Breakfast/Runtime/BreakfastTable.cs'
assert (root/'ProjectSettings/ProjectVersion.txt').is_file() and chair.is_file() and station.is_file() and table.is_file()
before={p:p.read_bytes() for p in (chair,station,table)}
after=dict(before)

def replace(p,old,new):
    nl="\r\n" if b"\r\n" in before[p] else "\n"
    a=old.replace("\n",nl).encode()
    b=new.replace("\n",nl).encode()
    assert after[p].count(a)==1,(p,old)
    after[p]=after[p].replace(a,b)

replace(table,'''#if UNITY_EDITOR
        public void MarkSyntheticStation()''','''#if UNITY_EDITOR || UNITY_STANDALONE_WIN
        public void MarkSyntheticStation()''')
replace(station,'''        void Awake()=>room=GetComponent<WheelchairIndoor>();''','''#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        E50Demo demo;
        internal void Rehearse(Vector2 point,bool press,bool hold,bool release)
        {
            if(demo && demo.Running)Buffer(point,press,hold,release);
        }
#endif
        void Awake()
        {
            room=GetComponent<WheelchairIndoor>();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"--e50-demo");
            if(i<0 || Array.IndexOf(args,"--e50")<0)return;
            demo=gameObject.AddComponent<E50Demo>();
            demo.Begin(this,i+1<args.Length?args[i+1]:"");
#endif
        }''')
replace(station,'''            if(TestClockMs>0)Order.MarkSyntheticStation();''','''            if(TestClockMs>0)Order.MarkSyntheticStation();
#elif UNITY_STANDALONE_WIN
            if(demo)Order.MarkSyntheticStation();''')
replace(station,'''                if(TestClockMs>0)Order.Game.Abort(reason,TestClockMs);
                else''','''                if(TestClockMs>0)Order.Game.Abort(reason,TestClockMs);
                else
#elif UNITY_STANDALONE_WIN
                if(demo)Order.Game.Abort(reason,Clock);
                else''')
replace(station,'''                if(TestClockMs>0)return TestClockMs;''','''                if(TestClockMs>0)return TestClockMs;
#elif UNITY_STANDALONE_WIN
                if(demo)return demo.Clock;''')
replace(station,'''            if(TestClockMs>0)return;
#endif''','''            if(TestClockMs>0)return;
#elif UNITY_STANDALONE_WIN
            if(demo)return;
#endif''')

# Leave the physical drive pipeline, coasting, collision checks and timing
# unchanged. Only the UI sample's origin differs in explicit movie mode.
replace(chair,'''        void Update()
        {
            if (switchingVehicle) return;''','''#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        public sealed class RehearsalInput
        {
            public Vector2 position;
            public int frame=-1;
            public bool hold,press,escape,park;
        }
        RehearsalInput rehearsal;
        public Vector2 RehearsalCap=>Cap;
        public RehearsalInput BeginRehearsal()
        {
            if(rehearsal!=null || log!=null || !profile.IsE50 || PicoXR.Requested ||
               !string.IsNullOrWhiteSpace(replayFolder) ||
               System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"--e50-demo")<0)return null;
            return rehearsal=new RehearsalInput();
        }
#endif
        bool ReadGrip(Vector2 position,bool pressed,bool held,bool braking)
        {
            var cap=Cap;
            if (TopView || !(cap.z>0) || !view.pixelRect.Contains(cap) || !view.pixelRect.Contains(position))
            {
                Interrupt();
                return false;
            }
            if (braking)
            {
                driver.Release();
                stick=Vector2.zero;
                confirm=false;
            }
            else
            {
                // Freeze the basis and scale for this drag. Visibility still uses the live cap.
                if (!driver.Holding || !held)
                {
                    gripCapPixels=cap;
                    gripThrowPixels=ThrowPixels;
                }
                HandInput((position-gripCapPixels)/gripThrowPixels,pressed,held);
            }
            return true;
        }

        void Update()
        {
            if (switchingVehicle) return;''')
replace(chair,'''                var k = Keyboard.current;
                if (k == null) { Interrupt(); return; }''','''                var k = Keyboard.current;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (rehearsal!=null)
                {
                    if(rehearsal.frame!=Time.frameCount || rehearsal.escape || (k!=null && k.escapeKey.isPressed))
                    { Interrupt(); return; }
                    if(External){valid=true;return;}
                    if(!Manual || AtTable){Interrupt();return;}
                    if(Perspective!=ViewMode.Driver){stick=Vector2.zero;confirm=false;return;}
                    park|=rehearsal.park;
                    if(ReadGrip(rehearsal.position,rehearsal.press,rehearsal.hold,park))valid=true;
                    return;
                }
#endif
                if (k == null) { Interrupt(); return; }''')
replace(chair,'''                    var cap = Cap;
                    if (mouse == null || !mouse.added || !mouse.enabled || TopView || !(cap.z > 0) ||
                        !view.pixelRect.Contains(cap) || !view.pixelRect.Contains(mouse.position.ReadValue()))
                    {
                        Interrupt();
                        return;
                    }
                    if (park || k.spaceKey.isPressed)
                    {
                        driver.Release();
                        stick = Vector2.zero;
                        confirm = false;
                    }
                    else
                    {
                        // Manipulate stores the down point in this coordinate system. Freeze
                        // both the basis and scale for the drag; visibility still uses the live cap.
                        if (!driver.Holding || !mouse.leftButton.isPressed)
                        {
                            gripCapPixels = cap;
                            gripThrowPixels = ThrowPixels;
                        }
                        HandInput((mouse.position.ReadValue()-gripCapPixels)/gripThrowPixels,
                            mouse.leftButton.wasPressedThisFrame,mouse.leftButton.isPressed);
                    }''','''                    if(mouse==null || !mouse.added || !mouse.enabled){Interrupt();return;}
                    if(!ReadGrip(mouse.position.ReadValue(),mouse.leftButton.wasPressedThisFrame,
                        mouse.leftButton.isPressed,park || k.spaceKey.isPressed))return;''')
replace(chair,'''            log ??= new TrialRecorder(System.IO.Path.Combine(root,"Wheelchair"),source,profile,doorWidth,''','''#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if(rehearsal!=null && source=="Desktop")source="SyntheticMouse";
#endif
            log ??= new TrialRecorder(System.IO.Path.Combine(root,"Wheelchair"),source,profile,doorWidth,''')
replace(chair,'''            VehiclePanel();''','''#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            bool prior=GUI.enabled;
            if(rehearsal!=null)GUI.enabled=false;
            VehiclePanel();
            GUI.enabled=prior;
#else
            VehiclePanel();
#endif''')
for name in ("E50Demo.cs","E50Demo.cs.meta"):
    dest=folder/name
    assert not dest.exists(),dest
    after[dest]=(scripts/name).read_bytes()

for p,data in after.items():
    a=before.get(p,b"").decode("utf-8").splitlines(True)
    b=data.decode("utf-8").splitlines(True)
    path=p.relative_to(root).as_posix()
    print(path,len(a),"=>",len(b))
if args.apply:
    assert not (root/"Temp/UnityLockfile").exists(),"editor busy"
    assert all(p.read_bytes()==old for p,old in before.items())
    for p,data in after.items():
        p.write_bytes(data)
else:
    print("dry run, no files written")
