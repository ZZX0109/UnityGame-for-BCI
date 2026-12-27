"""V13/V19. Synthetic engineering fixtures, isolated from runtime and participant data."""
from math import sqrt, copysign


def spring(dt, speed, motion, stiffness=1., damping=1.):
    # Horizontal, single-axis special case of TrackedDesk.Contact.Drive. A rigid
    # stop represents an obstruction. No gravity on this axis, no force feedback.
    omega = min(sqrt(2400), 1/dt)
    k = omega**2 * stiffness
    c = (2*omega - dt*omega**2)*damping
    x = v = peak = 0.
    release = hit = None
    for step in range(round(1.2 / dt)):
        t = step*dt
        target = speed*(min(t, .45) if motion == "stop" else t)
        delta = target - x
        peak = max(peak, abs(delta))
        if abs(delta) > .025:
            release = step
            break
        acc = max(-35, min(35, k*delta - c*v))
        v += dt*acc
        x += dt*v
        if motion == "blocked" and x >= .075:
            x = .075
            v = 0.
            if hit is None:
                hit = step
    return dict(dtMs=round(1000*dt, 3), speedMmS=int(speed*1000), motion=motion,
                stiffnessScale=stiffness, dampingScale=damping, k=round(k, 5), c=round(c, 5),
                peakMm=round(peak*1000, 4), releaseStep=release, hitStep=hit)


def clock_trace(hz, physics_hz, hand, stall):
    # Same mirrored trajectory for both hands. Samples are held, never interpolated.
    # This tests the enter/weak/recover/open ordering, not full W02 geometry.
    events, samples = [], []
    for n in range(hz+1):
        t = n/hz
        if stall and .60 <= t < .68:
            continue
        gap = .011 if t < .1 or t >= .84 else .0028 if .34 <= t < .38 else -.0002
        samples.append((n, t, copysign(.0455+gap, (-1, 1)[hand])))
    index, last, count = 0, -1, 0
    held = weak = blocked = False
    for step in range(physics_hz+1):
        t = step/physics_hz
        while index+1 < len(samples) and samples[index+1][1] <= t:
            index += 1
        n, sample_time, x = samples[index]
        gap = abs(x)-.0455

        def emit(kind, reference):
            events.append(dict(kind=kind, input=n, step=step, delayMs=round((t-reference)*1000, 3),
                               inputAgeMs=round((t-sample_time)*1000, 3)))

        if t >= sample_time + .045:
            if held:
                emit("lost", .60)
            blocked, held, weak, count = True, False, False, 0
            continue
        if last == n:
            continue
        last = n
        if gap > .006:
            if held:
                emit("released", .84)
            held, blocked, weak, count = False, False, False, 0
        elif not blocked and not held:
            count = count+1 if gap <= .0008 else 0
            if count >= 2:
                held = True
                emit("held", .10)
        elif held and not weak and gap > .0025:
            weak, weak_at = True, t
            emit("weak", .34)
        elif weak:
            if t >= weak_at + .065:
                emit("expired", weak_at+.065)
                blocked, held, weak, count = True, False, False, 0
            elif gap < .0025:
                weak = False
                emit("recovered", .38)
    return dict(inputHz=hz, physicsHz=physics_hz, hand=hand, stall=stall, events=events,
                expectedOrder=[e["kind"] for e in events] ==
                ["held", "weak", "recovered", "lost" if stall else "released"])


def experiments():
    return dict(schema="grip-probes/1", source="synthetic/test", spring=[
        spring(1/f, v, m, k, c) for f in (40, 50, 90, 120)
        for v in (.10, .25, .50) for m in ("translate", "stop", "blocked")
        for k, c in ((1, 1), (.85, 1), (1.15, 1), (1, .85), (1, 1.15))],
        timing=[clock_trace(f, p, h, stall) for f in (50, 72, 90, 120) for p in (40, 50, 90)
                for h in (0, 1) for stall in (False, True)])
