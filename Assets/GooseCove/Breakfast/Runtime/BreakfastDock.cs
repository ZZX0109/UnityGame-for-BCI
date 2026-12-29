using System;

namespace GooseCove.Breakfast
{
    // A 1.0 wire fields. Keep these as fields so JsonUtility can read/write them.
    [Serializable]
    public struct DockFrame
    {
        public string runId, session, sourceUnit, clock, source, version, kind, vehicleId, phase;
        public long epoch, seq;
        public double sourceTime, receivedTime;
        public bool docked, driveLocked, fresh;
    }

    [Serializable]
    public sealed class BreakfastResult
    {
        public string runId, session, sourceUnit, clock, source, version, kind;
        public long epoch, seq;
        public double sourceTime, receivedTime;
        public string task, layout, status, reason, holdId, mode;
        public int seed, attempt, objectId;
        public int confirmed, goal, level, errorCount;
        public long durationMs, activeMs;
        public string input, retryOf;
        public bool handsFree, pending, simulated;
    }

    // One per order. Owns neither hand state nor driving. A revoked permit is terminal,
    // including when the first frame after a gap happens to say "docked" again.
    public sealed class BreakfastDock
    {
        public const double TimeoutSeconds = .2;
        public bool Simulated { get; }
        public bool Revoked { get; private set; }
        public BreakfastResult Result { get; private set; }

        readonly string runId, session;
        readonly string task;
        readonly long epoch;
        long seq;
        double previous = -1, received = -1, sourceTime = -1;
        string clock, unit;
        bool permitted;

        public BreakfastDock(string runId, string session, long epoch, bool simulated, string task="cup")
        {
            if (string.IsNullOrWhiteSpace(runId) || string.IsNullOrWhiteSpace(session) || epoch < 0)
                throw new ArgumentException("Missing mapped order identity");
            this.runId = runId;
            this.session = session;
            this.epoch = epoch;
            this.task = task;
            Simulated = simulated;
        }

        static bool ValidTime(double time) => time >= 0 && time < double.PositiveInfinity;

        bool Deny()
        {
            Revoked |= permitted;
            permitted = false;
            return false;
        }

        bool Advance(double now)
        {
            if (Result != null || Revoked) return false;
            if (!ValidTime(now) || now < previous) return Deny();
            previous = now;
            if (permitted && now >= received + TimeoutSeconds) return Deny();
            return true;
        }

        public bool Allowed(double now) => Advance(now) && permitted;

        public bool Simulate(bool parked, double now)
        {
            if (!Simulated || !Advance(now)) return false;
            if (!parked) return Deny();
            received = now;
            permitted = true;
            return true;
        }

        // Feed C's mapped frames before any hand processing or scoring. 'fresh' is
        // checked at source. Only receivedTime and now share the local time domain.
        public bool Receive(DockFrame frame, double now)
        {
            if (Simulated || frame.runId != runId || frame.session != session || frame.epoch < epoch ||
                frame.source != "C" || frame.kind != "dock" || !Advance(now)) return false;
            if (frame.epoch > epoch)
            {
                Revoked = true;
                return Deny();
            }
            if (frame.seq <= 0 || frame.seq < seq) return false;
            bool parked = frame.version == "1.0" && frame.vehicleId == "E50" &&
                (string.Equals(frame.phase, "docked", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(frame.phase, "parked", StringComparison.OrdinalIgnoreCase)) &&
                frame.docked && frame.driveLocked && frame.fresh;
            // A repeated positive sample never extends the deadline. A conflicting
            // withdrawal at the same sequence takes priority over that sample.
            if (frame.seq == seq) return parked ? false : Deny();
            seq = frame.seq;
            if (!ValidTime(frame.receivedTime) || frame.receivedTime < received ||
                frame.receivedTime > now || now >= frame.receivedTime + TimeoutSeconds ||
                !ValidTime(frame.sourceTime) || frame.sourceTime <= sourceTime ||
                string.IsNullOrWhiteSpace(frame.clock) || (clock != null && frame.clock != clock) ||
                (frame.sourceUnit != "ms" && frame.sourceUnit != "s") ||
                (unit != null && unit != frame.sourceUnit)) return Deny();
            clock = frame.clock;
            unit = frame.sourceUnit;
            received = frame.receivedTime;
            sourceTime = frame.sourceTime;
            if (!parked) return Deny();
            permitted = true;
            return true;
        }

        // Report the actual hand state on abort, even if cleanup is still pending.
        // The caller sends this single result to A. C must independently reauthorize.
        public bool Finish(double now, bool handsFree, bool pending, string layout, int seed,
            int attempt, int objectId, string holdId, string reason, bool abort = false)
        {
            if (Result != null) return false;
            bool allowed = Allowed(now);
            if (!ValidTime(now) || now < previous || (!abort && (!allowed || !handsFree || pending)))
                return false;
            Result = new BreakfastResult {
                runId = runId, session = session, epoch = epoch, seq = 1,
                sourceTime = now, sourceUnit = "s", receivedTime = now, clock = "monotonic",
                source = "D", version = "1.0", kind = "result",
                task = task, layout = layout, seed = seed, attempt = attempt,
                status = abort ? "aborted" : "ended", reason = reason, objectId = objectId,
                holdId = holdId, handsFree = handsFree, pending = pending,
                mode = Simulated ? "standalone" : "linked", simulated = Simulated
            };
            return true;
        }
    }
}
