"""Exercise actual KitchenCut decision lines on measured-input fixtures, without Unity.
Geometric queries and mesh/physics side effects are deliberately outside this test.
"""
from pathlib import Path
import re
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
P = "Assets/VirtualHand/Experiments/PhysicalGrasp/"
BASE = "6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5"


def source(file, base):
    if base:
        return subprocess.check_output(["git", "show", BASE + ":" + P + file], cwd=ROOT).decode()
    return (ROOT / P / file).read_text(encoding="utf-8")


def decision(base):
    kitchen = source("KitchenCut.cs", base)
    suite = source("BilateralTaskSuite.cs", base)
    segment = kitchen[kitchen.index("bool valid=held"):kitchen.index('return cuts.Count+')]
    # Replace the scene-only measurements with scalar ports. Keep the actual comparisons,
    # state, temporal checks and cuts.Add line from each revision.
    for query, port in [
        ("Mathf.Abs(food.Position.y-board.Position.y-.050f)", "heightError"),
        ("food.Body.velocity.sqrMagnitude", "speedSquared"),
        ("Quaternion.Angle(Blade,FoodFrame)", "bladeAngle"),
        ("Vector3.Angle(food.Rotation*Vector3.up,Vector3.up)", "tilt"),
        ("Vector3.Distance(start,food.Position)", "displacement"),
        ("start=food.Position;", ""),
        ("rel.x", "x"), ("Mathf.Abs", "Math.Abs"),
    ]:
        assert query in segment, query
        segment = segment.replace(query, port)
    for key in ("SliceMinM", "SliceMaxM"):
        value = re.search(r"const float " + key + r"\s*=\s*([0-9.f]+);", suite)[1]
        segment = segment.replace("BilateralTaskSuite." + key, value)
    return segment


def run():
    with tempfile.TemporaryDirectory() as tmp:
        path = Path(tmp)
        (path/"Kitchen.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>
<UseSharedCompilation>false</UseSharedCompilation></PropertyGroup></Project>""")
        code = """using System; using System.Collections.Generic;
class Test {
 static void Main(){
 foreach(var trial in new[]{("edge",0f,true),("back",180f,true),("loose",0f,false),("hover",0f,true)}) {
  int n=Base(trial.Item2,trial.Item3,trial.Item1=="hover");
  int m=Current(trial.Item2,trial.Item3,trial.Item1=="hover");
  Console.WriteLine($"KitchenCut {trial.Item1} base={n} current={m}");
  if(n!=m || m!=(trial.Item1=="edge"?1:0)) throw new Exception(trial.Item1);
 }}
"""
        for name in ["Base", "Current"]:
            code += """static int NAME(float bladeAngle,bool held,bool hover){
 bool raised=false,cutting=false,soft=false;
 float end=.120f,previous=0,plane=0,z=.108f,x=.16f;
 float heightError=0,speedSquared=0,tilt=0,displacement=0;
 var cuts=new List<float>();
 void SoftCut(bool a){soft=a;} void Detach(float a,float b){} void Rebuild(){}
 foreach(float height in hover?new[]{.09f,.09f,.09f}:new[]{.09f,.075f,.06f,.045f,.03f,.015f,.002f}){
 float thickness=end-z;
""".replace("NAME", name)+decision(name=="Base")+"} return cuts.Count; }\n"
        (path/"Program.cs").write_text(code+"}")
        subprocess.run(["dotnet","run","--project",str(path/"Kitchen.csproj")], check=True)


if __name__ == "__main__":
    run()
