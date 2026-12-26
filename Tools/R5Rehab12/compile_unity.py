"""Standalone C# reference compilation. Does not launch Unity, play scenes, or build Players."""
import argparse
from pathlib import Path
import subprocess
import tempfile

ap=argparse.ArgumentParser(description=__doc__)
ap.add_argument('unity',type=Path,help='Linux installation directory containing Editor/Data')
ap.add_argument('nunit',type=Path,help='Unity ext.nunit 1.0.6 nunit.framework.dll')
args=ap.parse_args()
data=args.unity.resolve()/'Editor/Data'
core=Path(__file__).resolve().parents[2]/'Assets/VirtualHand/Experiments/R5Rehab12'
runner=next((data/'Resources/PackageManager/ProjectTemplates/libcache').glob('com.unity.template.3d-*/ScriptAssemblies/UnityEngine.TestRunner.dll'))
standard=[*data.glob('NetStandard/ref/2.1.0/*.dll'),*data.glob('NetStandard/compat/2.1.0/shims/*/*.dll')]
editor=[*standard,*data.glob('Managed/UnityEngine/*.dll')]
player=[*standard,*data.glob('PlaybackEngines/LinuxStandaloneSupport/Variations/linux64_player_nondevelopment_mono/Data/Managed/Unity*.dll')]
runtime=[*core.glob('*.cs'),*(core/'Core').glob('*.cs')]
with tempfile.TemporaryDirectory() as temp:
    def build(name,refs,src,defines):
        out=Path(temp)/(name+'.dll')
        cmd=[data/'NetCoreRuntime/dotnet',data/'DotNetSdkRoslyn/csc.dll','-nologo','-noconfig','-nostdlib+',
             '-langversion:9','-target:library','-warnaserror+','-out:'+str(out),'-define:'+defines]
        subprocess.run(cmd+['-r:'+str(p) for p in refs]+sorted(src),check=True)
        print(name,'compiled',flush=True)
        return out
    build('LinuxSymbols',player,runtime,'UNITY_2022_3,UNITY_STANDALONE_LINUX')
    build('WindowsSymbols',player,runtime,'UNITY_2022_3,UNITY_STANDALONE_WIN')
    library=build('Runtime',editor,runtime,'UNITY_2022_3,UNITY_EDITOR,UNITY_EDITOR_LINUX')
    build('Menu',editor+[library],(core/'Editor').glob('*.cs'),'UNITY_EDITOR')
    for mode in ['EditMode','PlayMode']:
        build(mode,editor+[library,args.nunit,runner],(core/'Tests'/mode).glob('*.cs'),'UNITY_EDITOR,UNITY_INCLUDE_TESTS')
