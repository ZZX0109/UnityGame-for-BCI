using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        [UnityTest] public IEnumerator E50OriginalCupContract()
        {
            yield return LoadE50();
            WithTable((step,point,parked)=>{
                Assert.IsTrue(room.AtTable && room.Task.Docked && room.Cup.CanExit);
                step(Vector2.zero,false,Key.N);
                Assert.IsTrue(room.Choosing && room.Cup.Batch);
                room.ToggleTable();
                Assert.IsTrue(room.AtTable,"A pending choice prevents departure");
                step(Vector2.up,false,Key.W,6);
                Assert.IsFalse(room.Authorized);
                Assert.AreEqual(parked,axle.position);
                step(Vector2.zero,false,Key.Escape);
                Assert.IsFalse(room.AtTable || room.Choosing || room.Cup.Holding || room.Authorized);
                step(Vector2.up,false,count:5);
                Assert.AreEqual(parked,axle.position);
                room.FlushTrial();
                StringAssert.Contains(",table_exit,",ReadLog("events.csv"));
            });
        }

        // Scan only geometry. The stable brake and time predicates are assumed here.
        // No physics ticks, scoring or grab/placement events are injected for these poses.
        [UnityTest] public IEnumerator E50ParkingGeometry()
        {
            yield return LoadE50();
            WithTable((step,point,parked)=>{
                step(Vector2.zero,false,Key.N);
                Assert.IsTrue(room.Choosing && room.Cup.Batch);
                var rotation=axle.rotation;
                var cam=Camera.main;
                var pad=room.Cup.Pads[1];
                var pickup=room.Cup.Options[1].position;
                var rest=pad.position;rest.y=room.Cup.RestY(rest);
                var target=room.Task.Target;
                var rows=new System.Text.StringBuilder("dx_cm,dz_cm,dyaw_deg,tail_m,obstruction,dock_geometry,ray_hit,visible,available,pickup,rest,reach,completed\n");
                try
                {
                    for(int a=-10;a<=10;a+=5)
                    for(int z=10;z>=-10;z-=5)
                    for(int x=-10;x<=10;x+=5)
                    {
                        axle.SetPositionAndRotation(new Vector3(target.x+x*.01f,0,target.y+z*.01f),Quaternion.Euler(0,90+a,0));
                        Physics.SyncTransforms();
                        room.Guard.Move(axle,0,0,room.profile.sweepResolution);
                        room.Guard.ProjectDoor(axle,room.doorWidth,out float tail,out _);
                        bool dock=x*x+z*z<=100 && Mathf.Abs(a)<=10 && tail>0 && room.Guard.Hit==null;
                        var pixel=cam.WorldToScreenPoint(pad.position);
                        var ray=cam.ScreenPointToRay(pixel);
                        var hit=TableChoice.PadSurface(ray,out _);
                        bool visible=pixel.z>0 && cam.pixelRect.Contains(pixel) && hit==pad;
                        bool pick=room.Cup.Reachable(pickup,room.tableReachMetres);
                        bool put=room.Cup.Reachable(rest,room.tableReachMetres);
                        rows.AppendLine(System.FormattableString.Invariant($"{x},{z},{a},{tail:R},{room.Guard.Hit},{dock},{(hit?hit.name:"none")},{visible},{room.Cup.Available(2,true)},{pick},{put},{pick&&put},"));
                    }
                }
                finally
                {
                    axle.SetPositionAndRotation(parked,rotation);
                    Physics.SyncTransforms();
                }
                Assert.AreEqual(0,room.Cup.CompletedCount);
                if(!string.IsNullOrEmpty(evidence))
                {
                    Directory.CreateDirectory(evidence);
                    File.WriteAllText(Path.Combine(evidence,"parking.csv"),rows.ToString());
                }
                step(Vector2.zero,false,Key.Escape);
            });
        }
    }
}
