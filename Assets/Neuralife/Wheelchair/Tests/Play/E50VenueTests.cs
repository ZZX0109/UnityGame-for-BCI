using System.Collections;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        static readonly float[] TableHeights={.72f,.76f,.80f};

        [UnityTest] public IEnumerator E50SingleCupAtTableHeight([ValueSource(nameof(TableHeights))]float height)
        {
            // Instantiate the same room with the height specified BEFORE Awake.
            // No moving a target or the chair during the trial.
            Object.Destroy(room.gameObject);
            yield return null;
            var root=new GameObject("Table height fixture");
            root.SetActive(false);
            room=root.AddComponent<WheelchairIndoor>();
            room.profile=WheelchairProfile.E50Preview();
            room.profile.tableHeight=height;
            root.SetActive(true);
            axle=room.Axle;
            Assert.AreEqual(height,room.transform.Find("Table").GetComponent<Renderer>().bounds.max.y,.00001f);
            PhysicalCarryAndRedrive("placed");
            Assert.AreEqual(1,room.DeparturesAfterTable);
            if(!string.IsNullOrEmpty(evidence))
            {
                var dir=Path.Combine(evidence,"Venue","height-"+Mathf.RoundToInt(height*100));
                Directory.CreateDirectory(dir);
                foreach(var file in Directory.GetFiles(room.TrialFolder))
                    File.WriteAllText(Path.Combine(dir,Path.GetFileName(file)),ReadLog(Path.GetFileName(file)));
            }
        }

        [Test] public void E50RestaurantAisleAndReverse()
        {
            // Independent simulated floor, continuous signed input throughout.
            var origin=new Vector3(25,0,0);
            var venue=new GameObject("Aisle");
            venue.transform.position=origin;
            var chair=new GameObject("Axle").transform;
            chair.SetParent(venue.transform,false);
            void Obstacle(string label,Vector3 centre,Vector3 size)
            {
                var t=GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                t.SetParent(venue.transform,false); t.name=label;
                t.localPosition=centre;t.localScale=size;
            }
            var p=WheelchairProfile.E50Preview();
            var drive=new DifferentialDrive(p);
            var guard=new ChairCollisionGuard();
            E50Collision.Build(chair,guard,p);
            var trace=new StringBuilder("tick,raw_x,raw_y,correction_x,correction_y,v_m_s,yaw_left_rad_s,x_m,z_m,yaw_deg,applied\n");
            try
            {
                foreach(int side in new[]{-1,1})Obstacle("Aisle edge",new Vector3(side*.405f,.4f,1.4f),new Vector3(.05f,.8f,2));
                Obstacle("Dining table",new Vector3(1.8f,.73f,1.8f),new Vector3(1.5f,.06f,1));
                foreach(int x in new[]{-1,1})foreach(int z in new[]{-1,1})
                    Obstacle("Table leg",new Vector3(1.8f+x*.67f,.35f,1.8f+z*.42f),new Vector3(.06f,.7f,.06f));
                Physics.SyncTransforms();
                int tick=0;
                void Steps(Vector2 raw,int frames)
                {
                    for(int i=0;i<frames;i++)
                    {
                        drive.Tick(raw,true,0,tick==0,false,.02f);
                        float applied=guard.Move(chair,drive.Speed*.02f,-drive.Omega*.02f,p.sweepResolution);
                        var pos=chair.position-origin;
                        trace.AppendLine(System.FormattableString.Invariant($"{tick++},{raw.x},{raw.y},0,0,{drive.Speed:R},{drive.Omega:R},{pos.x:R},{pos.z:R},{chair.eulerAngles.y:R},{applied:R}"));
                        Assert.AreEqual(1,applied,guard.Hit);
                    }
                }
                Steps(Vector2.zero,1);
                for(int side=0;side<3;side++)
                {
                    Steps(Vector2.up,316);
                    Steps(Vector2.zero,40);
                    if(side==2)break;
                    Assert.Greater(chair.localPosition.z,3f);
                    Steps(Vector2.right,129);
                    Steps(Vector2.zero,12);
                }
                Assert.Greater(chair.localPosition.x,3);
                Assert.Less(chair.localPosition.z,.18f);
                var parked=chair.position;
                drive.Stop();
                Steps(Vector2.down,5);
                Assert.AreEqual(parked,chair.position);
                drive.Tick(Vector2.zero,true,0,true,false,.02f);
                Steps(Vector2.down,110);
                Steps(Vector2.zero,45);
                Assert.Greater(chair.position.z-parked.z,.3f);
            }
            finally
            {
                if(!string.IsNullOrEmpty(evidence))
                {
                    var dir=Directory.CreateDirectory(Path.Combine(evidence,"Venue"));
                    File.WriteAllText(Path.Combine(dir.FullName,"restaurant.csv"),trace.ToString());
                }
                Object.Destroy(venue);
            }
        }
    }
}
