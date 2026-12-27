using System;
using Neuralife.VirtualHand;
using UnityEngine;

namespace GooseCove.Sorting
{
    // Single writer in W02 mode. Sample before the physics solve; score only
    // observed rigid-body positions and the first explicit opening by the owner.
    internal sealed class GooseW02 : IDisposable
    {
        readonly GooseTable game;
        readonly W02SphereGrip sensor;
        readonly GooseFrameClock clock = new GooseFrameClock();
        long epoch, ticket;
        int id = -1, side;
        bool held;
        Vector3 offset, origin;
        Quaternion basis;
        readonly Transform space;

        public GooseW02(GooseTable game)
        {
            this.game = game;
            space = game.trackingOrigin;
            sensor = new W02SphereGrip(game.View.Surface);
        }

        public void Dispose() => sensor.Dispose();

        void ClearCandidate()
        {
            for (int h = 0; h < 2; h++) Pads(h, false);
            sensor.Clear();
            held = false;
            id = -1;
        }

        void Pads(int h, bool visible)
        {
            game.View.Point(3 + h * 2, visible, sensor.Thumb);
            game.View.Point(4 + h * 2, visible, sensor.Index);
        }

        public void Reset()
        {
            ClearCandidate();
            sensor.Listening = false;
            clock.Reset(sensor.Epoch, sensor.Sequence);
        }

        void Lose(string reason)
        {
            if (held && game.Session.Current(epoch, ticket, id)) game.Cancel(reason);
            ClearCandidate();
        }

        public void Tick()
        {
            if (!sensor.Listening)
            {
                sensor.Listening = true;
                clock.Reset(sensor.Epoch, sensor.Sequence);
            }
            if (held && !game.Session.Current(epoch, ticket, id)) ClearCandidate();
            if (!space || (space.lossyScale - Vector3.one).sqrMagnitude > .000001f ||
                (id >= 0 && ((origin - space.position).sqrMagnitude > .000001f ||
                            Quaternion.Angle(basis, space.rotation) > .1f)))
            {
                Lose("tracking_changed");
                return;
            }
            double now = GooseTable.Now;
            var frame = clock.Accept(sensor.Epoch, sensor.Sequence, sensor.Timestamp, now);
            if (frame == GooseSample.Lost)
            {
                Lose("tracking_lost");
                return;
            }
            if (frame == GooseSample.Reused)
            {
                if (held && !sensor.Coast()) Lose("support_lost");
                return;
            }
            if (id < 0)
            {
                if (game.Held >= 0 || game.Session.Board.Full) return;
                float best = float.PositiveInfinity;
                for (int h = 0; h < 2; h++)
                {
                    bool observed = game.Session.Course.Allows(h) && sensor.Read(h, space, now);
                    Pads(h, observed);
                    if (!observed) continue;
                    for (int i = 0; i < game.Session.Course.Count; i++)
                    {
                        if (!game.Session.Board.CanTake(i)) continue;
                        float d = sensor.CandidateDistance(game.View.Center(i), game.View.BodyRadius, true);
                        if (d < best) { id = i; side = h; best = d; }
                    }
                }
                if (id < 0) return;
                origin = space.position;
                basis = space.rotation;
                Vector3 center = game.View.Center(id);
                offset = game.Anchor(id) - center;
                sensor.Select(id, side, center, game.View.BodyRadius);
            }
            if (!sensor.Read(side, space, now))
            {
                Lose("tracking_lost");
                return;
            }
            if (!held && (!game.Session.Board.CanTake(id) ||
                          float.IsInfinity(sensor.CandidateDistance(sensor.Center, game.View.BodyRadius))))
            {
                ClearCandidate();
                return;
            }
            Pads(side, true);
            Pads(1 - side, false);
            sensor.Resolve();
            if (sensor.Disturbed)
            {
                Lose("support_lost");
                return;
            }
            if (!held)
            {
                if (!sensor.Supported) return;
                epoch = game.Epoch;
                ticket = game.NextPinch();
                held = game.BeginTransfer(epoch, ticket, id, side, true, true);
                if (!held) ClearCandidate();
                return;
            }
            var anchor = sensor.Center + offset;
            if (!sensor.Supported)
            {
                if (sensor.Opened) game.EndTransfer(epoch, ticket, id, side, anchor, true, true);
                else game.Cancel("support_lost");
                ClearCandidate();
                return;
            }
            if (!game.SampleTransfer(epoch, ticket, id, side, anchor, true, true)) ClearCandidate();
        }
    }
}
