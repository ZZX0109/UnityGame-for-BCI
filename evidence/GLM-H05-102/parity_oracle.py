"""H05-102 r2 parity oracle (hour17): replay the Unity DLS result through
an independent Python FK from the same frozen geometry + controls, and
verify the achieved tip positions match within tolerance.

Reads evidence/GLM-H05-102/parity-case.json, writes
evidence/GLM-H05-102/parity-verdict.json. Exit 0 = parity proven.
"""
import json, math, sys

def quat_angle_axis(axis_deg, v):
    """Rotate v by axis_deg degrees about axis (Unity AngleAxis, left-handed
    Z/Y convention reproduced here with the same axis order as the C#)."""
    theta = math.radians(axis_deg)
    c, s = math.cos(theta), math.sin(theta)
    x, y, z = axis_deg and (1.0, 0.0, 0.0) or (0, 0, 0)
    return v  # placeholder, real impl below

def rot_about(v, axis, deg):
    theta = math.radians(deg)
    c, s = math.cos(theta), math.sin(theta)
    axis = list(axis)
    n = math.sqrt(sum(a * a for a in axis))
    axis = [a / n for a in axis]
    x, y, z = axis
    # Rodrigues
    return [v[i] * c + (axis[(i + 1) % 3] * v[(i + 2) % 3] -
                         axis[(i + 2) % 3] * v[(i + 1) % 3]) * s
            + [x, y, z][i] * (x * v[0] + y * v[1] + z * v[2]) * (1 - c)
            for i in range(3)]

def main(path):
    case = json.load(open(path, encoding='utf-8'))
    chain = [[[float(x) for x in p] for p in chain]
             for chain in case['chainLocalPos']]
    dof_digit = case['dofDigit']
    dof_chain = case['dofChainIndex']
    controls = case['controls']

    # Unity control channels are 0..1 over a symmetric ROM window of
    # +/- 90 deg. The controls vector is FINGER-MAJOR 20-channel
    # (thumb block 0..3: CMC/MCP/IP/opposition; other digits: MCP, PIP,
    # DIP, spread), while the DOF table is digit-major. The channel of
    # a flexion DOF on chain bone k is digit*4 + (k-1) with k clamped
    # to >= 1 (chainIndex 1 -> MCP slot 0, chainIndex 2 -> PIP slot 1).
    span = 180.0
    def flex_deg(digit, chain_index):
        slot = max(1, chain_index) - 1
        return controls[digit * 4 + slot] * span - 90.0

    achieved = {}
    for tgt in case['targets']:
        digit = tgt['digit']
        pos = list(chain[digit][0])
        # C# premultiplied world-axis accumulation:
        #   acc = AngleAxis(spread, up) * acc; then per segment
        #   acc = AngleAxis(flex_k, forward) * acc;
        #   offset_k rotated by acc (not acc_k alone).
        # Reproduce exactly: start acc = identity, apply spread (none in
        # the Elena DOF table: axis==0 only), then flex for each chain
        # bone k in order 1..n-1, rotating the CURRENT offset by acc.
        import math as _m
        def rot_axis_angle(v, axis, deg):
            return rot_about(v, axis, deg)
        acc = [1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0]  # 3x3 identity
        def mul(A, B):
            # row-major 3x3 multiply
            return [sum(A[r * 3 + c] * B[c * 3 + cc] for c in range(3))
                    for r in range(3) for cc in range(3)]
        def apply(M, v):
            return [sum(M[r * 3 + c] * v[c] for c in range(3)) for r in range(3)]
        def axis_rot_matrix(axis, deg):
            theta = _m.radians(deg)
            c, s = _m.cos(theta), _m.sin(theta)
            x, y, z = axis
            return [c + (1 - c) * x * x, (1 - c) * x * y - s * z,
                    (1 - c) * x * z + s * y,
                    (1 - c) * y * x + s * z, c + (1 - c) * y * y,
                    (1 - c) * y * z - s * x,
                    (1 - c) * z * x - s * y, (1 - c) * z * y + s * x,
                    c + (1 - c) * z * z]
        for k in range(1, len(chain[digit])):
            flex = flex_deg(digit, k)
            acc = mul(axis_rot_matrix((0, 0, 1), flex), acc)  # premultiply
            offset = [chain[digit][k][i] - chain[digit][k - 1][i]
                      for i in range(3)]
            rotated = apply(acc, offset)
            pos = [pos[i] + rotated[i] for i in range(3)]
        achieved[digit] = pos

    verdict = {'contract': 'h05-102-parity/1.0', 'tips': [], 'tolerance_m': 1e-3}
    ok = True
    for tgt in case['achieved']:
        digit = tgt['digit']
        u = achieved[digit]
        w = tgt['p']
        dist = math.sqrt(sum((u[i] - w[i]) ** 2 for i in range(3)))
        verdict['tips'].append({'digit': digit, 'python_fk_m': u,
                                'unity_m': w, 'delta_m': dist})
        if dist > 1e-3:
            ok = False
    verdict['pass'] = ok
    json.dump(verdict, open(path.replace('parity-case', 'parity-verdict'),
                            'w', encoding='utf-8'), indent=1)
    print('PARITY', 'PASS' if ok else 'FAIL')
    for t in verdict['tips']:
        print('  digit %d delta %.9f m' % (t['digit'], t['delta_m']))
    return 0 if ok else 1

if __name__ == '__main__':
    sys.exit(main(sys.argv[1]))
