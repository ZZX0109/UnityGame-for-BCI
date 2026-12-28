using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.Rehab.Tests
{
    // Runs only in PlayMode. Rigid bodies, contacts and support are checked separately
    // from the planning result. No Physics.Simulate or project-wide setting changes.
    public class ArmPhysics
    {
        [UnityTest] public IEnumerator LeftCup()=>Run("A");
        [UnityTest] public IEnumerator RightCup()=>Run("B");
        [UnityTest] public IEnumerator CancelDuringLift()=>Run("cancel");

        static IEnumerator Run(string trial)
        {
            var frame=new GameObject("R5 isolated bench");
            Vector3 origin=new Vector3(20,20,20);
            Rigidbody Body(string name,Vector3 p,Vector3 size,bool dynamic)
            {
                var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name=name;go.transform.SetParent(frame.transform);
                go.transform.position=origin+p;go.transform.localScale=size;
                var body=go.AddComponent<Rigidbody>();body.isKinematic=!dynamic;
                body.mass=.08f; body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
                return body;
            }
            try
            {
                Body("Table",new Vector3(.32f,-.02f,0),new Vector3(.7f,.04f,.45f),false);
                var cup=new Vector3(.06f,.15f,.06f);
                var a=Body("A",new Vector3(.245f,.075f,0),cup,true);
                var b=Body("B",new Vector3(.344f,.075f,0),cup,true);
                var target=trial=="B"?b:a;var other=trial=="B"?a:b;
                var otherStart=other.position;
                var track=ArmTrack.Generate(trial);
                // Start on the recorded open pose. A swept move from an arbitrary
                // staging position can eject the cups before the first input.
                var initial=new Vector3(track[0].Tool.X,track[0].Tool.Y,0);
                var tool=Body("Tool",initial,Vector3.one*.01f,false);
                tool.GetComponent<Collider>().enabled=false;
                var pads=new[]{Body("Pad 1",initial-Vector3.forward*.055f,new Vector3(.03f,.06f,.01f),false),
                               Body("Pad 2",initial+Vector3.forward*.055f,new Vector3(.03f,.06f,.01f),false)};
                FixedJoint joint=null;
                bool lifted=false,gripped=false;
                var wait=new WaitForFixedUpdate();
                float aperture=.055f;
                var start=target.position;
                foreach(var p in track)
                {
                    var point=origin+new Vector3(p.Tool.X,p.Tool.Y,0);
                    tool.MovePosition(point);
                    if(!p.Grip && joint) { Object.Destroy(joint);joint=null; }
                    // A binary command starts a stroke. Limit pad travel to 2 mm per 20 ms sample.
                    aperture=Mathf.MoveTowards(aperture,p.Grip?.0348f:.055f,.002f);
                    for(int i=0;i<2;i++)
                        pads[i].MovePosition(point+Vector3.forward*((i*2-1)*aperture));
                    yield return wait;
                    if(p.Ms==0) Assert.Less(Vector3.Distance(start,target.position),.004f);
                    if(p.Grip && !joint)
                    {
                        bool BothTouch(Rigidbody item)
                        {
                            foreach(var pad in pads)
                            {
                                var near=pad.ClosestPointOnBounds(item.position);
                                var closest=item.GetComponent<Collider>().ClosestPoint(near);
                                if(Vector3.Distance(near,closest)>.001f)return false;
                            }
                            return true;
                        }
                        Assert.IsFalse(BothTouch(other),"wrong target");
                        if(BothTouch(target))
                        {
                            joint=target.gameObject.AddComponent<FixedJoint>();
                            joint.connectedBody=tool; joint.breakForce=25; gripped=true;
                        }
                    }
                    if(target.position.y-origin.y>.17f)lifted=true;
                    if(p.Phase=="supported_pause") Assert.IsNotNull(joint);
                }
                Assert.IsTrue(gripped && lifted,"missing grip or lift");
                Assert.Less(Vector3.Distance(otherStart,other.position),.004f);
                var goal=trial=="cancel"?new Vector3(.245f,.255f,0):new Vector3(.45f,.075f,0);
                Assert.Less(Vector3.Distance(target.position-origin,goal),.006f);
                Assert.Less(target.velocity.magnitude,.01f);
                Assert.AreEqual(trial=="cancel",joint!=null);
            }
            finally { Object.Destroy(frame); }
        }
    }
}
