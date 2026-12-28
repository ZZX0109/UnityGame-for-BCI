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
                // Spawn the kinematic pads at the first sample. Moving them from
                // an unrelated parking pose makes speculative CCD sweep through both cups.
                var home=new Vector3(track[0].Tool.X,track[0].Tool.Y,0);
                var tool=Body("Tool",home,Vector3.one*.01f,false);
                tool.GetComponent<Collider>().enabled=false;
                var pads=new[]{Body("Pad 1",home-Vector3.forward*.055f,new Vector3(.03f,.06f,.01f),false),
                               Body("Pad 2",home+Vector3.forward*.055f,new Vector3(.03f,.06f,.01f),false)};
                // The default 10 mm contact offset is thicker than an entire pad.
                // Match the 1 mm bilateral contact test, retaining physical collision.
                foreach(var body in new[]{a,b,pads[0],pads[1]})
                    body.GetComponent<Collider>().contactOffset=.0005f;
                FixedJoint joint=null;
                bool lifted=false,gripped=false;
                var wait=new WaitForFixedUpdate();
                foreach(var p in track)
                {
                    var point=origin+new Vector3(p.Tool.X,p.Tool.Y,0);
                    if(tool.position!=point) tool.MovePosition(point);
                    if(!p.Grip && joint) { Object.Destroy(joint);joint=null; }
                    for(int i=0;i<2;i++)
                    {
                        var pad=point+Vector3.forward*((i*2-1)*(p.Grip?(cup.z+.01f)*.5f:.055f));
                        if(pads[i].position!=pad) pads[i].MovePosition(pad);
                    }
                    yield return wait;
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
