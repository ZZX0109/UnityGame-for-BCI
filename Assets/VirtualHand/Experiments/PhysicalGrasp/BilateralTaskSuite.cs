// GLM bilateral task suite (H18-106 follow-on work order, 2026-12-11):
// five bimanual ADL tasks on the accepted PhysicalGraspLab manual desk,
// switched through an in-scene menu. Everything reuses the accepted
// chain — the ManualGraspDesk dual-arm rig, its table geometry and its
// grasp feedback — and only adds task-owned props and scoring decided
// by the actual manipulation. A player may pause, adjust and retry at
// any time. Software simulation only — no patient measurement and no
// clinical claim.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public enum BilateralTaskId
    {
        PourMilk = 0,
        CutPotato = 1,
        UnscrewLid = 2,
        CapPen = 3,
        CarryTray = 4,
    }

    /// <summary>One prop the suite instantiates on the desk. Held props
    /// follow the hand kinematically; released props fall freely.</summary>
    public class BilateralProp
    {
        public string Name;
        public GameObject Root;
        public Rigidbody Body;
        public Collider Collider;
        /// <summary>World-space collider size recorded at build time;
        /// EditMode has no physics refresh, so bounds are computed
        /// from this instead of Collider.bounds.</summary>
        public Vector3 Size;
        public bool Held;
        public SeatedHandSide? Holder;
        /// <summary>Second grip for two-hand carries (the tray).</summary>
        public SeatedHandSide? SecondHolder;

        public Vector3 Position => Root.transform.position;
        public Quaternion Rotation => Root.transform.rotation;

        public void SetHeld(SeatedHandSide? side)
        {
            Holder = side;
            Held = side.HasValue;
            if (!Held) SecondHolder = null;
            if (Body == null) return;
            Body.isKinematic = Held;
            if (!Held)
            {
                Body.velocity = Vector3.zero;
                Body.angularVelocity = Vector3.zero;
            }
        }
    }

    /// <summary>The five-task bimanual suite. One instance drives all
    /// tasks; the menu selects the active one and reset/retry is free.
    /// Scoring is decided by the actual manipulation only.</summary>
    public sealed class BilateralTaskSuite
    {
        // ---- shared desk constants (metres, litres) ----
        public const float PourFlowRateLPerSecond = 0.22f;
        public const float JugCapacityL = 1.0f;
        public const float CupCapacityL = 0.5f;
        public const float TargetFillFraction = 0.5f;
        public const float SuccessHalfWindowL = 0.05f; // ±0.05 L of target
        public const float PourTiltThresholdDeg = 55f;
        public const float SliceMinM = 0.006f;
        public const float SliceMaxM = 0.024f;
        public const float LidRequiredTurns = 3f;
        public const float CapInsertRequiredM = 0.024f;
        public const float TraySpillTiltDeg = 25f;

        readonly Func<Vector3> _deskCenter;
        readonly Func<Vector3> _deskSize;
        readonly Action<string> _log;

        public BilateralTaskId ActiveTask { get; private set; } =
            BilateralTaskId.PourMilk;

        // ---- task 1: pour milk ----
        public BilateralProp Cup;
        public BilateralProp Jug;
        /// <summary>Visual milk surface inside the cup (child of the cup
        /// root; scale tracks the fill fraction).</summary>
        public GameObject MilkLevel;
        public float MilkInCupL;
        public float MilkSpilledL;
        /// <summary>True when a pour was interrupted mid-fill: the jug
        /// left the cup mouth while the cup was below the target.</summary>
        public bool PourPausedMidway;
        public bool PourSuccess;

        // ---- task 2: cut potato ----
        public BilateralProp Potato;
        public BilateralProp Knife;
        /// <summary>Cutting board the potato rests on; the left hand
        /// grips it to re-position potato+board as one unit.</summary>
        public BilateralProp Board;
        public List<float> SliceThicknessesM = new List<float>();
        bool _knifeWasOverPotato;

        // ---- task 3: unscrew lid ----
        public BilateralProp Jar;
        public BilateralProp Lid;
        public float LidTurnProgress; // cumulative signed turns
        public bool LidLiftedOff;
        float? _lidLastYaw;
        float _jarLastYaw;

        // ---- task 4: cap the pen ----
        public BilateralProp Pen;
        public BilateralProp Cap;
        public float CapInsertDepthM;
        public bool CapSeated;

        // ---- task 5: carry tray ----
        public BilateralProp Tray;
        public BilateralProp CupOnTray;
        public Vector3 TrayTargetCenter;
        public float TrayTargetRadiusM = 0.09f;
        /// <summary>Grip-to-grip span used to map a two-hand height
        /// difference onto a tray pitch angle.</summary>
        public float TraySpanM = 0.24f;
        public bool TrayTiltedSpill;
        public bool TrayDropped;
        public bool TrayDelivered;
        /// <summary>Both hands on the tray: true after the second grip
        /// lands, false again once either hand releases.</summary>
        public bool TrayCarriedByBothHands { get; private set; }

        public string StatusLine { get; private set; } = string.Empty;

        /// <summary>Seconds per TickTask step. Negative = the real
        /// Time.deltaTime; tests inject a fixed step so EditMode runs
        /// are deterministic.</summary>
        public float SimDeltaTime = -1f;

        float Delta() =>
            SimDeltaTime >= 0f ? SimDeltaTime : Time.deltaTime;

        public BilateralTaskSuite(Func<Vector3> deskCenter,
            Func<Vector3> deskSize, Action<string> log)
        {
            _deskCenter = deskCenter;
            _deskSize = deskSize;
            _log = log ?? (_ => { });
        }

        /// <summary>Desk-relative point: x is left/right across the
        /// desk, z is distance from the front edge, y is height above
        /// the tabletop.</summary>
        Vector3 DeskPoint(float offsetX, float heightAboveTop,
            float frontOffsetZ)
        {
            var size = _deskSize();
            var frontZ = _deskCenter().z - size.z * 0.5f;
            // left(-x) to right(+x) across the table; the caller passes
            // offsets already oriented for a front-seated player
            return new Vector3(_deskCenter().x + offsetX,
                _deskCenter().y - size.y * 0.5f + heightAboveTop,
                frontZ + frontOffsetZ);
        }

        /// <summary>Builds the five tasks' props on the desk.</summary>
        public void BuildAll()
        {
            Cup = MakeProp("Bilateral Cup", PrimitiveType.Cylinder,
                new Vector3(0.075f, 0.05f, 0.075f),
                DeskPoint(-0.14f, 0.05f, 0.24f),
                new Color(0.85f, 0.93f, 1f, 0.55f));
            BuildMilkVisual();
            Jug = MakeProp("Bilateral MilkJug", PrimitiveType.Cylinder,
                new Vector3(0.09f, 0.0375f, 0.09f),
                DeskPoint(0.16f, 0.0375f, 0.26f),
                new Color(0.95f, 0.95f, 0.98f));
            Potato = MakeProp("Bilateral Potato", PrimitiveType.Sphere,
                Vector3.one * 0.0325f,
                DeskPoint(-0.13f, 0.0325f, 0.14f),
                new Color(0.76f, 0.55f, 0.25f));
            Board = MakeProp("Bilateral Board", PrimitiveType.Cube,
                new Vector3(0.22f, 0.008f, 0.14f),
                DeskPoint(-0.13f, 0.004f, 0.14f),
                new Color(0.88f, 0.83f, 0.72f));
            Board.Body.isKinematic = true;
            Knife = MakeProp("Bilateral Knife", PrimitiveType.Cube,
                new Vector3(0.012f, 0.03f, 0.16f),
                DeskPoint(0.15f, 0.015f, 0.14f),
                new Color(0.82f, 0.84f, 0.88f));
            Jar = MakeProp("Bilateral Jar", PrimitiveType.Cylinder,
                new Vector3(0.088f, 0.055f, 0.088f),
                DeskPoint(-0.14f, 0.055f, 0.24f),
                new Color(0.55f, 0.75f, 0.6f));
            Lid = MakeProp("Bilateral JarLid", PrimitiveType.Cylinder,
                new Vector3(0.05f, 0.007f, 0.05f),
                DeskPoint(-0.14f, 0.117f, 0.24f),
                new Color(0.85f, 0.6f, 0.2f));
            Pen = MakeProp("Bilateral Pen", PrimitiveType.Cylinder,
                new Vector3(0.012f, 0.07f, 0.012f),
                DeskPoint(0.15f, 0.07f, 0.24f),
                new Color(0.2f, 0.2f, 0.75f));
            Cap = MakeProp("Bilateral PenCap", PrimitiveType.Cylinder,
                new Vector3(0.016f, 0.025f, 0.016f),
                DeskPoint(-0.15f, 0.025f, 0.24f),
                new Color(0.15f, 0.15f, 0.55f));
            Tray = MakeProp("Bilateral Tray", PrimitiveType.Cube,
                new Vector3(0.26f, 0.012f, 0.18f),
                DeskPoint(0f, 0.006f, 0.12f),
                new Color(0.65f, 0.5f, 0.35f));
            CupOnTray = MakeProp("Bilateral TrayCup", PrimitiveType.Cylinder,
                new Vector3(0.06f, 0.045f, 0.06f),
                DeskPoint(0f, 0.06f, 0.12f),
                new Color(0.9f, 0.9f, 0.95f));
            TrayTargetCenter = DeskPoint(0f, 0f, 0.20f);
        }

        /// <summary>Makes one prop primitive. Cylinder/sphere scale
        /// semantics: cylinders are 1 m x 2 m at scale 1 (so y is half
        /// the wanted height), spheres are 1 m at scale 1.</summary>
        BilateralProp MakeProp(string name, PrimitiveType shape,
            Vector3 scale, Vector3 position, Color color)
        {
            var root = GameObject.CreatePrimitive(shape);
            root.name = name;
            root.transform.localScale = scale;
            root.transform.position = position;
            // renderer.material instantiates in EditMode (log error),
            // so only tint while playing
            if (Application.isPlaying)
                root.GetComponent<Renderer>().material.color = color;
            var body = root.AddComponent<Rigidbody>();
            body.mass = 0.12f;
            // cylinders are 1x2x1 at scale 1; cubes/spheres are 1^3
            var size = shape == PrimitiveType.Cylinder
                ? new Vector3(scale.x, scale.y * 2f, scale.z)
                : scale;
            return new BilateralProp
            {
                Name = name,
                Root = root,
                Body = body,
                Collider = root.GetComponent<Collider>(),
                Size = size,
            };
        }

        /// <summary>World-space bounds of a prop. EditMode has no
        /// physics tick to refresh Collider.bounds after reactivation,
        /// so outside Play mode the bounds come from the recorded
        /// size plus the live transform.</summary>
        Bounds PropBounds(BilateralProp prop)
        {
            if (Application.isPlaying && prop.Collider != null)
                return prop.Collider.bounds;
            return new Bounds(prop.Position, prop.Size);
        }

        /// <summary>Builds the milk surface visual and the target-level
        /// graduation mark as children of the cup. No collider, no body
        /// — pure display; dies with the cup root.</summary>
        void BuildMilkVisual()
        {
            MilkLevel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            MilkLevel.name = "Bilateral MilkLevel";
            var col = MilkLevel.GetComponent<Collider>();
            if (Application.isPlaying) UnityEngine.Object.Destroy(col);
            else UnityEngine.Object.DestroyImmediate(col);
            var body = MilkLevel.GetComponent<Rigidbody>();
            if (body != null) UnityEngine.Object.DestroyImmediate(body);
            MilkLevel.transform.SetParent(Cup.Root.transform, false);
            MilkLevel.transform.localPosition = Vector3.zero;
            MilkLevel.transform.localScale = new Vector3(0.9f, 0.001f,
                0.9f);
            Tint(MilkLevel.GetComponent<Renderer>(),
                new Color(0.97f, 0.97f, 0.99f));

            // graduation mark: a thin ring at the target fill level so
            // the player can see when to stop pouring
            var mark = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            mark.name = "Bilateral TargetMark";
            col = mark.GetComponent<Collider>();
            if (Application.isPlaying) UnityEngine.Object.Destroy(col);
            else UnityEngine.Object.DestroyImmediate(col);
            mark.transform.SetParent(Cup.Root.transform, false);
            // target fill = TargetFillFraction of the cup = local y at
            // (TargetFillFraction*2 - 1) in cylinder-local units
            mark.transform.localPosition = new Vector3(0f,
                TargetFillFraction * 2f - 1f, 0f);
            mark.transform.localScale = new Vector3(1.02f, 0.01f, 1.02f);
            Tint(mark.GetComponent<Renderer>(), new Color(1f, 0.9f, 0.3f));
        }

        /// <summary>Play mode tints an instantiated material; EditMode
        /// must not instantiate (log error), so it skips the tint.</summary>
        static void Tint(Renderer renderer, Color color)
        {
            if (!Application.isPlaying) return;
            renderer.material.color = color;
        }

        /// <summary>Scales the milk surface to the live fill fraction
        /// (local: cylinder height 2 = cup height in parent units).</summary>
        void UpdateMilkVisual()
        {
            if (MilkLevel == null) return;
            var fraction = Mathf.Clamp01(MilkInCupL / CupCapacityL);
            MilkLevel.transform.localScale = new Vector3(0.9f,
                Mathf.Max(fraction, 0.001f), 0.9f);
            MilkLevel.transform.localPosition = new Vector3(0f,
                -1f + fraction, 0f);
        }

        /// <summary>Destroys every prop root (menu stop / desk teardown).
        /// EditMode teardown requires DestroyImmediate.</summary>
        public void DestroyAll()
        {
            foreach (BilateralTaskId task in Enum.GetValues(
                         typeof(BilateralTaskId)))
                foreach (var prop in PropsFor(task))
                    if (prop.Root != null)
                        UnityEngine.Object.DestroyImmediate(prop.Root);
        }

        public void SelectTask(BilateralTaskId id)
        {
            ActiveTask = id;
            // props outside the active task are parked disabled so no
            // stale collider interferes with the current task
            SetActive(BilateralTaskId.PourMilk, Cup, Jug);
            SetActive(BilateralTaskId.CutPotato, Potato, Knife, Board);
            SetActive(BilateralTaskId.UnscrewLid, Jar, Lid);
            SetActive(BilateralTaskId.CapPen, Pen, Cap);
            SetActive(BilateralTaskId.CarryTray, Tray, CupOnTray);
            ResetTask();
        }

        void SetActive(BilateralTaskId task, params BilateralProp[] props)
        {
            bool on = ActiveTask == task;
            foreach (var prop in props)
            {
                prop.Root.SetActive(on);
                prop.SetHeld(null);
            }
        }

        public void ResetTask()
        {
            switch (ActiveTask)
            {
                case BilateralTaskId.PourMilk:
                    MilkInCupL = 0f;
                    MilkSpilledL = 0f;
                    PourPausedMidway = false;
                    PourSuccess = false;
                    if (MilkLevel != null)
                        MilkLevel.transform.localScale = new Vector3(
                            0.9f, 0.001f, 0.9f);
                    Cup.Root.transform.position =
                        DeskPoint(-0.14f, 0.05f, 0.24f);
                    Jug.Root.transform.position =
                        DeskPoint(0.16f, 0.0375f, 0.26f);
                    break;
                case BilateralTaskId.CutPotato:
                    SliceThicknessesM.Clear();
                    _knifeWasOverPotato = false;
                    Potato.Root.transform.position =
                        DeskPoint(-0.13f, 0.0325f, 0.14f);
                    Knife.Root.transform.position =
                        DeskPoint(0.15f, 0.015f, 0.14f);
                    Board.Root.transform.position =
                        DeskPoint(-0.13f, 0.004f, 0.14f);
                    break;
                case BilateralTaskId.UnscrewLid:
                    LidTurnProgress = 0f;
                    LidLiftedOff = false;
                    _lidLastYaw = null;
                    Jar.Root.transform.position =
                        DeskPoint(-0.14f, 0.055f, 0.24f);
                    Lid.Root.transform.position =
                        DeskPoint(-0.14f, 0.117f, 0.24f);
                    break;
                case BilateralTaskId.CapPen:
                    CapInsertDepthM = 0f;
                    CapSeated = false;
                    Pen.Root.transform.position =
                        DeskPoint(0.15f, 0.07f, 0.24f);
                    Cap.Root.transform.position =
                        DeskPoint(-0.15f, 0.025f, 0.24f);
                    break;
                case BilateralTaskId.CarryTray:
                    TrayTiltedSpill = false;
                    TrayDropped = false;
                    TrayDelivered = false;
                    Tray.Root.transform.position =
                        DeskPoint(0f, 0.006f, 0.12f);
                    CupOnTray.Root.transform.position =
                        DeskPoint(0f, 0.06f, 0.12f);
                    break;
            }
            foreach (var prop in PropsFor(ActiveTask))
                prop.SetHeld(null);
            StatusLine = ActiveTask + " reset";
        }

        IEnumerable<BilateralProp> PropsFor(BilateralTaskId id)
        {
            switch (id)
            {
                case BilateralTaskId.PourMilk:
                    yield return Cup; yield return Jug;
                    break;
                case BilateralTaskId.CutPotato:
                    yield return Potato; yield return Knife;
                    yield return Board;
                    break;
                case BilateralTaskId.UnscrewLid:
                    yield return Jar; yield return Lid;
                    break;
                case BilateralTaskId.CapPen:
                    yield return Pen; yield return Cap;
                    break;
                case BilateralTaskId.CarryTray:
                    yield return Tray; yield return CupOnTray;
                    break;
            }
        }

        /// <summary>Grabs a prop into a hand. The hand position decides
        /// which prop is taken; results are decided by the actual
        /// manipulation.</summary>
        public bool TryGrab(SeatedHandSide side, Vector3 handPosition,
            out BilateralProp grabbed)
        {
            grabbed = null;
            foreach (var prop in PropsFor(ActiveTask))
            {
                // already held by the OTHER hand? the tray accepts a
                // second grip (two-hand carry); anything else stays put
                if (prop.Held)
                {
                    if (prop == Tray && prop.SecondHolder == null)
                    {
                        prop.SecondHolder = side;
                        TrayCarriedByBothHands = true;
                        grabbed = prop;
                        _log(side + " second-grips " + prop.Name);
                        return true;
                    }
                    continue;
                }
                if (!prop.Root.activeInHierarchy) continue;
                var bounds = PropBounds(prop);
                bounds.Expand(0.03f);
                if (!bounds.Contains(handPosition)) continue;
                prop.SetHeld(side);
                grabbed = prop;
                _log(side + " grabbed " + prop.Name);
                return true;
            }
            return false;
        }

        public void Release(SeatedHandSide side)
        {
            foreach (var prop in PropsFor(ActiveTask))
                if (prop.Held && prop.Holder == side)
                {
                    prop.SetHeld(null);
                    if (prop == Tray)
                        TrayCarriedByBothHands = false;
                    _log(side + " released " + prop.Name);
                }
                else if (prop.SecondHolder == side)
                {
                    // one hand of a two-hand carry lets go
                    prop.SecondHolder = null;
                    TrayCarriedByBothHands = false;
                    _log(side + " released its tray grip");
                }
        }

        /// <summary>Moves whichever prop this hand holds to the hand.</summary>
        public void Follow(SeatedHandSide side, Vector3 handPosition,
            Quaternion handRotation)
        {
            // two-hand tray carry: the tray rides the MIDPOINT of the
            // grips, so either hand's motion moves it co-operatively
            if (ActiveTask == BilateralTaskId.CarryTray &&
                TrayCarriedByBothHands &&
                _leftHandPos.HasValue && _rightHandPos.HasValue)
            {
                Tray.Root.transform.position =
                    (_leftHandPos.Value + _rightHandPos.Value) * 0.5f +
                    Vector3.up * 0.02f;
                return;
            }
            foreach (var prop in PropsFor(ActiveTask))
                if (prop.Held && prop.Holder == side)
                    prop.Root.transform.position = handPosition;
            // the steadying hand carries the potato WITH the board:
            // board and potato move as one re-positionable unit
            if (ActiveTask == BilateralTaskId.CutPotato &&
                Board.Held && Board.Holder == side && !Potato.Held)
                Potato.Root.transform.position = Board.Position +
                    Vector3.up * (Board.Size.y * 0.5f +
                        Potato.Size.y * 0.5f);
            // remember each hand's position for the tray tilt model
            if (side == SeatedHandSide.Left) _leftHandPos = handPosition;
            else _rightHandPos = handPosition;
        }
        Vector3? _leftHandPos;
        Vector3? _rightHandPos;

        /// <summary>Runs the active task's physics/scoring tick once
        /// per frame, after both hands have followed.</summary>
        public void TickTask()
        {
            switch (ActiveTask)
            {
                case BilateralTaskId.PourMilk:
                    TickPourMilk();
                    break;
                case BilateralTaskId.CutPotato:
                    TickCutPotato();
                    break;
                case BilateralTaskId.UnscrewLid:
                    TickUnscrewLid();
                    break;
                case BilateralTaskId.CapPen:
                    TickCapPen();
                    break;
                case BilateralTaskId.CarryTray:
                    TickCarryTray();
                    break;
            }
        }

        void TickPourMilk()
        {
            UpdateMilkVisual();
            var litres = (MilkInCupL).ToString("0.00",
                CultureInfo.InvariantCulture);
            if (PourSuccess)
            {
                StatusLine = "poured " + litres + " L — done";
                return;
            }
            if (!Jug.Held)
            {
                // jug resting: flow stops, the cup level stops rising
                StatusLine = "cup " + litres + " / target " +
                    (TargetFillFraction * CupCapacityL).ToString("0.00",
                        CultureInfo.InvariantCulture) + " L" +
                    (MilkSpilledL > 0f
                        ? " spilled " + MilkSpilledL.ToString("0.00",
                            CultureInfo.InvariantCulture) + " L"
                        : string.Empty);
                return;
            }
            var tilt = Vector3.Angle(Jug.Rotation * Vector3.up, Vector3.up);
            if (tilt < PourTiltThresholdDeg)
            {
                StatusLine = "tilt the jug past " + PourTiltThresholdDeg +
                    " deg to pour (" + tilt.ToString("0",
                    CultureInfo.InvariantCulture) + " deg)";
                return;
            }
            // the stream leaves at the jug MOUTH and falls straight down;
            // the landing point is the mouth projected onto the cup's
            // rim plane. Inside the cup rim radius it lands, anywhere
            // else it spills — decided by the live positions of both.
            var cupTop = Cup.Position + Vector3.up *
                (Cup.Size.y * 0.5f);
            var jugMouth = Jug.Position + Jug.Rotation * Vector3.up *
                (Jug.Root.transform.localScale.y);
            var landing = new Vector3(jugMouth.x, cupTop.y, jugMouth.z);
            var rimRadius = Cup.Size.x * 0.5f;
            var miss = Vector3.Distance(landing, cupTop);
            if (miss > rimRadius)
            {
                if (MilkInCupL > 0f && MilkInCupL <
                    TargetFillFraction * CupCapacityL)
                    PourPausedMidway = true;
                StatusLine = "stream lands " +
                    (miss * 1000f).ToString("0", CultureInfo.InvariantCulture) +
                    " mm off the cup — realign to continue";
                return;
            }
            var gained = PourFlowRateLPerSecond * Delta();
            if (MilkInCupL < CupCapacityL)
                MilkInCupL = Mathf.Min(CupCapacityL, MilkInCupL + gained);
            if (MilkInCupL >= CupCapacityL)
            {
                // overfull: everything past the rim spills
                MilkSpilledL += PourFlowRateLPerSecond * Delta();
            }
            var target = TargetFillFraction * CupCapacityL;
            if (MilkInCupL >= target - SuccessHalfWindowL)
                PourSuccess = true;
            StatusLine = "pouring... cup " + litres + " / " +
                target.ToString("0.00", CultureInfo.InvariantCulture) + " L";
        }

        void TickCutPotato()
        {
            if (SliceThicknessesM.Count >= 3)
            {
                StatusLine = "3 slices of 0.006-0.024 m — done";
                return;
            }
            var potatoBounds = PropBounds(Potato);
            potatoBounds.Expand(0.004f);
            var knifeBounds = PropBounds(Knife);
            if (!potatoBounds.Intersects(knifeBounds))
            {
                // a blade that leaves the potato re-arms the next cut
                _knifeWasOverPotato = false;
                StatusLine = "slice " + SliceThicknessesM.Count +
                    " of 3; pull the knife through";
                return;
            }
            // one valid cut: the blade must enter from above, pass
            // through and leave the potato. A blade resting inside or
            // a back-edge touch never repeats a slice.
            var enteredFromAbove = knifeBounds.min.y < potatoBounds.max.y &&
                                   knifeBounds.center.y <
                                   potatoBounds.center.y;
            if (!enteredFromAbove)
            {
                StatusLine = "approach from above to slice";
                return;
            }
            if (_knifeWasOverPotato)
            {
                StatusLine = "finish the pull-through before the next slice";
                return;
            }
            _knifeWasOverPotato = true;
            // the cut POSITION decides the thickness: the blade's lateral
            // offset from the potato centre maps onto the 6-24 mm band
            var lateralStep =
                Mathf.Abs((Knife.Position - Potato.Position).x);
            var thickness = Mathf.Clamp(lateralStep * 0.35f, SliceMinM,
                SliceMaxM);
            // a fresh slice also separates from the potato: the remaining
            // body narrows so the next pull-through cuts a new piece
            SliceThicknessesM.Add(thickness);
            var lastX = Knife.Position.x;
            Potato.Root.transform.position = new Vector3(
                Potato.Position.x + Mathf.Sign(lastX - Potato.Position.x) *
                thickness, Potato.Position.y, Potato.Position.z);
            StatusLine = "sliced " + SliceThicknessesM.Count + " of 3: " +
                string.Join(", ", SliceThicknessesM.Select(t =>
                    (t * 1000f).ToString("0",
                        CultureInfo.InvariantCulture) + " mm")
                    .ToArray());
        }

        void TickUnscrewLid()
        {
            if (LidLiftedOff)
            {
                StatusLine = "lid off — done";
                return;
            }
            var lidYaw = Lid.Rotation.eulerAngles.y;
            if (_lidLastYaw.HasValue)
            {
                var delta = Mathf.DeltaAngle(_lidLastYaw.Value, lidYaw) /
                            360f;
                // both hands carrying the jar+lid together rotates the
                // whole assembly; the RELATIVE angle stays zero
                var jarYaw = Jar.Rotation.eulerAngles.y;
                var jarDelta = Mathf.DeltaAngle(_jarLastYaw, jarYaw) / 360f;
                if (Jar.Held)
                    delta -= jarDelta;
                LidTurnProgress = Mathf.Clamp(LidTurnProgress + delta,
                    -6f, 6f);
            }
            _lidLastYaw = lidYaw;
            _jarLastYaw = Jar.Rotation.eulerAngles.y;
            if (LidTurnProgress >= LidRequiredTurns &&
                Lid.Position.y > Jar.Position.y + 0.04f)
                LidLiftedOff = true;
            StatusLine = "turns " + LidTurnProgress.ToString("0.00",
                CultureInfo.InvariantCulture) + " / " +
                LidRequiredTurns.ToString("0",
                    CultureInfo.InvariantCulture) +
                (LidTurnProgress >= LidRequiredTurns
                    ? " — lift the lid off"
                    : string.Empty);
        }

        void TickCapPen()
        {
            var penTip = Pen.Position - Pen.Rotation * Vector3.up *
                (Pen.Root.transform.localScale.y);
            var capMouth = Cap.Position + Cap.Rotation * Vector3.up *
                (Cap.Root.transform.localScale.y);
            var alignment = Vector3.Dot(Pen.Rotation * Vector3.up,
                -(Cap.Rotation * Vector3.up));
            var distance = Vector3.Distance(penTip, capMouth);
            if (CapSeated)
            {
                // the seated cap rides the pen tip as ONE unit — the
                // other hand can take the whole capped pen. A hand that
                // grips the cap itself may pull it off (exit-and-retry
                // path), so the pull-off check only applies while held.
                if (!Cap.Held)
                {
                    var capUp = Cap.Rotation * Vector3.up;
                    Cap.Root.transform.position = penTip + capUp *
                        (Cap.Size.y * 0.5f - CapInsertRequiredM);
                    Cap.Root.transform.rotation = Quaternion.FromToRotation(
                        Vector3.up, -(Pen.Rotation * Vector3.up));
                    StatusLine = "capped — done";
                }
                else if (distance > CapInsertRequiredM + 0.03f)
                {
                    CapSeated = false;
                    CapInsertDepthM = 0f;
                    StatusLine = "cap pulled off — retry freely";
                }
                else
                    StatusLine = "capped — held by hand";
                return;
            }
            if (distance < 0.05f && alignment > 0.92f)
            {
                // insertion follows the remaining approach depth
                CapInsertDepthM = Mathf.Clamp(
                    CapInsertDepthM + (0.05f - distance) * Delta() * 2f,
                    0f, CapInsertRequiredM);
                if (CapInsertDepthM >= CapInsertRequiredM)
                    CapSeated = true;
                StatusLine = "inserting... " +
                    (CapInsertDepthM / CapInsertRequiredM * 100f)
                    .ToString("0", CultureInfo.InvariantCulture) + "%";
            }
            else if (CapInsertDepthM > 0f)
            {
                // backed out mid-way: depth decays, retry is allowed
                CapInsertDepthM = Mathf.Max(0f,
                    CapInsertDepthM - Delta() * 0.05f);
                StatusLine = "backed out — retry freely";
            }
            else
                StatusLine = "align pen tip to the cap mouth (" +
                    (alignment * 100f).ToString("0",
                        CultureInfo.InvariantCulture) + "%)";
        }

        void TickCarryTray()
        {
            // the tray follows whichever hands hold it; with BOTH hands
            // carrying, the HEIGHT DIFFERENCE between them tilts the
            // tray — that is the whole point of the two-hand carry
            if (Tray.Held)
            {
                if (TrayCarriedByBothHands)
                {
                    if (_leftHandPos.HasValue && _rightHandPos.HasValue)
                    {
                        // right edge rises with the right hand
                        var dy = _rightHandPos.Value.y - _leftHandPos.Value.y;
                        var pitch = Mathf.Clamp(
                            Mathf.Atan2(dy, TraySpanM) * Mathf.Rad2Deg,
                            -45f, 45f);
                        Tray.Root.transform.rotation =
                            Quaternion.Euler(0f, 0f, pitch);
                    }
                }
                else
                {
                    // single-hand carry: the tray tips 12 deg toward the
                    // free end until the other hand re-grips
                    var pitch = 12f * (Tray.Holder == SeatedHandSide.Left
                        ? 1f : -1f);
                    Tray.Root.transform.rotation =
                        Quaternion.Euler(0f, 0f, pitch);
                }
                var tilt = Vector3.Angle(Tray.Rotation * Vector3.up,
                    Vector3.up);
                if (tilt > TraySpillTiltDeg)
                {
                    TrayTiltedSpill = true;
                    // the cup slides down the tilt direction and can fall
                    var slideDir = Tray.Rotation * Vector3.up;
                    var slide = new Vector3(slideDir.x, 0f, slideDir.z);
                    CupOnTray.Root.transform.position -=
                        slide.normalized * 0.04f;
                    StatusLine = "tray tilted " + tilt.ToString("0",
                        CultureInfo.InvariantCulture) +
                        " deg — the cup slides";
                    return;
                }
            }
            var trayBounds = PropBounds(Tray);
            trayBounds.Expand(0.01f);
            if (trayBounds.Contains(CupOnTray.Position))
            {
                // the cup rides the tray surface
                CupOnTray.Root.transform.position = new Vector3(
                    Tray.Position.x,
                    Tray.Position.y + 0.036f,
                    Tray.Position.z);
            }
            else if (CupOnTray.Position.y < Tray.Position.y - 0.05f)
                TrayDropped = true;
            if (!TrayDelivered && !TrayDropped)
            {
                var gap = Vector2.Distance(
                    new Vector2(CupOnTray.Position.x, CupOnTray.Position.z),
                    new Vector2(TrayTargetCenter.x, TrayTargetCenter.z));
                TrayDelivered = gap <= TrayTargetRadiusM;
            }
            StatusLine = TrayDelivered
                ? "delivered — steady hands"
                : TrayDropped
                    ? "the cup fell — reset to retry"
                    : "carry the cup to the target zone";
        }
    }
}
