"""Run with the BCI venv (CPython 3.12 x64) after freezing."""
import sys,shutil,sysconfig,importlib.metadata as md
from pathlib import Path
root=Path(sys.base_prefix);site=Path(sysconfig.get_path('purelib'));dst=Path(sys.argv[1]);dst.mkdir(parents=True,exist_ok=True)
def send(f,path=None):
    to=path or dst/f.name
    if f.is_dir():shutil.copytree(f,to,dirs_exist_ok=True,ignore=shutil.ignore_patterns('site-packages','__pycache__','tests','test','idlelib','tkinter','ensurepip','turtledemo','*.pyc'))
    else:shutil.copy2(f,to)
for x in ['python.exe','LICENSE.txt','Lib','DLLs']:send(root/x)
for x in root.glob('*.dll'):send(x)
(dst/'python312._pth').write_text('.\nLib\nDLLs\nmodules\n')
packages='cloudpickle narwhals array-api-compat array-api-extra numpy scipy mne scikit-learn joblib threadpoolctl lazy-loader packaging decorator tqdm pooch platformdirs requests certifi urllib3 charset-normalizer idna jinja2 MarkupSafe matplotlib fonttools contourpy kiwisolver pillow cycler python-dateutil pyparsing six colorama'.split()
for name in packages:
    dist=md.distribution(name)
    for top in set(f.parts[0] for f in dist.files if f.parts[0] not in ('..','__pycache__','Scripts')):
        if (site/top).exists():send(site/top,dst/'modules'/top)
for x in (Path(__file__).parent/'runtime').glob('*.py'):send(x)
