// GLM bilateral task suite EditMode acceptance (work order): for every
// task, one clean completion, one easy-to-misjudge failure, and one
// mid-air release -> reset -> switch-task cycle that asserts no grasp
// constraint or score leaks across tasks. The tests drive the same
// public seams the scene menu drives (TryGrab / Release / Follow /
// TickTask), with an injected fixed delta so pours and cap insertion
// are deterministic. Software simulation only.
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class BilateralTaskSuiteTests
    {
        BilateralTaskSuite _suite;
        const float Step = 0.02f;
        static readonly Vector3 Center = new Vector3(0.5f, 0.75f, 0.4f);

        [SetUp]
        public void SetUp()
        {
            var size = new Vector3(1.2f, 0.05f, 0.8f);
            _suite = new BilateralTaskSuite(() => Center, () => size,
                _ => { });
            _suite.BuildAll();
            _suite.SelectTask(BilateralTaskId.PourMilk);
            _suite.SimDeltaTime = Step;
        }

        [TearDown]
        public void TearDown()
        {
            _suite.DestroyAll();
        }

        // ---- helpers ------------------------------------------------

        /// <summary>DeskPoint as the suite computes it (world space).</summary>
        Vector3 Desk(float offsetX, float height, float frontOffsetZ)
        {
            var frontZ = Center.z - 0.4f;
            return new Vector3(Center.x + offsetX,
                Center.y + height, frontZ + frontOffsetZ);
        }

        void Tick(int frames = 1)
        {
            for (var i = 0; i < frames; i++)
                _suite.TickTask();
        }

        // ---- 1. pour milk -------------------------------------------

        [Test]
        public void PourMilk_CleanPour_ReachesTarget()
        {
            var cupPos = _suite.Cup.Position;
            Assert.IsTrue(_suite.TryGrab(SeatedHandSide.Right,
                _suite.Jug.Position + Vector3.up * 0.01f,
                out var grabbed));
            Assert.AreEqual(_suite.Jug, grabbed);

            // tilt past 55 deg with the jug mouth over the cup mouth
            var tilt = Quaternion.Euler(60f, 0f, 0f);
            _suite.Jug.Root.transform.rotation = tilt;
            _suite.Jug.Root.transform.position =
                cupPos - tilt * Vector3.up *
                (_suite.Jug.Root.transform.localScale.y);

            Tick(60); // 1.2 s * 0.22 L/s = 0.264 L >= half-cup window
            Assert.IsTrue(_suite.PourSuccess,
                "a steady tilted pour over the cup fills it: " +
                _suite.StatusLine);
            Assert.AreEqual(0f, _suite.MilkSpilledL, 1e-4f);
        }

        [Test]
        public void PourMilk_BelowTiltThreshold_StaysDry()
        {
            // easy to misjudge: a shallow tilt looks like pouring but
            // must not move any milk
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Jug.Position + Vector3.up * 0.01f, out _);
            _suite.Jug.Root.transform.rotation =
                Quaternion.Euler(40f, 0f, 0f);
            _suite.Jug.Root.transform.position =
                _suite.Cup.Position;
            Tick(60);
            Assert.AreEqual(0f, _suite.MilkInCupL, 1e-6f,
                "no milk leaves below the tilt threshold");
            Assert.IsFalse(_suite.PourSuccess);
        }

        [Test]
        public void PourMilk_MidPourRelease_Reset_Switch_NoLeaks()
        {
            var cupPos = _suite.Cup.Position;
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Jug.Position + Vector3.up * 0.01f, out _);
            var tilt = Quaternion.Euler(60f, 0f, 0f);
            _suite.Jug.Root.transform.rotation = tilt;
            _suite.Jug.Root.transform.position =
                cupPos - tilt * Vector3.up *
                (_suite.Jug.Root.transform.localScale.y);
            Tick(10);
            Assert.Greater(_suite.MilkInCupL, 0f, "some milk poured");

            // mid-air release, then reset, then switch task
            _suite.Release(SeatedHandSide.Right);
            Assert.IsFalse(_suite.Jug.Held, "release clears the hold");
            _suite.ResetTask();
            Assert.AreEqual(0f, _suite.MilkInCupL, 1e-6f,
                "reset empties the cup score");
            _suite.SelectTask(BilateralTaskId.CutPotato);
            Assert.IsFalse(_suite.Cup.Root.activeInHierarchy,
                "pour props are parked after the switch");
            Assert.IsFalse(_suite.Jug.Held || _suite.Cup.Held,
                "no grasp constraint leaks across tasks");
            Assert.AreEqual(0, _suite.SliceThicknessesM.Count,
                "the new task starts with a clean score");
        }

        // ---- 2. cut potato ------------------------------------------

        [Test]
        public void CutPotato_ThreePullThroughs_ThreeDistinctSlices()
        {
            _suite.SelectTask(BilateralTaskId.CutPotato);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Knife.Position + Vector3.up * 0.01f, out _);
            var potatoPos = _suite.Potato.Position;
            var knifeY = potatoPos.y - 0.02f;
            // three pull-throughs at three different CUT POSITIONS: the
            // lateral offset from the potato's LIVE centre decides the
            // thickness; each cut shifts the body, so aim at the live x
            var offsets = new[] { 0f, 0.02f, -0.02f };
            for (var slice = 0; slice < 3; slice++)
            {
                var x = _suite.Potato.Position.x + offsets[slice];
                _suite.Knife.Root.transform.position =
                    new Vector3(x, knifeY, potatoPos.z + 0.2f);
                Tick(1);
                // press down into the potato
                _suite.Knife.Root.transform.position =
                    new Vector3(x, knifeY, potatoPos.z);
                Tick(1);
                Assert.AreEqual(slice + 1, _suite.SliceThicknessesM.Count,
                    "one pull-through adds one slice: " +
                    _suite.StatusLine);
                // withdraw and clear the potato to re-arm the blade
                _suite.Knife.Root.transform.position =
                    new Vector3(x, knifeY, potatoPos.z + 0.3f);
                Tick(1);
                Assert.IsFalse(_suite.potatoArmed(),
                    "blade re-arms only after leaving the potato");
            }
            Assert.AreEqual(3, _suite.SliceThicknessesM.Count);
            Assert.IsTrue(_suite.SliceThicknessesM.All(t =>
                t >= BilateralTaskSuite.SliceMinM - 1e-5f &&
                t <= BilateralTaskSuite.SliceMaxM + 1e-5f));
            Assert.GreaterOrEqual(
                _suite.SliceThicknessesM.Distinct().Count(), 2,
                "the three thicknesses are not all identical");
        }

        [Test]
        public void CutPotato_BladeRestingInside_DoesNotRepeat()
        {
            _suite.SelectTask(BilateralTaskId.CutPotato);
            // easy to misjudge: a blade parked inside the potato (or a
            // back-edge brush) must not keep minting slices
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Knife.Position + Vector3.up * 0.01f, out _);
            var potatoPos = _suite.Potato.Position;
            _suite.Knife.Root.transform.position =
                new Vector3(potatoPos.x, potatoPos.y - 0.02f, potatoPos.z);
            Tick(1);
            Assert.AreEqual(1, _suite.SliceThicknessesM.Count);
            Tick(30); // blade stays inside the potato the whole time
            Assert.AreEqual(1, _suite.SliceThicknessesM.Count,
                "resting the blade inside never repeats a slice");
        }

        [Test]
        public void CutPotato_MidCutRelease_Reset_Switch_NoLeaks()
        {
            _suite.SelectTask(BilateralTaskId.CutPotato);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Knife.Position + Vector3.up * 0.01f, out _);
            var potatoPos = _suite.Potato.Position;
            _suite.Knife.Root.transform.position =
                new Vector3(potatoPos.x, potatoPos.y - 0.02f, potatoPos.z);
            Tick(1);
            _suite.Release(SeatedHandSide.Right);
            _suite.ResetTask();
            Assert.AreEqual(0, _suite.SliceThicknessesM.Count,
                "reset clears the slice score");
            _suite.SelectTask(BilateralTaskId.UnscrewLid);
            Assert.IsFalse(_suite.Knife.Root.activeInHierarchy);
            Assert.IsFalse(_suite.Knife.Held || _suite.Potato.Held,
                "no grasp constraint leaks across tasks");
            Assert.AreEqual(0f, _suite.LidTurnProgress, 1e-6f);
        }

        // ---- 3. unscrew lid -----------------------------------------

        [Test]
        public void UnscrewLid_ThreeTurnsThenLift_Opens()
        {
            _suite.SelectTask(BilateralTaskId.UnscrewLid);
            _suite.TryGrab(SeatedHandSide.Left,
                _suite.Jar.Position + Vector3.up * 0.01f, out _);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Lid.Position + Vector3.up * 0.01f, out _);
            var yaw = 0f;
            // the first tick only primes the yaw baseline, so 13
            // quarter-turns are needed to bank three full turns
            for (var i = 0; i < 13; i++)
            {
                yaw += 90f;
                _suite.Lid.Root.transform.rotation =
                    Quaternion.Euler(0f, yaw, 0f);
                Tick(1);
            }
            Assert.AreEqual(3f, _suite.LidTurnProgress, 0.02f,
                "twelve quarter-turns accumulate three turns | " +
                _suite.StatusLine + " | lidHeld=" + _suite.Lid.Held +
                " jarHeld=" + _suite.Jar.Held);
            // lift the lid clear of the jar
            _suite.Lid.Root.transform.position =
                _suite.Jar.Position + Vector3.up * 0.06f;
            Tick(1);
            Assert.IsTrue(_suite.LidLiftedOff,
                "three turns plus a lift opens the jar: " +
                _suite.StatusLine);
        }

        [Test]
        public void UnscrewLid_CarryingBothHandsTogether_NoProgress()
        {
            _suite.SelectTask(BilateralTaskId.UnscrewLid);
            // easy to misjudge: rotating jar+lid as one assembly must
            // not count as unscrewing
            _suite.TryGrab(SeatedHandSide.Left,
                _suite.Jar.Position + Vector3.up * 0.01f, out _);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Lid.Position + Vector3.up * 0.01f, out _);
            var yaw = 0f;
            for (var i = 0; i < 8; i++)
            {
                yaw += 90f;
                _suite.Jar.Root.transform.rotation =
                    Quaternion.Euler(0f, yaw, 0f);
                _suite.Lid.Root.transform.rotation =
                    Quaternion.Euler(0f, yaw, 0f);
                Tick(1);
            }
            Assert.AreEqual(0f, _suite.LidTurnProgress, 0.02f,
                "whole-assembly rotation nets zero relative turns: " +
                _suite.StatusLine);
            Assert.IsFalse(_suite.LidLiftedOff);
        }

        [Test]
        public void UnscrewLid_MidTwistRelease_Reset_Switch_NoLeaks()
        {
            _suite.SelectTask(BilateralTaskId.UnscrewLid);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Lid.Position + Vector3.up * 0.01f, out _);
            // quarter-turn steps avoid DeltaAngle's +/-180 boundary
            Tick(1); // prime the yaw baseline at 0 deg
            _suite.Lid.Root.transform.rotation =
                Quaternion.Euler(0f, 90f, 0f);
            Tick(1);
            _suite.Lid.Root.transform.rotation =
                Quaternion.Euler(0f, 180f, 0f);
            Tick(1);
            Assert.AreEqual(0.5f, _suite.LidTurnProgress, 0.02f);
            _suite.Release(SeatedHandSide.Right);
            _suite.ResetTask();
            Assert.AreEqual(0f, _suite.LidTurnProgress, 1e-6f,
                "reset re-seats the lid");
            _suite.SelectTask(BilateralTaskId.CapPen);
            Assert.IsFalse(_suite.Lid.Root.activeInHierarchy);
            Assert.IsFalse(_suite.Lid.Held || _suite.Jar.Held,
                "no grasp constraint leaks across tasks");
        }

        // ---- 4. cap the pen -----------------------------------------

        [Test]
        public void CapPen_AlignedApproach_SeatsTheCap()
        {
            _suite.SelectTask(BilateralTaskId.CapPen);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Pen.Position + Vector3.up * 0.01f, out _);
            _suite.TryGrab(SeatedHandSide.Left,
                _suite.Cap.Position + Vector3.up * 0.01f, out _);
            // pen tip towards the cap mouth, axes co-aligned
            var capPos = _suite.Cap.Position;
            _suite.Pen.Root.transform.position =
                capPos + new Vector3(0f, 0.03f, 0f);
            _suite.Cap.Root.transform.rotation =
                Quaternion.Euler(180f, 0f, 0f);
            Tick(60);
            Assert.IsTrue(_suite.CapSeated,
                "a co-axial approach seats the cap: " +
                _suite.StatusLine);
        }

        [Test]
        public void CapPen_SkewApproach_DoesNotInsert()
        {
            _suite.SelectTask(BilateralTaskId.CapPen);
            // easy to misjudge: close but skewed must not start filling
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Pen.Position + Vector3.up * 0.01f, out _);
            var capPos = _suite.Cap.Position;
            _suite.Pen.Root.transform.rotation =
                Quaternion.Euler(90f, 0f, 0f); // pen lying across
            _suite.Pen.Root.transform.position =
                capPos + new Vector3(0f, 0.02f, 0f);
            Tick(60);
            Assert.AreEqual(0f, _suite.CapInsertDepthM, 1e-6f,
                "a skewed pen never seats: " + _suite.StatusLine);
            Assert.IsFalse(_suite.CapSeated);
        }

        [Test]
        public void CapPen_HalfInBackOut_RetryThenReleaseSwitch()
        {
            _suite.SelectTask(BilateralTaskId.CapPen);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Pen.Position + Vector3.up * 0.01f, out _);
            var capPos = _suite.Cap.Position;
            // cap mouth flipped to face down, pen tip (0.07 below the
            // pen centre) sits 0.005 below the mouth — co-axial
            _suite.Cap.Root.transform.rotation =
                Quaternion.Euler(180f, 0f, 0f);
            _suite.Pen.Root.transform.position =
                capPos + new Vector3(0f, 0.09f, 0f);
            Tick(8);
            var partial = _suite.CapInsertDepthM;
            Assert.Greater(partial, 0f, "insertion started");

            // pull back out beyond the 0.05 m insertion window: depth
            // decays, retry stays possible
            _suite.Pen.Root.transform.position =
                capPos + new Vector3(0f, 0.20f, 0f);
            Tick(40);
            Assert.Less(_suite.CapInsertDepthM, partial,
                "backing out decays the insertion depth");
            Assert.IsFalse(_suite.CapSeated);

            _suite.Release(SeatedHandSide.Right);
            _suite.ResetTask();
            Assert.AreEqual(0f, _suite.CapInsertDepthM, 1e-6f);
            _suite.SelectTask(BilateralTaskId.CarryTray);
            Assert.IsFalse(_suite.Pen.Root.activeInHierarchy);
            Assert.IsFalse(_suite.Pen.Held || _suite.Cap.Held,
                "no grasp constraint leaks across tasks");
        }

        // ---- 5. carry the tray --------------------------------------

        [Test]
        public void CarryTray_SteadyCarry_Delivers()
        {
            _suite.SelectTask(BilateralTaskId.CarryTray);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Tray.Position + Vector3.up * 0.01f, out _);
            _suite.Tray.Root.transform.position =
                _suite.TrayTargetCenter + Vector3.up * 0.05f;
            Tick(1);
            Assert.IsTrue(_suite.TrayDelivered,
                "carrying the tray to the zone delivers the cup: " +
                _suite.StatusLine);
            Assert.IsFalse(_suite.TrayTiltedSpill);
            Assert.IsFalse(_suite.TrayDropped);
        }

        [Test]
        public void CarryTray_TiltedTray_SpillsAndSlides()
        {
            // easy to misjudge: a modest-looking height difference past
            // 25 deg spills — the tray pitch is now DRIVEN by the hands
            _suite.SelectTask(BilateralTaskId.CarryTray);
            _suite.TryGrab(SeatedHandSide.Left,
                _suite.Tray.Position + Vector3.up * 0.01f, out _);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Tray.Position + Vector3.up * 0.01f, out _);
            var cupBefore = _suite.CupOnTray.Position;
            _suite.Follow(SeatedHandSide.Left,
                _suite.Tray.Position, Quaternion.identity);
            _suite.Follow(SeatedHandSide.Right,
                _suite.Tray.Position + Vector3.up * 0.12f,
                Quaternion.identity);
            Tick(1);
            Assert.IsTrue(_suite.TrayTiltedSpill,
                "a ~26 deg two-hand tilt is a spill: " +
                _suite.StatusLine);
            Assert.Less(Vector3.Distance(_suite.CupOnTray.Position,
                    cupBefore),
                0.2f, "the cup slides but stays near the tray");
        }

        [Test]
        public void CarryTray_MidCarryRelease_Reset_Switch_NoLeaks()
        {
            _suite.SelectTask(BilateralTaskId.CarryTray);
            _suite.TryGrab(SeatedHandSide.Right,
                _suite.Tray.Position + Vector3.up * 0.01f, out _);
            _suite.Tray.Root.transform.position =
                _suite.TrayTargetCenter + Vector3.up * 0.05f;
            Tick(1);
            Assert.IsTrue(_suite.TrayDelivered);

            _suite.Release(SeatedHandSide.Right);
            Assert.IsFalse(_suite.Tray.Held);
            _suite.ResetTask();
            Assert.IsFalse(_suite.TrayDelivered,
                "reset re-arms the delivery");
            _suite.SelectTask(BilateralTaskId.PourMilk);
            Assert.IsFalse(_suite.Tray.Root.activeInHierarchy);
            Assert.IsFalse(_suite.Tray.Held || _suite.CupOnTray.Held,
                "no grasp constraint leaks across tasks");
            Assert.AreEqual(0f, _suite.MilkInCupL, 1e-6f,
                "scores do not leak across tasks");
        }

    // ---- r2 additions: live pour geometry, board re-positioning,
    // two-hand tray tilt -----------------------------------------------

    [Test]
    public void PourMilk_CupMovedAway_LevelStopsThenResumes()
    {
        // r2: the stream lands at the jug mouth projected onto the cup
        // rim plane; moving the cup stops the level, realigning resumes
        _suite.TryGrab(SeatedHandSide.Right,
            _suite.Jug.Position + Vector3.up * 0.01f, out _);
        var tilt = Quaternion.Euler(60f, 0f, 0f);
        _suite.Jug.Root.transform.rotation = tilt;
        // mouth directly over the cup mouth
        var cupPos = _suite.Cup.Position;
        _suite.Jug.Root.transform.position = cupPos -
            tilt * Vector3.up * _suite.Jug.Root.transform.localScale.y;
        Tick(10);
        Assert.Greater(_suite.MilkInCupL, 0f, "pouring started");

        // move the cup 0.3 m sideways: the level must freeze
        _suite.Cup.Root.transform.position += Vector3.right * 0.3f;
        Tick(10);
        var frozen = _suite.MilkInCupL;
        Assert.IsTrue(_suite.PourPausedMidway,
            "the paused flag is set while the cup is away");
        Tick(10);
        Assert.AreEqual(frozen, _suite.MilkInCupL, 1e-6f,
            "the level stops rising while the cup is away");

        // realign: the pour resumes from the same level
        _suite.Cup.Root.transform.position = cupPos;
        _suite.Jug.Root.transform.position = cupPos -
            tilt * Vector3.up * _suite.Jug.Root.transform.localScale.y;
        Tick(10);
        Assert.Greater(_suite.MilkInCupL, frozen,
            "the pour resumes after realignment");
    }

    [Test]
    public void CutPotato_SteadyingHandCarriesBoardAndPotato()
    {
        // r2: the left hand grips the BOARD and potato+board re-position
        // as one unit; the cut position decides the thickness
        _suite.SelectTask(BilateralTaskId.CutPotato);
        // grab the board EDGE, clear of the potato's expanded bounds
        Assert.IsTrue(_suite.TryGrab(SeatedHandSide.Left,
            _suite.Board.Position + new Vector3(0.08f, 0.01f, 0f),
            out var held));
        Assert.AreEqual(_suite.Board, held);
        var before = _suite.Potato.Position;
        _suite.Follow(SeatedHandSide.Left, before + Vector3.forward * 0.1f,
            Quaternion.identity);
        Assert.AreEqual(before.z + 0.1f, _suite.Potato.Position.z, 1e-4f,
            "the potato rides the board");
    }

    [Test]
    public void CarryTray_HeightDifferenceTiltsTray()
    {
        // r2: with both hands on the tray the height difference decides
        // the pitch — 0.12 m over the 0.24 m span is ~26.6 deg > 25 deg
        _suite.SelectTask(BilateralTaskId.CarryTray);
        _suite.TryGrab(SeatedHandSide.Left,
            _suite.Tray.Position + Vector3.up * 0.01f, out _);
        _suite.TryGrab(SeatedHandSide.Right,
            _suite.Tray.Position + Vector3.up * 0.01f, out _);
        Assert.IsTrue(_suite.TrayCarriedByBothHands,
            "the second grip registers");
        _suite.Follow(SeatedHandSide.Left, _suite.Tray.Position,
            Quaternion.identity);
        _suite.Follow(SeatedHandSide.Right,
            _suite.Tray.Position + Vector3.up * 0.12f,
            Quaternion.identity);
        Tick(1);
        var tilt = Vector3.Angle(_suite.Tray.Rotation * Vector3.up,
            Vector3.up);
        Assert.Greater(tilt, 20f,
            "a 0.12 m height difference tilts the tray ~26 deg");
        Assert.IsTrue(_suite.TrayTiltedSpill,
            "the tilt spills: " + _suite.StatusLine);
    }

    [Test]
    public void CarryTray_SingleHandTips_SecondGripResteadies()
    {
        // r2: one hand alone tips the tray 12 deg; the second hand can
        // re-grip and the tilt comes from the height difference again
        _suite.SelectTask(BilateralTaskId.CarryTray);
        _suite.TryGrab(SeatedHandSide.Right,
            _suite.Tray.Position + Vector3.up * 0.01f, out _);
        _suite.Follow(SeatedHandSide.Right, _suite.Tray.Position,
            Quaternion.identity);
        Tick(1);
        var tilt = Vector3.Angle(_suite.Tray.Rotation * Vector3.up,
            Vector3.up);
        Assert.AreEqual(12f, tilt, 1f,
            "a single-hand carry tips 12 deg");
        Assert.IsFalse(_suite.TrayTiltedSpill,
            "12 deg is below the 25 deg spill threshold");

        // the left hand re-grips: two-hand carry, level again
        _suite.TryGrab(SeatedHandSide.Left,
            _suite.Tray.Position + Vector3.up * 0.01f, out _);
        _suite.Follow(SeatedHandSide.Left, _suite.Tray.Position,
            Quaternion.identity);
        _suite.Follow(SeatedHandSide.Right, _suite.Tray.Position,
            Quaternion.identity);
        Tick(1);
        Assert.IsTrue(_suite.TrayCarriedByBothHands,
            "the re-grip steadies the tray");
        tilt = Vector3.Angle(_suite.Tray.Rotation * Vector3.up,
            Vector3.up);
        Assert.Less(tilt, 1f, "a level two-hand carry is flat");
    }

    // ---- r3 additions: capped pen rides as one unit, milk level ----

    [Test]
    public void CapPen_SeatedCap_RidesPenAsOneUnit()
    {
        // seat the cap with the standard co-axial approach
        _suite.SelectTask(BilateralTaskId.CapPen);
        _suite.TryGrab(SeatedHandSide.Right,
            _suite.Pen.Position + Vector3.up * 0.01f, out _);
        _suite.TryGrab(SeatedHandSide.Left,
            _suite.Cap.Position + Vector3.up * 0.01f, out _);
        var capPos = _suite.Cap.Position;
        _suite.Cap.Root.transform.rotation =
            Quaternion.Euler(180f, 0f, 0f);
        _suite.Pen.Root.transform.position =
            capPos + new Vector3(0f, 0.03f, 0f);
        Tick(60);
        Assert.IsTrue(_suite.CapSeated);

        // release both, then the other hand takes the whole pen
        _suite.Release(SeatedHandSide.Right);
        _suite.Release(SeatedHandSide.Left);
        Tick(1);
        var glued = _suite.Cap.Position;
        Assert.Less(Vector3.Distance(glued, _suite.Pen.Position),
            0.12f, "the cap sits on the pen tip");
        Assert.IsTrue(_suite.TryGrab(SeatedHandSide.Right,
            _suite.Pen.Position + Vector3.up * 0.01f, out _));
        _suite.Pen.Root.transform.position += Vector3.forward * 0.2f;
        Tick(1);
        Assert.IsTrue(_suite.CapSeated,
            "carrying the pen keeps the cap seated");
        Assert.AreEqual(glued.z + 0.2f, _suite.Cap.Position.z, 1e-3f,
            "the cap rides with the pen — one unit");
        Assert.AreEqual(_suite.Pen.Position.x, _suite.Cap.Position.x,
            1e-3f);
    }

    [Test]
    public void PourMilk_MilkVisualTracksFillLevel()
    {
        // the graduated cup shows the live level: after a pour the
        // surface node's scale reflects the fraction, reset empties it
        var level = _suite.MilkLevel.transform;
        Assert.AreEqual(0.001f, level.localScale.y, 1e-4f,
            "an empty cup shows no milk");
        _suite.TryGrab(SeatedHandSide.Right,
            _suite.Jug.Position + Vector3.up * 0.01f, out _);
        var tilt = Quaternion.Euler(60f, 0f, 0f);
        _suite.Jug.Root.transform.rotation = tilt;
        var cupPos = _suite.Cup.Position;
        _suite.Jug.Root.transform.position = cupPos -
            tilt * Vector3.up * _suite.Jug.Root.transform.localScale.y;
        Tick(60);
        Assert.AreEqual(_suite.MilkInCupL / BilateralTaskSuite.CupCapacityL,
            level.localPosition.y + 1f, 0.02f,
            "the milk surface tracks the fill fraction");
        _suite.ResetTask();
        Assert.AreEqual(0.001f, level.localScale.y, 1e-4f,
            "reset empties the visual level");
    }
    }

    internal static class BilateralTestAccessors
    {
        public static bool potatoArmed(this BilateralTaskSuite suite)
        {
            // the private re-arm flag is observable through the status
            // line the suite prints while the blade sits over the potato
            return suite.StatusLine.Contains("finish the pull-through");
        }
    }
}
