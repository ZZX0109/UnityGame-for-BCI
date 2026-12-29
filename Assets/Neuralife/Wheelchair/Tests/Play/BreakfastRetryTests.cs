#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using GooseCove.Breakfast;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        // Same chair, camera and trial. An actual Escape edge is delivered through
        // the Input System fixture, never through a direct call to Cancel.
        [UnityTest]
        public IEnumerator LinkedBreakfastPairEscapeRetryReverse()
        {
            yield return LoadE50();
            Assert.True(BreakfastStation.Install(room.gameObject));
            Assert.True(BreakfastStation.Install(room.gameObject));
            var adapter = room.GetComponents<BreakfastStation>().Single();
            Assert.False(adapter.TryStart(3));
            var original = Physics.simulationMode;
            try
            {
                Physics.simulationMode = SimulationMode.Script;
                WithMouse(step =>
                {
                    DriveToTable(step, out var parked, false);
                    step(Vector2.zero, false);
                    room.enabled = true;
                    var eye = Camera.main;
                    var session = room.Current.session;
                    int priorEpoch = room.Current.epoch;
                    string firstLog = null;
                    BreakfastOrder firstGame = null;
                    for (int pass = 0; pass < 2; ++pass)
                    {
                        adapter.TestClockMs = BreakfastTable.Now + 1;
                        Assert.True(adapter.TryStart(3), $"entry {pass}");
                        Assert.False(adapter.TryStart(3));
                        var order = adapter.Order;
                        var game = order.Game;
                        Assert.AreEqual(Layout.Side, game.Layout);
                        Assert.AreEqual(Source.Synthetic, game.Input);
                        Assert.AreEqual(2, game.Goal);
                        Assert.Zero(game.Count);
                        Assert.AreEqual(Food.Cup, game.Target);
                        Assert.IsNull(game.Dock.Result);
                        Assert.AreEqual(session, order.RunId);
                        Assert.Greater(room.Current.epoch, priorEpoch);
                        priorEpoch = room.Current.epoch;
                        Assert.IsNotEmpty(order.LogPath);
                        Assert.AreNotEqual(firstLog, order.LogPath);
                        adapter.TestClockMs = BreakfastTable.Now + 1;
                        step(Vector2.zero, false);

                        void Observe(Point p, bool down = false, bool held = true, bool up = false)
                        {
                            Assert.True(room.AtTable && room.Current.driveLocked, adapter.Result.reason);
                            var pixel = eye.WorldToScreenPoint(order.transform.TransformPoint(
                                new Vector3(p.X, p.Y, p.Z) * .001f));
                            Assert.True(pixel.z > 0 && eye.pixelRect.Contains(pixel), $"Offscreen {pixel}");
                            adapter.TestClockMs += 20;
                            adapter.SamplePointer(pixel, down, held, up);
                            step(Vector2.zero, false);
                            if (room.AtTable) order.SendMessage("LateUpdate");
                            Assert.AreEqual(parked, axle.position);
                            Assert.False(room.Authorized);
                        }
                        void Deliver(Food food, Point p, int count)
                        {
                            Observe(p, true);
                            for (int i = 0; i < 16; ++i) Observe(p);
                            Assert.True(game.Lifted && game.Stable, game.Reason);
                            var target = game.Area(food);
                            Observe(target);
                            Assert.True(game.Inside, game.Reason);
                            Observe(target, false, false, true);
                            Assert.AreEqual(Step.Settling, game.State);
                            Assert.AreEqual(count, game.Count);
                            for (int i = 0; i < 32 && game.Count == count; ++i)
                                Observe(target, false, false);
                            Assert.AreEqual(count + 1, game.Count, game.Reason);
                        }

                        Deliver(Food.Cup, game.Cup.Up(85), 0);
                        Assert.True(room.AtTable && room.Current.driveLocked && adapter.Pending);
                        Assert.AreEqual(Food.Bread, game.Target);
                        Assert.IsNull(game.Dock.Result);

                        if (pass == 0)
                        {
                            firstGame = game;
                            firstLog = order.LogPath;
                            step(Vector2.zero, false, Key.Escape);
                            Assert.AreEqual(Step.Aborted, game.State);
                            Assert.AreEqual(1, game.Count);
                            Assert.AreEqual("aborted", adapter.Result.status);
                            Assert.AreEqual("interrupted", adapter.Result.reason);
                            Assert.AreEqual("aborted", game.Dock.Result.status);
                            Assert.False(room.AtTable || room.Authorized || adapter.Pending);
                            Assert.IsNull(adapter.Order);
                            Assert.False(adapter.TryStart(3), "Escape invalidates the previous parking sample");
                            Assert.IsFalse(room.Current.docked);
                            Assert.AreEqual(parked, axle.position);
                            step(Vector2.zero, false);
                            step(Vector2.zero, false, Key.Space);
                            for (int i = 0; i < 66 && !room.Current.docked; ++i)
                                step(Vector2.zero, false);
                            Assert.True(room.Current.fresh && room.Current.docked && !room.Authorized);
                            Assert.AreEqual(parked, axle.position);
                            continue;
                        }

                        Deliver(Food.Bread, game.Bread.Up(22), 1);
                        Assert.AreEqual(Step.Complete, game.State);
                        Assert.AreEqual("ended", game.Dock.Result.status);
                        Assert.AreEqual("completed", adapter.Result.status);
                        Assert.AreEqual(priorEpoch, adapter.Result.epoch);
                        Assert.AreEqual(1, firstGame.Count);
                        Assert.AreEqual(Step.Aborted, firstGame.State);
                        Assert.AreEqual("aborted", firstGame.Dock.Result.status);
                        Assert.False(room.AtTable || room.Authorized || adapter.Pending);
                        Assert.AreSame(eye, Camera.main);
                        Debug.Log($"[BreakfastRetry] session={session} cancel={firstLog} completed={order.LogPath} trial={room.TrialFolder}");
                    }

                    step(Vector2.up, false, count: 5);
                    Assert.False(room.Authorized);
                    Assert.AreEqual(parked, axle.position);
                    step(Vector2.zero);
                    Assert.True(room.Authorized);
                    step(Vector2.down, count: 25);
                    Assert.Greater(Vector3.Dot(parked - axle.position, axle.forward), .04f);
                    room.FlushTrial();
                    var rows = ReadLog("station-index.ndjson").Trim().Split('\n')
                        .Select(s => JsonUtility.FromJson<StationEvent>(s)).ToArray();
                    var events = rows.Where(r => r.kind != "locked").ToArray();
                    CollectionAssert.AreEqual(new[]{"enter", "cancel", "enter", "exit", "reauthorized", "first_motion"},
                        events.Select(r => r.kind).ToArray());
                    Assert.AreEqual("interrupted", events[1].reason);
                    Assert.AreEqual(events[0].epoch, events[1].epoch);
                    Assert.AreEqual(events[2].epoch, events[3].epoch);
                    Assert.Greater(events[2].epoch, events[1].epoch);
                    Assert.True(rows.Where(r => r.kind == "locked").All(r => r.driveLocked && r.axle == parked));
                }, true);
            }
            finally { Physics.simulationMode = original; }
        }
    }
}
#endif
