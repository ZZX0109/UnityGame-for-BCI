using NUnit.Framework;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using UnityEngine;
namespace Neuralife.VirtualHand.Tests
{
    public class HoiPianoTests
    {
        [Test] public void AllTwentyFourKeySurfacesAndFastStrokes()
        {
            var root=new GameObject();
            try
            {
                var g=root.AddComponent<GraspGeometryTarget>();
                g.shape=GraspGeometryTarget.SurfaceShape.Box;
                int blacks=0;
                for(int key=0;key<24;key++)
                {
                    bool black="010100101010"[key%12]=='1';
                    if(black) blacks++;
                    float travel=black?.004f:.005f;
                    g.boxSizeM=new Vector3(black?.013f:.02002f,.012f,black?.072f:.108f);
                    root.transform.position=Vector3.right*(key*.022f);
                    foreach(float x in new[]{-.003f,.003f,0,g.boxSizeM.x*.5f-.00001f})
                    foreach(float rate in new[]{.001f,.002f,.006f})
                    {
                        bool pressed=false;
                        for(float y=.006f;y>=-.00001f;y-=rate)
                        {
                            var point=root.transform.TransformPoint(new Vector3(x,y,0));
                            Assert.True(PianoKeySurface.Project(g,point,out var hit));
                            float value=PianoKeySurface.Switch(hit.SignedDistanceM,travel,true);
                            if(y>=.005f) Assert.Greater(value,-.005f);
                            if(value<=-.005f) pressed=true;
                            Assert.Greater(PianoKeySurface.Switch(hit.SignedDistanceM,travel,false),0);
                        }
                        Assert.True(pressed);
                    }
                    Assert.False(PianoKeySurface.Project(g,root.transform.position+Vector3.right*(g.boxSizeM.x*.5f+.0001f),out _));
                }
                Assert.AreEqual(10,blacks);
            }
            finally {Object.DestroyImmediate(root);}
        }
    }
}
