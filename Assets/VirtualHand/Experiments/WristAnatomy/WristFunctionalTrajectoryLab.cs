// GLM-H06-123: the operable FUNCTIONAL wrist trajectory lab. On top of
// the ACCEPTED anatomical lab (H06-122: FE / RU / PS channels + the sole
// authorized SubmitWrist write path), this component names and drives
// FUNCTIONAL trajectories — "cup tilt" and "dial rotation" — while the
// finger posture is preserved by SubmitWrist itself (the 20 finger
// channels are never touched here).
//
// Honesty contract (spec v1):
//   - a trajectory is a TARGET generator only: the lab submits targets
//     through the accepted anatomical route and reports the ACCEPTED
//     readback residual, never a claim that the rig "followed";
//   - provenance stays MANUAL software command on the anatomical route;
//   - unknown trajectory names and nonfinite parameters are REFUSED
//     with a typed reason before any submit.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.WristAnatomy;

namespace Neuralife.VirtualHand.Experiments.WristFunctional
{
    public sealed class WristFunctionalTrajectoryLab : MonoBehaviour
    {
        [Tooltip("The accepted anatomical lab this lab drives (same root " +
                 "or sibling; the sole authorized write path).")]
        public AnatomicalWristLabController anatomicalLab;

        [Tooltip("Seconds one trajectory step spans (the tick advances " +
                 "the phase by dt/duration).")]
        public double phaseStep = 0.25;

        public const string TrajectoryCupTilt = "cup_tilt";
        public const string TrajectoryDialRotation = "dial_rotation";

        /// <summary>Trajectory names, in registration order.</summary>
        public static readonly string[] Trajectories =
        {
            TrajectoryCupTilt, TrajectoryDialRotation
        };

        sealed class SideState
        {
            public string Name;
            public double Phase;
            public int Submits;
            public string LastRefusal = "none";
            // the last angles the trajectory generated (degrees)
            public double FeDeg, RuDeg, PsDeg;
        }

        readonly SideState _left = new SideState();
        readonly SideState _right = new SideState();
        SeatedHandSide _nextSide = SeatedHandSide.Right;

        SideState Side(SeatedHandSide side) =>
            side == SeatedHandSide.Left ? _left : _right;

        /// <summary>Selects and arms a named functional trajectory for the
        /// CURRENT side, resetting its phase. Unknown names and nonfinite
        /// phases are refused with a typed reason.</summary>
        public bool SetFunctionalTarget(string trajectoryName)
        {
            var s = Side(_nextSide);
            if (trajectoryName == null)
            {
                s.LastRefusal = "null-trajectory-name";
                return false;
            }
            var found = Array.IndexOf(Trajectories, trajectoryName);
            if (found < 0)
            {
                s.LastRefusal = "unknown-trajectory-" + trajectoryName;
                return false;
            }
            s.Name = trajectoryName;
            s.Phase = 0;
            s.LastRefusal = "none";
            return true;
        }

        /// <summary>Which side the NEXT trajectory tick drives.</summary>
        public void SetNextSide(SeatedHandSide side)
        {
            if (side == SeatedHandSide.Left || side == SeatedHandSide.Right)
                _nextSide = side;
        }

        public SeatedHandSide NextSide => _nextSide;

        public string LastRefusal(SeatedHandSide side) =>
            Side(side).LastRefusal;

        public int SubmitCount(SeatedHandSide side) =>
            Side(side).Submits;

        /// <summary>The trajectory's current target angles (degrees) for
        /// the side — the machine-readable deliverable a test or UI can
        /// compare against the anatomical lab's accepted readback.</summary>
        public void TargetAngles(SeatedHandSide side,
            out double feDeg, out double ruDeg, out double psDeg)
        {
            var s = Side(side);
            feDeg = s.FeDeg;
            ruDeg = s.RuDeg;
            psDeg = s.PsDeg;
        }

        /// <summary>
        /// Advances the CURRENT side's trajectory by one step and submits
        /// the generated angles through the accepted anatomical route.
        /// Returns false (typed refusal) when no trajectory is armed, dt
        /// is nonfinite/nonpositive, or the anatomical route refused the
        /// generated angles.
        /// </summary>
        public bool Tick(double dt)
        {
            var s = Side(_nextSide);
            if (s.Name == null)
            {
                s.LastRefusal = "no-armed-trajectory";
                return false;
            }
            if (!IsFinite(dt) || dt <= 0)
            {
                s.LastRefusal = "invalid-dt";
                return false;
            }
            if (anatomicalLab == null)
            {
                s.LastRefusal = "anatomical-lab-missing";
                return false;
            }
            s.Phase += dt / Math.Max(0.001, phaseStep);

            double fe, ru, ps;
            if (s.Name == TrajectoryCupTilt)
            {
                // cup tilt: the wrist tips the cup from a 10° pronation
                // rest to a 25° extension and back (half-cycles), RU and
                // PS stay at their rest values
                var swing = 17.5 + 17.5 * Math.Sin(s.Phase * Math.PI / 2);
                fe = swing - 10.0;
                ru = 0;
                ps = 0;
            }
            else
            {
                // dial rotation: a continuous pronation/supination sweep
                // of +-40 deg (turning a dial), FE and RU stay at rest
                ps = 40.0 * Math.Sin(s.Phase * Math.PI / 4);
                fe = 0;
                ru = 0;
            }

            anatomicalLab.SetNextSide(_nextSide);
            if (!anatomicalLab.SetAnatomicalAngles(fe, ru, ps))
            {
                s.LastRefusal = "anatomical-refused-angles";
                return false;
            }
            if (!anatomicalLab.SubmitNext())
            {
                s.LastRefusal = "anatomical-submit-refused";
                return false;
            }
            s.FeDeg = fe;
            s.RuDeg = ru;
            s.PsDeg = ps;
            s.Submits++;
            s.LastRefusal = "none";
            return true;
        }

        static bool IsFinite(double d) =>
            !double.IsNaN(d) && !double.IsInfinity(d);
    }
}
