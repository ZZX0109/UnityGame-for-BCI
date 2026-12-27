"""Contact-only grasp execution in a private PyBullet DIRECT world.

A fixed-base six-axis multibody, two independently driven pads and a free payload.
There is no constraint between the robot and the object.
"""
from math import acos, degrees, dist, hypot
from collections import deque

import numpy as np
import pybullet as pb

from arm import EFFORT, LOW, HIGH, TOOL, OPEN, VELOCITY, fk
from model import load_arm, shape, COPPER, MINT
from task import NEIGHBOR, BLOCK_RADIUS, Motion

HZ = 400
DT = 1./HZ
MOTORS = tuple(range(8))
CLOSED = .015
PAUSE = 1.50


def pose(item):
    return pb.getBasePositionAndOrientation(item)[0]


def arm_tip(robot):
    state = pb.getLinkState(robot, 5, computeForwardKinematics=True)
    r = pb.getMatrixFromQuaternion(state[5])
    at = state[4]
    return (at[0]-TOOL*r[2], at[1]-TOOL*r[5], at[2]-TOOL*r[8]), (r[0], r[3], r[6])


def loaded(robot, item, direction):
    force = [0., 0.]
    for point in pb.getContactPoints(robot, item):
        pad = point[3]-6
        if pad in (0, 1) and point[8] < .00005:
            dot = sum(a*b for a, b in zip(point[7], direction))
            if (2*pad-1)*dot > .88:
                force[pad] += point[9]
    return force


def contact(a, b):
    return any(p[9] > .02 for p in pb.getContactPoints(a, b))


def setup(plan):
    task = plan.task
    pb.resetSimulation()
    pb.setRealTimeSimulation(0)
    pb.setGravity(0., 0., -9.81)
    pb.setPhysicsEngineParameter(fixedTimeStep=DT, numSolverIterations=70,
                                 deterministicOverlappingPairs=1)
    table = shape((1., .93, .05), (.275, 0., -.025), (.72, .79, .82, 1.))
    robot = load_arm(plan.initial)
    neighbor = shape((.058, .058, .1), NEIGHBOR, MINT, .2)
    payload = shape((task.width, task.width, .1), task.pick, COPPER, task.mass,
                    task.yaw, task.shape)
    pb.changeDynamics(payload, -1, lateralFriction=task.friction, restitution=0.,
                      spinningFriction=.0006, rollingFriction=.0001)
    return table, robot, neighbor, payload


def simulate(plan, mode="normal", observe=None, sync=True):
    if plan.reason != "ok":
        raise ValueError("refusing rejected plan "+plan.reason)
    if mode not in ("normal", "weak", "cancel", "no_contact", "wrong"):
        raise ValueError("unknown experiment")
    task = plan.task
    table, robot, neighbor, item = setup(plan)
    if sync:
        # Equalize prismatic displacements. Both ends of this gear are robot links.
        rack = pb.createConstraint(robot, 6, robot, 7, pb.JOINT_GEAR, (1., 0., 0.),
                                   (0., 0., 0.), (0., 0., 0.))
        pb.changeConstraint(rack, gearRatio=-1., maxForce=18., erp=.25)
    moves = list(plan.moves)
    if mode == "cancel":
        index = next(i for i, m in enumerate(moves) if m.phase == "outbound")
        moves = moves[:index+1]
        q = moves[-1].end
        moves.append(Motion("pause", q, q, PAUSE, True, sum(m.duration for m in moves)))
    # Fault fixture selects the neighbor while replaying the original trajectory.
    requested = neighbor if mode == "wrong" else item
    obstacle, event = None, None
    grip = OPEN
    attached, first_touch, lost, pause_origin = False, None, None, None
    gap_start, longest_loss, stable_load = None, 0, 0
    peak_lift = max_slip = max_pause = peak_tracking = max_load = 0.
    peak_torque, energy, peak_limit = [0.]*6, 0., 0.
    peak_speed = [0.]*6
    reference = None
    min_friction_ratio = float("inf")
    settle = deque(maxlen=round(.4*HZ))
    frame = 0
    final_goal = (task.place[0], task.place[1], .05)
    hold_count = 0
    collisions = set()

    for m in moves:
        phase = m.phase
        carried = m.carry
        holding = carried or phase == "close"
        width = .044 if mode == "no_contact" else CLOSED
        goal = width if holding else OPEN
        force = .16 if mode == "weak" and phase in ("outbound", "detour", "transfer") else 9.
        # A quintic displacement profile with bounded joint speeds.
        steps = round(m.duration*HZ)
        positions = m.at(np.arange(1, steps+1)[:, None]*DT)
        for index, q in enumerate(positions):
            t = frame*DT
            if plan.trigger is not None and t >= plan.trigger-1e-8:
                point = plan.obstacle_at(t)
                if obstacle is None:
                    obstacle = shape([BLOCK_RADIUS], point, (.84, .22, .26, 1.), kind="sphere")
                pb.resetBasePositionAndOrientation(obstacle, point, (0., 0., 0., 1.))
            grip += min(.095*DT, max(-.095*DT, goal-grip))
            pb.setJointMotorControlArray(robot, MOTORS, pb.POSITION_CONTROL,
                                         targetPositions=[*q, grip, grip],
                                         forces=[*EFFORT, force, force],
                                         positionGains=[.22]*6+[.14]*2, velocityGains=[1.]*8)
            pb.stepSimulation()
            frame += 1
            state = pb.getJointStates(robot, MOTORS)
            for j in range(6):
                position, speed, _, torque = state[j]
                peak_limit = max(peak_limit, position-HIGH[j], LOW[j]-position)
                peak_torque[j] = max(peak_torque[j], abs(torque))
                peak_speed[j] = max(peak_speed[j], abs(speed))
                energy += abs(torque*speed)*DT
            xyz, axis = arm_tip(robot)
            obj = pose(item)
            left, right = loaded(robot, item, axis)
            max_load = max(max_load, left, right)
            if frame % 4 == 0:
                peak_tracking = max(peak_tracking, dist(xyz, fk(q)[0]))
            if contact(robot, robot):
                collisions.add("self")
            if contact(robot, table):
                collisions.add("table")
            if contact(robot, neighbor) or contact(item, neighbor):
                collisions.add("neighbor")
            if obstacle is not None and (contact(robot, obstacle) or contact(item, obstacle)):
                collisions.add("blocker")
            dual = min(left, right) > .08
            if dual and first_touch is None:
                first_touch = frame*DT
            if phase == "close":
                stable_load = stable_load+1 if dual else 0
            if carried:
                ratio = .95*task.friction*(left+right)/(task.mass*9.81)
                min_friction_ratio = min(min_friction_ratio, ratio)
                if not attached:
                    event = "unconfirmed"
                peak_lift = max(peak_lift, obj[2]-.05)
                if reference is not None:
                    # Change in vertical payload offset, in world coordinates.
                    max_slip = max(max_slip, abs((xyz[2]-obj[2])-reference))
                if not dual:
                    if gap_start is None:
                        gap_start = frame
                    longest_loss = max(longest_loss, frame-gap_start+1)
                else:
                    gap_start = None
                if longest_loss*DT > .04 or max_slip > .012:
                    lost, event = frame*DT, "slip"
            if phase == "pause":
                hold_count += 1
                if pause_origin is None:
                    pause_origin = obj
                max_pause = max(max_pause, dist(obj, pause_origin))
            if phase == "settle":
                speed, _ = pb.getBaseVelocity(item)
                tilt = degrees(acos(np.clip(pb.getMatrixFromQuaternion(
                    pb.getBasePositionAndOrientation(item)[1])[8], -1., 1.)))
                settle.append(contact(table, item) and hypot(*speed) < .005 and tilt < 2.
                              and left+right < .05)
            if collisions:
                event = "collision"
            if peak_limit > .002:
                event = "limit"
            if observe and (frame % 8 == 0 or index == len(positions)-1 or event):
                observe(frame*DT, phase, xyz, obj, left, right, state, obstacle)
            if event:
                break
        if phase == "close" and not event:
            if stable_load*DT < .08:
                event = "no_contact"
            elif item != requested:
                event = "wrong_target"
            else:
                attached = True
                reference = xyz[2]-obj[2]
        if event:
            break

    if event == "slip":
        # Do not advance the arm after loss. Let the free object settle in gravity.
        for fall_step in range(1, round(.80*HZ)+1):
            pb.stepSimulation()
            if observe and (frame+fall_step) % 8 == 0:
                xyz, axis = arm_tip(robot)
                left, right = loaded(robot, item, axis)
                observe((frame+fall_step)*DT, "fall", xyz, pose(item), left, right,
                        pb.getJointStates(robot, MOTORS), obstacle)
            if contact(item, neighbor):
                collisions.add("neighbor")
    final = pose(item)
    error = dist(final, final_goal)
    drift = dist(pose(neighbor), NEIGHBOR)
    supported = len(settle) == settle.maxlen and all(settle)
    if not event:
        if max(peak_speed/VELOCITY) > 1.05:
            event = "overspeed"
        elif drift > .002:
            event = "neighbor_moved"
        elif mode == "cancel":
            event = ("held" if hold_count == round(HZ*PAUSE) and max_pause < .003
                     and peak_lift > .12 and dual and not contact(table, item) else "hold_failed")
        elif not supported or peak_lift < .12:
            event = "unstable"
        elif error > .012:
            event = "missed_goal"
        else:
            event = "placed"
    expected = {"normal": "placed", "cancel": "held", "weak": "slip",
                "no_contact": "no_contact", "wrong": "wrong_target"}[mode]
    return dict(seed=task.seed, mode=mode, sync=sync, shape=task.shape, route=plan.route,
                massG=round(task.mass*1000, 3), widthMm=round(task.width*1000, 3),
                friction=round(task.friction, 5), event=event,
                expected=event == expected and not collisions, collisions="|".join(sorted(collisions)),
                contactMs=None if first_touch is None else round(first_touch*1000, 1),
                liftEnabled=attached, forcePeakN=round(max_load, 4),
                minFrictionRatio=round(min_friction_ratio, 4) if attached else None,
                landedAfterSlip=contact(item, table) if event == "slip" else None,
                maxVerticalSlipMm=round(max_slip*1000, 4) if attached else None,
                lostMs=None if lost is None else round(lost*1000, 1),
                peakLiftMm=round(peak_lift*1000, 3), neighborDriftMm=round(drift*1000, 4),
                pauseMs=round(hold_count*DT*1000) if hold_count else None,
                pauseDriftMm=round(max_pause*1000, 4) if hold_count else None,
                stable=supported if settle else None, goalErrorMm=round(error*1000, 3) if settle else None,
                armAbsWorkJ=round(energy, 4), peakTorqueNm=round(max(peak_torque), 4),
                speedRatio=round(max(peak_speed/VELOCITY), 5), peakSpeedRadS=round(max(peak_speed), 4), limitExcessRad=round(peak_limit, 6),
                peakTrackingMm=round(peak_tracking*1000, 4))
