"""Headless numerical checks. Requires the optional mujoco dependency."""
from math import degrees, dist, radians, sqrt
from pathlib import Path

import mujoco as mj
import numpy as np

from elbow import G, MAX_Q, scenario
from comparison import SCENE, metrics
from pinch_drive import SHA256, command, decode, drive_bytes, save


def hinge_xml(arm):
    # Separate inertial bodies let MuJoCo compute the combined COM and bias forces.
    return f"""<mujoco model="fixed_shoulder">
      <option timestep="0.001" gravity="0 -{G} 0" integrator="implicitfast"/>
      <worldbody>
        <body name="forearm">
          <joint type="hinge" axis="0 0 1" range="0 {degrees(MAX_Q)}"/>
          <geom type="sphere" size=".02" pos="0 {-arm.length_m * arm.forearm_com_fraction} 0"
                mass="{arm.forearm_kg}" contype="0" conaffinity="0"/>
          <site name="wrist" pos="0 {-arm.length_m} 0"/>
          <body name="hand" pos="0 {-arm.length_m} 0">
            <geom type="sphere" size=".03" pos="0 {-arm.hand_com_offset_m} 0"
                  mass="{arm.hand_kg}" contype="0" conaffinity="0"/>
          </body>
        </body>
      </worldbody>
    </mujoco>"""


def hinge_check(arm):
    xml = hinge_xml(arm)
    model = mj.MjModel.from_xml_string(xml)
    d = mj.MjData(model)
    poses = []
    for deg in [0, 15, 45, 90, 120, 145]:
        q = radians(deg)
        d.qpos[0] = q
        mj.mj_forward(model, d)
        jac = np.zeros((3, 1))
        mj.mj_jacSite(model, d, jac, None, model.site("wrist").id)
        for mass, support in [(0, 0), (.5, 0), (.5, 5)]:
            forces = scenario(arm, q, mass, arm.length_m * .75, support)
            # Include an independent horizontal component as a sign check.
            forces[0]["fx_n"] = 1.5 if support else 0
            tau = np.zeros(1)
            for f in forces:
                # Derive the application point from the simulation orientation.
                point = d.xpos[1] + d.xmat[1].reshape(3, 3) @ [0, -f["along_m"], 0]
                mj.mj_applyFT(model, d, [f["fx_n"], f["fy_n"], 0], [0, 0, 0], point, 1, tau)
            analytic = arm.demand(q, forces)["required_nm"]
            sim = float(d.qfrc_bias[0] - tau[0])
            poses.append(dict(degrees=deg, payload_kg=mass, support_n=support,
                              horizontal_n=forces[0]["fx_n"], analytic_nm=analytic,
                              mujoco_nm=sim, torque_error_nm=abs(sim-analytic),
                              wrist_error_m=dist(arm.fk(q), d.site_xpos[0, :2]),
                              jacobian_error_m_rad=dist(arm.jacobian(q), jac[:2, 0])))
    for k in ["torque_error_nm", "wrist_error_m", "jacobian_error_m_rad"]:
        error = max(r[k] for r in poses)
        if not np.isfinite(error) or error > 1e-8:
            raise AssertionError(f"{k} = {error}")
    return poses


def track(arm):
    """PD + exact gravity feedforward, scalar hinge, no hardware outputs."""
    model = mj.MjModel.from_xml_string(hinge_xml(arm))
    d = mj.MjData(model)
    d.qpos[0] = radians(20)
    target = arm.ik(*arm.fk(radians(95)))
    kp = 4.
    mj.mj_forward(model, d)
    inertia = d.M[0] if hasattr(d, "M") else d.qM[0]
    kd = 1.6 * sqrt(kp * inertia)
    series = []
    for i in range(2000):
        mj.mj_forward(model, d)
        d.qfrc_applied[0] = d.qfrc_bias[0] + kp * (target - d.qpos[0]) - kd*d.qvel[0]
        mj.mj_step(model, d)
        q = float(d.qpos[0])
        if not 0 <= q <= MAX_Q:
            raise ValueError("PD motion exceeded ROM")
        series.append((float(d.time), q, dist(arm.fk(q), arm.fk(target))))
    out_of_band = [i for i, (_, q, _) in enumerate(series) if abs(target-q) > radians(1)]
    first = out_of_band[-1]+1 if out_of_band else 0
    return dict(kp_nm_rad=kp, kd_nm_s_rad=kd, target_rad=target,
                overshoot_deg=max(0, degrees(max(r[1] for r in series)-target)),
                settling_s=series[first][0] if first < len(series)-100 else None,
                endpoint_error_m=series[-1][2], samples_t_q_error=series[::10]+[series[-1]])


def pinch_xml(mu):
    # Synthetic desktop-06 cylinder. Pads use position servos so velocity enters friction.
    pads = []
    for side in (-1, 1):
        pads.append(f"""<body pos="{.04*side} 0 .05">
          <joint type="slide" axis="{side} 0 0" damping="1"/>
          <joint type="slide" axis="0 0 1" damping="1"/>
          <geom type="box" size=".007 .014 .019" mass=".04"/>
        </body>""")
    return f"""<mujoco model="pinch">
      <option timestep=".001" gravity="0 0 -{G}" cone="elliptic" impratio="10" integrator="implicitfast"/>
      <default><geom condim="3" friction="{mu} .005 .0001" solref=".004 1"/></default>
      <worldbody>
        <geom type="plane" size=".2 .2 .01"/>
        {''.join(pads)}
        <body name="cylinder" pos="0 0 .05">
          <freejoint/>
          <geom type="cylinder" size=".03 .05" mass=".035"/>
        </body>
      </worldbody>
    </mujoco>"""


def pinch(mu):
    return _pinch(mu, decode(drive_bytes()))


def _pinch(mu, drive):
    model = mj.MjModel.from_xml_string(pinch_xml(mu))
    d = mj.MjData(model)
    contacts, trajectory = [], []
    for i, (t, x, z) in enumerate(drive):
        d.qfrc_applied[:4] = 950*(np.array([x, z, x, z])-d.qpos[:4])-10*d.qvel[:4]
        d.qfrc_applied[1:4:2] += .04*G
        mj.mj_step(model, d)
        # Contact diagnostics and body positions belong to the pre-integration pose at t.
        active = set()
        for c in d.contact:
            a, b = map(int, c.geom)
            if 3 not in (a, b) or 0 in (a, b):
                continue
            pad = a if a != 3 else b
            active.add(pad)
            if i % 20 == 0:
                contacts.append(dict(t_s=t, pad=pad, xyz_m=c.pos.tolist(),
                                     normal_to_object=(c.frame[:3]*(1 if b == 3 else -1)).tolist(),
                                     distance_m=float(c.dist)))
        lift = float(d.xpos[3, 2] - .05)
        pad_lift = float((d.xpos[1, 2] + d.xpos[2, 2]) * .5 - .05)
        trajectory.append(dict(t_s=t, x_cmd_m=x, z_cmd_m=z, pad_lift_m=pad_lift,
                               lift_m=lift, slip_m=pad_lift-lift, pad_count=len(active)))
    return dict(friction=mu, samples=trajectory, contacts=contacts, **metrics(trajectory))


def run(arm, folder):
    folder = Path(folder)
    drive = save(folder)
    (folder / "hinge.xml").write_text(hinge_xml(arm), encoding="utf-8")
    for mu in (.1, .4, .8):
        (folder / f"pinch_{mu}.xml").write_text(pinch_xml(mu), encoding="utf-8")
    return dict(engine="MuJoCo", scene=SCENE, mujoco_version=mj.__version__,
                drive_sha256=SHA256, pad_observation="MuJoCo contact list",
                static=hinge_check(arm), pd=track(arm),
                pinch=[_pinch(mu, drive) for mu in (.1, .4, .8)])
