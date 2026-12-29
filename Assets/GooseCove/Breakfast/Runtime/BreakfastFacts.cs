using System;

namespace GooseCove.Breakfast
{
    // One adapter per mapped order. No reference to a Transform, Rigidbody or driving API.
    // A maps its global space to an upright table-bottom pose and stamps local monotonic ms.
    public sealed class BreakfastFacts
    {
        [Serializable]
        public struct Frame
        {
            public string runId, session, version, source, kind, frameId, phase, holdId, hand;
            public long epoch, sourceSeq, physicsStep;
            public int objectId;
            public bool tracked, supported, explicitOpen, braced;
            public float[] pose;
        }

        readonly string runId, session;
        readonly BreakfastOrder game;
        long seq, step = -1, ticket;
        string holder;
        readonly System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>();
        public string Holder => holder;

        public BreakfastFacts(BreakfastOrder order, string runId, string session)
        {
            if (order == null || order.Input != Source.External || string.IsNullOrEmpty(runId) ||
                string.IsNullOrEmpty(session)) throw new ArgumentException("External order identity required");
            game = order;
            this.runId = runId;
            this.session = session;
        }

        // Supply only the authoritative final state for each simulation step, after interruptions.
        // confirmedContact is supplied by A's contact solver, never inferred from proximity or docking.
        public bool Read(Frame f, long sampledMs, long nowMs, bool confirmedContact)
        {
            if (f.version != "1.0" || f.source != "A" || f.kind != "grasp" ||
                f.runId != runId || f.session != session || f.epoch != game.Epoch ||
                f.hand != (game.Hand == 0 ? "left" : "right") || f.sourceSeq <= seq ||
                f.physicsStep < step) return false;
            bool loss = !f.tracked || f.phase == "cancel" || (f.phase == "hold" && !f.supported);
            if (game.Busy && (f.holdId != holder || f.objectId != (int)game.Target)) return false;
            if (f.physicsStep == step && !loss) return false;
            seq = f.sourceSeq;
            step = f.physicsStep;
            if (loss) return game.Cancel(!f.tracked ? "tracking_lost" :
                f.phase == "cancel" ? "aborted" : "support_lost", nowMs);
            if (f.frameId != "table-m" || f.pose == null || f.pose.Length != 7)
                return game.Cancel("invalid_pose", nowMs);
            for (int i = 0; i < 7; i++)
                if (!(Math.Abs(f.pose[i]) <= 2f)) return game.Cancel("invalid_pose", nowMs);
            // Upright objects only. Yaw is free, pitch and roll would invalidate the bottom height.
            float tilt = f.pose[3]*f.pose[3] + f.pose[5]*f.pose[5];
            float norm = tilt + f.pose[4]*f.pose[4] + f.pose[6]*f.pose[6];
            if (Math.Abs(norm-1) > .001f || tilt > .0001f)
                return game.Cancel("invalid_pose", nowMs);
            Motion action;
            switch (f.phase)
            {
                case "open": action = Motion.Open; break;
                case "push": action = Motion.Push; break;
                case "start":
                    if (game.Busy || game.AwaitingClear || string.IsNullOrWhiteSpace(f.holdId) || !seen.Add(f.holdId)) return false;
                    holder = f.holdId;
                    ticket++;
                    action = Motion.Begin;
                    break;
                case "hold": action = Motion.Move; break;
                case "release": action = Motion.Release; break;
                case "rest": action = Motion.Rest; break;
                default: return false;
            }
            if ((action == Motion.Rest || action == Motion.Release) && (f.supported || !f.explicitOpen))
                return game.Cancel("support_lost", nowMs);
            return game.Feed(new Sample {
                epoch = game.Epoch, ticket = ticket, seq = seq, hand = game.Hand, at = sampledMs,
                item = (Food)f.objectId, tracked = true, supported = f.supported, open = f.explicitOpen,
                contact = confirmedContact, motion = action, braced = f.braced,
                pos = new Point(Mm(f.pose[0]), Mm(f.pose[1]), Mm(f.pose[2]))
            }, nowMs);
        }
        static int Mm(float metres) => (int)Math.Round(metres * 1000.0);
    }
}
