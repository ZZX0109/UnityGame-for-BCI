using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GooseCove.Breakfast
{
    // Offline observer. Never obtains a reference to the active game, dock or recorder.
    public static class CupShadow
    {
        // DeskGraspIndex.Fact plus two contact-solver observations for table-m streams.
        public sealed class Row
        {
            [JsonRequired] public string runId, session, source, version, kind, sourceUnit, clock,
                input, hand, holdId, phase, frameId;
            [JsonRequired] public long epoch, seq, sourceEpoch, sourceSeq, generation, physicsStep;
            [JsonRequired] public int objectId, supportMask;
            [JsonRequired] public double sourceTime, receivedTime;
            [JsonRequired] public bool tracked, supported, explicitOpen;
            [JsonRequired] public float[] pose;
            public bool? confirmedContact, bottomSupported;
            public string reason;
        }

        static readonly JsonSerializerOptions Options = new JsonSerializerOptions { IncludeFields = true };
        static bool Blank(string s) => string.IsNullOrWhiteSpace(s);
        static long Ms(double seconds) => (long)Math.Round(seconds * 1000);

        // One uninterrupted hold per stream. A fresh, isolated level 1 order uses the B layout.
        public static string Evaluate(IEnumerable<string> lines, bool fixture = false)
        {
            Row first = null, prev = null;
            BreakfastOrder game = null;
            BreakfastFacts facts = null;
            var actions = new List<string>();
            int starts = 0, holds = 0, releases = 0, rests = 0, cancels = 0;
            string channel = "unknown";
            string Report(string reason, string prediction = "unknown") =>
                JsonSerializer.Serialize(new {
                    schema = "breakfast-cup-shadow/1", fixture, channel, prediction, reason,
                    starts, holds, releases, rests, cancels, actions
                });

            try
            {
                foreach (string line in lines)
                {
                    using var json = JsonDocument.Parse(line);
                    if (json.RootElement.ValueKind != JsonValueKind.Object) return Report("invalid_row");
                    var names = new HashSet<string>();
                    foreach (var field in json.RootElement.EnumerateObject())
                        if (!names.Add(field.Name)) return Report("duplicate_field");
                    var r = json.RootElement.Deserialize<Row>(Options);
                    if (r.source != "A" || r.version != "1.0" || r.kind != "grasp" ||
                        r.clock != "UnityRealtime" || r.sourceUnit != "s" ||
                        (r.input != "VirtualHand" && r.input != "SyntheticDesktop" && r.input != "Desktop"))
                        return Report("unknown_source");
                    channel = r.input;
                    if (r.objectId != (int)Food.Cup || Blank(r.runId) || Blank(r.session) ||
                        Blank(r.holdId) || (r.hand != "left" && r.hand != "right") ||
                        r.epoch < 1 || r.sourceEpoch < 1 || r.generation < 1 ||
                        r.seq < 1 || r.sourceSeq < 1 || r.physicsStep < 0)
                        return Report("invalid_identity");
                    if (!double.IsFinite(r.sourceTime) || !double.IsFinite(r.receivedTime) ||
                        r.sourceTime < 0 || r.receivedTime > long.MaxValue / 1000 ||
                        r.sourceTime > r.receivedTime || r.receivedTime - r.sourceTime >= BreakfastOrder.ContactAge * .001 ||
                        Ms(r.receivedTime) - Ms(r.sourceTime) >= BreakfastOrder.ContactAge)
                        return Report("stale");
                    if (first == null)
                    {
                        if (r.phase != "start") return Report("missing_start");
                        first = r;
                    }
                    else
                    {
                        if (r.runId != first.runId || r.session != first.session || r.epoch != first.epoch ||
                            r.sourceEpoch != first.sourceEpoch || r.generation != first.generation ||
                            r.holdId != first.holdId || r.hand != first.hand || r.input != first.input ||
                            r.frameId != first.frameId) return Report("identity_changed");
                        if (r.seq != prev.seq + 1 || r.sourceSeq != prev.sourceSeq + 1 ||
                            r.physicsStep != prev.physicsStep + 1 || Ms(r.sourceTime) <= Ms(prev.sourceTime) ||
                            Ms(r.receivedTime) <= Ms(prev.receivedTime) ||
                            Ms(r.receivedTime) - Ms(prev.receivedTime) > BreakfastOrder.CarryGap)
                            return Report("discontinuity");
                    }
                    if (r.phase == "cancel")
                    {
                        cancels++;
                        return Report(r.reason == "binding_ended" ? "binding_ended" : "cancelled");
                    }
                    if (!r.tracked) return Report("tracking_lost");
                    if (r.supportMask < 0 || r.supportMask > 31 ||
                        r.supported != ((r.supportMask & (r.supportMask - 1)) != 0))
                        return Report("inconsistent_support");
                    if (r.phase == "start" || r.phase == "hold")
                    {
                        if ((prev == null) != (r.phase == "start") || releases != 0)
                            return Report("out_of_order");
                        if (!r.supported || r.explicitOpen) return Report("hold_lost");
                        if (r.phase == "hold") holds++;
                        else starts++;
                    }
                    else if (r.phase == "release" || r.phase == "rest")
                    {
                        if (!r.explicitOpen || r.supported || r.confirmedContact == true)
                            return Report("unconfirmed_release");
                        if (r.phase == "release")
                        {
                            if (++releases != 1) return Report("duplicate_release");
                        }
                        else
                        {
                            if (releases != 1) return Report("missing_release");
                            rests++;
                        }
                    }
                    else return Report("out_of_order");
                    prev = r;

                    // Observe raw desktop indices for diagnostics only. Their world poses
                    // are object centres, and release ends the index before rest can be seen.
                    if (r.frameId != "table-m" || channel != (fixture ? "SyntheticDesktop" : "VirtualHand"))
                        continue;
                    if (game == null)
                    {
                        game = new BreakfastOrder(1, r.hand == "left" ? 0 : 1, 74, Layout.Clear,
                            r.epoch, Source.External);
                        facts = new BreakfastFacts(game, r.runId, r.session);
                        game.Changed += (action, item, now) => actions.Add(action);
                    }
                    if (r.supported && r.confirmedContact != true) return Report("missing_contact");
                    if (r.phase == "rest" && r.bottomSupported != true) return Report("unconfirmed_bottom");
                    if (game.Terminal) continue;
                    var f = new BreakfastFacts.Frame {
                        runId = r.runId, session = r.session, epoch = r.epoch, sourceSeq = r.sourceSeq,
                        physicsStep = r.physicsStep, source = r.source, version = r.version, kind = r.kind,
                        objectId = r.objectId, hand = r.hand, holdId = r.holdId, phase = r.phase,
                        frameId = r.frameId, pose = r.pose, tracked = r.tracked, supported = r.supported,
                        explicitOpen = r.explicitOpen
                    };
                    if (!facts.Read(f, Ms(r.sourceTime), Ms(r.receivedTime), r.confirmedContact == true))
                    {
                        switch (game.Reason)
                        {
                            case "early": case "wrong_area": case "fell": case "collision":
                                return Report(game.Reason, "failed");
                            default: return Report(game.Reason ?? "invalid_fact");
                        }
                    }
                }
            }
            catch (JsonException) { return Report("invalid_row"); }

            if (first == null) return Report("empty");
            if (game == null) return Report(first.frameId != "table-m" ? "unmapped_pose" : "unsupported_input");
            if (releases == 0) return Report("missing_release");
            return game.State == Step.Complete && game.Count == 1
                ? Report("placed", "success") : Report("rest_incomplete");
        }
    }
}
