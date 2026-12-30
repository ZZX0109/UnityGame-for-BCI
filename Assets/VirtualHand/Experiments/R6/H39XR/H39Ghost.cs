using Neuralife.Integration;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Pure replay. The off-axis miniature has no rig, collider or task hooks.
    sealed class H39Ghost
    {
        public readonly GameObject Root=new GameObject("B39 SIMULATED / 模拟辅助");
        readonly BStudy trial=BStudy.Example(1);
        readonly Material material;
        readonly LineRenderer[] lines=new LineRenderer[6];
        readonly Vector3[] points=new Vector3[26];
        public H39Ghost()
        {
            material=new Material(Resources.Load<Shader>("BWearStudio")){color=new Color(.25f,.96f,.94f)};
            for(int i=0;i<lines.Length;i++)
            {
                var line=lines[i]=new GameObject("simulation "+i).AddComponent<LineRenderer>();
                line.transform.SetParent(Root.transform,false);
                line.useWorldSpace=false;line.sharedMaterial=material;
                line.widthMultiplier=i==5?.002f:.0045f;line.positionCount=i==5?trial.paths[2].Count:5;
                line.numCapVertices=3;
            }
            int index=0;
            foreach(var t in trial.paths[2])lines[5].SetPosition(index++,t.hand);
        }
        public void Draw()
        {
            var path=trial.paths[2];var tick=path[(int)(Time.unscaledTime*100)%path.Count];
            BHandRig.Solve(trial.Profile,tick.q,points,false);
            for(int i=0;i<5;i++)for(int j=0;j<=4;j++)
                lines[i].SetPosition(j,tick.hand+tick.wrist*BHandRig.Basis*(points[j==0?0:BHandRig.Root[i]+j-1]-BHandRig.Grip));
        }
        public void Release(){Root.SetActive(false);BWearPreview.Release(Root);BWearPreview.Release(material);}
    }
}
