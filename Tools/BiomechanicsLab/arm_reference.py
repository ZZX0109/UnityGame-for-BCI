"""Independent MuJoCo solution for arm7 motion, rigid links and applied support."""
import mujoco as mj
import numpy as np

from arm_chain import G, ORDER, local_axes


def triple(items):
    return " ".join(map(str, items))


def xml_for(profile, side, payload_kg):
    axes = local_axes(side)
    child = ""
    if payload_kg > 0:
        # Fixed tip mass has no rotational inertia about its own centre.
        child = f"""<body pos="0 -{profile.lengths_m[2]} 0">
              <inertial pos="0 0 0" mass="{payload_kg}" diaginertia="0 0 0"/>
            </body>"""
    for i in (2, 1, 0):
        offset = profile.lengths_m[i-1] if i else 0.
        com = profile.lengths_m[i] * profile.com_fraction[i]
        hinges = "".join(f'<joint type="hinge" axis="{triple(axes[j])}"/>' for j in ORDER[i])
        site = ""
        if i == 1:
            site = f'<site name="support" pos="0 -{profile.lengths_m[1]*profile.support_fraction} 0"/>'
        elif i == 2:
            site = f'<site name="tip" pos="0 -{profile.lengths_m[2]} 0"/>'
        child = f"""<body name="link{i}" pos="0 -{offset} 0">
          {hinges}
          <inertial pos="0 -{com} 0" mass="{profile.masses_kg[i]}"
            diaginertia="{triple(profile.inertia(i))}"/>
          <geom type="capsule" size="{profile.radii_m[i]}"
            fromto="0 0 0 0 -{profile.lengths_m[i]} 0"/>
          {site}{child}
        </body>"""
    return f"""<mujoco model="arm7">
      <option gravity="0 -{G} 0"/>
      <default><geom contype="0" conaffinity="0"/></default>
      <worldbody>{child}</worldbody>
    </mujoco>"""


def check(profile, side, rows):
    # Payload is fixed within a continuous run. Externally changing payload mass
    # during a trajectory would require specifying the momentum transfer too.
    xml = xml_for(profile, side, rows[0]["payload_kg"])
    model = mj.MjModel.from_xml_string(xml)
    data = mj.MjData(model)
    order = [j for segment in ORDER for j in segment]
    error = []
    for row in rows:
        if row["payload_kg"] != rows[0]["payload_kg"]:
            raise ValueError("payload must be constant")
        data.qpos[:] = np.array(row["q_rad"])[order]
        data.qvel[:] = np.array(row["dq_rad_s"])[order]
        mj.mj_forward(model, data)
        data.qacc[:] = np.array(row["ddq_rad_s2"])[order]
        required, support = np.zeros((2, 7))
        mj.mj_rne(model, data, 1, required)
        point = data.site("support").xpos
        mj.mj_applyFT(model, data, [0., row["support_n"], 0.], [0., 0., 0.],
                      point, model.body("link1").id, support)
        torque_error = np.max(np.abs(required - support - np.array(row["required_nm"])[order]))
        positions = [data.body(f"link{i}").xpos for i in range(3)] + [data.site("tip").xpos]
        position_error = max(np.linalg.norm(np.array(positions) - row["joints_m"], axis=1))
        error.append([torque_error, position_error, np.linalg.norm(point - row["support_point_m"])])
    worst = np.max(error, axis=0)
    if not np.all(np.isfinite(worst)) or np.any(worst > 1e-8):
        raise ValueError(f"MuJoCo arm check failed: {worst}")
    return xml, dict(engine="MuJoCo", version=mj.__version__, frames=len(rows),
                     max_torque_error_nm=float(worst[0]), max_position_error_m=float(worst[1]),
                     max_support_error_m=float(worst[2]))
