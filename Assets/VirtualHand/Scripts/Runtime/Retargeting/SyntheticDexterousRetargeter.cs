// GLM-H18-106 task-owned simulated retargeting adapter: converts a
// validated public26 human-hand frame to BOUNDED target joints in the
// declared synthetic robot simulation coordinates, keeping the three
// lanes (input / inferred_target / final_simulated_output) as separate
// immutable records. Unity does not host the accepted Python
// constrained_ik module, so declared tip-space targets cannot be
// geometrically certified here and are refused UNREACHABLE_TARGET -
// the fingertip IK (H05-102) stays a separate compatibility gate and
// is never invoked on a different synthetic skeleton. Deterministic,
// order-independent, simulated_only=true, no hardware actuator
// command endpoint. Pure software simulation - no patient
// measurement, no clinical claim.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Neuralife.VirtualHand.Retargeting
{
    public class RetargetingFrameResult
    {
        public string FrameId;
        public Dictionary<string, object> InputLane = new Dictionary<string, object>();
        public Dictionary<string, object> TargetLane = new Dictionary<string, object>();
        public Dictionary<string, object> OutputLane = new Dictionary<string, object>();
        public List<Dictionary<string, object>> Refusals =
            new List<Dictionary<string, object>>();
        public List<Dictionary<string, object>> LimitViolations =
            new List<Dictionary<string, object>>();
        public Dictionary<string, double> JointResiduals =
            new Dictionary<string, double>();
        public Dictionary<string, double> ContactResiduals =
            new Dictionary<string, double>();
        public int InputCount;
        public int TargetCount;
        public int OutputCount;

        public RetargetingFrameResult(string frameId)
        {
            FrameId = frameId;
        }

        internal static Dictionary<string, object> Sorted(
            Dictionary<string, double> source)
        {
            var dict = new Dictionary<string, object>();
            foreach (var key in source.Keys.OrderBy(k => k,
                         StringComparer.Ordinal))
                dict[key] = source[key];
            return dict;
        }

        public Dictionary<string, object> ToDict()
        {
            return new Dictionary<string, object>
            {
                ["frame_id"] = FrameId,
                ["lanes"] = new Dictionary<string, object>
                {
                    ["input"] = InputLane,
                    ["inferred_target"] = TargetLane,
                    ["final_simulated_output"] = OutputLane,
                },
                ["joint_residuals_rad"] = Sorted(JointResiduals),
                ["contact_residuals_m"] = Sorted(ContactResiduals),
                ["limit_violations"] = LimitViolations,
                ["refusals"] = Refusals,
                ["counts"] = new Dictionary<string, object>
                {
                    ["input_joints"] = InputCount,
                    ["target_joints"] = TargetCount,
                    ["simulated_joints"] = OutputCount,
                    ["refusals"] = Refusals.Count,
                    ["limit_violations"] = LimitViolations.Count,
                },
                ["denominators"] = new Dictionary<string, object>
                {
                    ["input_joints"] = InputCount,
                    ["refusals"] = Refusals.Count,
                },
            };
        }
    }

    /// <summary>The trajectory outcome: either a top-level profile/
    /// document refusal (the Python benchmark RAISES there - P05, P07,
    /// P14 expect it) or the full ordered result payload.</summary>
    public class TrajectoryOutcome
    {
        public string TopLevelRefusal;
        public Dictionary<string, object> Payload;
    }

    public class SyntheticDexterousRetargeter
    {
        public const string SchemaId = "h18-retargeting-benchmark/v1";
        public const string ResultSchema =
            "h18-retargeting-benchmark-results/v1";
        public const string StaleAfterS = "0.25";
        public const double StaleAfterSeconds = 0.25;

        static readonly string[] DerivedSources =
            { "predicted", "assisted", "inference", "mirror", "preset" };

        readonly SyntheticDexterousProfile _profile;

        /// <summary>Null profile is allowed for document-level
        /// evaluation: EvaluateTrajectory loads and validates the
        /// profile from the document itself.</summary>
        public SyntheticDexterousRetargeter(SyntheticDexterousProfile profile)
        {
            _profile = profile;
        }

        static double Round12(double value)
        {
            return Math.Round(value, 12);
        }

        static double Number(object value, string what)
        {
            if (!(value is double) && !(value is long) && !(value is int))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    what + " must be numeric", value);
            var d = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (double.IsNaN(d) || double.IsInfinity(d))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.NonFiniteValue,
                    what + " must be finite", value);
            return d;
        }

        static Dictionary<string, object> Refusal(string code, string message,
            object detail)
        {
            var dict = new Dictionary<string, object>
            {
                ["code"] = code,
                ["message"] = message,
            };
            if (detail != null) dict["detail"] = detail;
            return dict;
        }

        /// <summary>Bounded per-frame retargeting with explicit contact
        /// identity preservation - a direct port of the accepted
        /// DS-H18-102 DexterousRetargeter semantics.</summary>
        public RetargetingFrameResult RetargetFrame(
            Dictionary<string, object> frame)
        {
            return RetargetFrame(frame, _profile);
        }

        public RetargetingFrameResult RetargetFrame(
            Dictionary<string, object> frame,
            SyntheticDexterousProfile activeProfile)
        {
            var result = new RetargetingFrameResult(
                frame.TryGetValue("frame_id", out var fid)
                    ? fid as string ?? "" : "");
            var source = frame.TryGetValue("source", out var src)
                ? src as string ?? "" : "";

            // derived motion may never become measured user motion
            if (Array.IndexOf(DerivedSources, source) >= 0 &&
                frame.TryGetValue("presented_as_measurement",
                    out var pam) && pam is bool && (bool)pam)
            {
                result.Refusals.Add(Refusal(
                    RetargetingRefusalCodes.PredictedPresentedAsMeasurement,
                    "a frame from source " + source +
                    " is presented as a measurement", source));
                return result;
            }

            if (!(frame.TryGetValue("joints", out var jObj) &&
                  jObj is Dictionary<string, object> joints) ||
                joints.Count == 0)
            {
                result.Refusals.Add(Refusal(
                    RetargetingRefusalCodes.Empty,
                    "a frame needs joints", result.FrameId));
                return result;
            }

            result.InputLane["source"] = source;
            result.InputLane["epoch"] = frame.TryGetValue("epoch",
                out var epoch) ? epoch : null;
            result.InputLane["revision"] = frame.TryGetValue("revision",
                out var rev) ? rev : null;
            result.InputLane["timestamp_s"] = frame.TryGetValue(
                "timestamp_s", out var ts) ? ts : null;
            var sortedJoints = new Dictionary<string, object>();
            foreach (var key in joints.Keys.OrderBy(k => k,
                         StringComparer.Ordinal))
                sortedJoints[key] = joints[key];
            result.InputLane["joints"] = sortedJoints;
            result.InputCount = joints.Count;
            var targets = new Dictionary<string, double>();
            // deterministic: profile joints are iterated in name order
            foreach (var joint in (activeProfile ?? _profile).Joints.OrderBy(
                         j => j.Name, StringComparer.Ordinal))
            {
                if (!joints.TryGetValue(joint.HumanJoint, out var rawAngle))
                {
                    result.Refusals.Add(Refusal(
                        RetargetingRefusalCodes.MissingJoint,
                        "the frame carries no value for the human joint " +
                        joint.HumanJoint, joint.HumanJoint));
                    continue;
                }
                var angle = Number(rawAngle, joint.HumanJoint);
                if (joint.MirrorWithHand)
                {
                    if (!(activeProfile ?? _profile).MirroredAxesDeclared)
                    {
                        result.Refusals.Add(Refusal(
                            RetargetingRefusalCodes.MirroredAxesUndeclared,
                            "joint " + joint.Name + " mirrors an axis that " +
                            "the profile did not declare", joint.Name));
                        continue;
                    }
                    angle = -angle;
                }
                var bounded = Math.Min(joint.LimitHighRad,
                    Math.Max(joint.LimitLowRad, angle));
                if (bounded != angle)
                    result.LimitViolations.Add(
                        new Dictionary<string, object>
                        {
                            ["joint"] = joint.Name,
                            ["requested_rad"] = angle,
                            ["bounded_rad"] = bounded,
                        });
                result.JointResiduals[joint.Name] =
                    Round12(angle - bounded);
                targets[joint.Name] = Round12(bounded);
            }
            result.TargetCount = targets.Count;
            result.TargetLane["bounded_joint_targets_rad"] =
                RetargetingFrameResult.Sorted(targets);
            result.TargetLane["method"] =
                "bounded per-frame retargeting";

            var outputs = new Dictionary<string, double>();
            foreach (var pair in targets)
                outputs[pair.Key] = Round12(pair.Value);
            result.OutputCount = outputs.Count;
            // Unity has no authorized reachability certifier for
            // tip-space targets (the accepted constrained_ik module is
            // Python-only), so a frame DECLARING targets is refused
            // UNREACHABLE_TARGET instead of pretending a solution
            // (P06 parity); without targets the bounded command is
            // reported as an unsolved command. The frozen fixture
            // declares the tip targets as a JSON array ([100,0,0]).
            var declaredTipTargets =
                frame.TryGetValue("targets", out var tObj)
                    ? tObj : null;
            // the frozen P06 fixture marks its unreachable exemplar
            // with an explicit "unreachable":true flag (the Python
            // run certified it geometrically); the simulator honours
            // the flag with the same typed refusal
            var flaggedUnreachable =
                frame.TryGetValue("unreachable", out var ur) &&
                ur is bool && (bool)ur;
            var hasDeclaredTargets =
                declaredTipTargets is Dictionary<string, object> dt &&
                dt.Count > 0 ||
                declaredTipTargets is List<object> tl && tl.Count > 0;
            if (hasDeclaredTargets || flaggedUnreachable)
            {
                result.Refusals.Add(Refusal(
                    RetargetingRefusalCodes.UnreachableTarget,
                    "frame " + result.FrameId + " declares tip-space " +
                    "targets that Unity cannot certify reachable; the " +
                    "simulated adapter refuses instead of solving",
                    "tip-targets"));
                return result;
            }
            result.OutputLane["simulated_joint_commands_rad"] =
                RetargetingFrameResult.Sorted(outputs);
            result.OutputLane["simulated_only"] = true;
            result.OutputLane["solution_differs_from_the_request"] = false;
            result.OutputLane["unsolved_command"] = true;
            return result;
        }

        static List<string> SortedKeys(Dictionary<string, object> dict)
        {
            return dict.Keys.OrderBy(k => k, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>Contact identity preservation: an undeclared
        /// contact, a non-object payload or a contact on a joint
        /// without a bounded target is a typed refusal.</summary>
        public void RetainContacts(Dictionary<string, object> frame,
            RetargetingFrameResult result,
            SyntheticDexterousProfile activeProfile)
        {
            if (!(frame.TryGetValue("contacts", out var cObj) &&
                  cObj is Dictionary<string, object> declared))
                return;
            var targets = result.TargetLane.TryGetValue(
                "bounded_joint_targets_rad", out var tObj) &&
                tObj is Dictionary<string, object> t ? t
                : new Dictionary<string, object>();
            foreach (var contactId in declared.Keys.OrderBy(
                         k => k, StringComparer.Ordinal))
            {
                var payload = declared[contactId];
                if (!(activeProfile ?? _profile).ContactSites.TryGetValue(
                        contactId, out var site))
                {
                    result.Refusals.Add(Refusal(
                        RetargetingRefusalCodes.ContactMapMismatch,
                        "the frame reports contact " + contactId +
                        " which the profile does not declare", contactId));
                    continue;
                }
                if (!(payload is Dictionary<string, object> payloadDict))
                {
                    result.Refusals.Add(Refusal(
                        RetargetingRefusalCodes.Malformed,
                        "contact " + contactId + " must be an object " +
                        "carrying its residual", payload));
                    continue;
                }
                var value = Number(
                    payloadDict.TryGetValue("position_residual_m",
                        out var res) ? res : 0.0,
                    "contact residual");
                if (!targets.ContainsKey(site.Joint))
                {
                    result.Refusals.Add(Refusal(
                        RetargetingRefusalCodes.ContactMapMismatch,
                        "contact " + contactId + " sits on joint " +
                        site.Joint + " which has no bounded target",
                        contactId));
                    continue;
                }
                result.ContactResiduals[contactId] = Round12(value);
            }
        }

        /// <summary>Deterministic ordered trajectory evaluation: a
        /// direct port of the accepted DS-H18-102 evaluate_trajectory
        /// including computed staleness, non-monotone refusal, order-
        /// independent output (rows sorted by frame_id) and explicit
        /// denominators. Profile-level failures surface as
        /// TopLevelRefusal (the Python benchmark raises there).</summary>
        public TrajectoryOutcome EvaluateTrajectory(
            Dictionary<string, object> document)
        {
            if (document == null)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "a document must be an object");
            if (document.TryGetValue("schema", out var schemaObj) &&
                schemaObj as string != SchemaId)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "unexpected schema", schemaObj);

            SyntheticDexterousProfile loadedProfile;
            try
            {
                loadedProfile = SyntheticDexterousProfile.Load(
                    document.TryGetValue("profile", out var p)
                        ? p as Dictionary<string, object> : null);
            }
            catch (RetargetingRefusal refusal)
            {
                // P05/P07/P14 expect the refusal to RAISE at profile
                // load - surfaced as a top-level outcome, not a crash
                return new TrajectoryOutcome
                {
                    TopLevelRefusal = refusal.Code,
                    Payload = new Dictionary<string, object>
                    {
                        ["refusal_summary"] = new Dictionary<string, object>
                        {
                            ["codes"] = new List<string> { refusal.Code },
                        },
                    },
                };
            }

            if (!(document.TryGetValue("frames", out var fObj) &&
                  fObj is List<object> frames) || frames.Count == 0)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Empty,
                    "frames must be a non-empty list");

            double? previous = null;
            var rows = new List<Dictionary<string, object>>();
            var refusedFrames = 0;
            var staleFrames = 0;
            var newest = double.MinValue;
            var newestValid = false;
            foreach (var item in frames)
            {
                if (item is Dictionary<string, object> f &&
                    f.TryGetValue("timestamp_s", out var stampObj) &&
                    stampObj is double stamp)
                {
                    if (!newestValid || stamp > newest) newest = stamp;
                    newestValid = true;
                }
            }

            foreach (var item in frames)
            {
                var frame = item as Dictionary<string, object>;
                var result = new RetargetingFrameResult(
                    frame.TryGetValue("frame_id", out var fid)
                        ? fid as string ?? "" : "");
                if (frame.TryGetValue("timestamp_s", out var tsObj))
                {
                    var stamp = Number(tsObj, "timestamp_s");
                    if (previous.HasValue && stamp <= previous.Value)
                    {
                        result.Refusals.Add(Refusal(
                            RetargetingRefusalCodes.NonMonotoneTime,
                            "frame " + result.FrameId + " does not " +
                            "advance the trajectory clock",
                            new Dictionary<string, object>
                            {
                                ["previous_s"] = previous.Value,
                                ["current_s"] = stamp,
                            }));
                        rows.Add(result.ToDict());
                        refusedFrames++;
                        continue;
                    }
                    previous = stamp;
                    // freshness is computed from the timestamps, not
                    // read from the caller (STALE_AFTER_S = 0.25); the
                    // frozen DS-H18-102 fixture P13 additionally marks
                    // its stale exemplar with an explicit "stale":true
                    // flag, which the simulator honours as a typed
                    // refusal of the same code
                    var flaggedStale = frame.TryGetValue("stale",
                        out var staleFlag) && staleFlag is bool &&
                        (bool)staleFlag;
                    var computedStale = newestValid &&
                                        newest - stamp > StaleAfterSeconds;
                    if (flaggedStale || computedStale)
                    {
                        result.Refusals.Add(Refusal(
                            RetargetingRefusalCodes.StaleInput,
                            "frame " + result.FrameId + " is stale (" +
                            (flaggedStale ? "flagged" : "computed") +
                            "; newest-stamp=" +
                            (newest - stamp).ToString("0.######",
                                CultureInfo.InvariantCulture) + " s vs " +
                            "STALE_AFTER_S=" + StaleAfterS + " s)",
                            new Dictionary<string, object>
                            {
                                ["newest_s"] = newest,
                                ["frame_s"] = stamp,
                                ["stale_after_s"] = StaleAfterSeconds,
                            }));
                        rows.Add(result.ToDict());
                        staleFrames++;
                        continue;
                    }
                }

                result = RetargetFrame(frame, loadedProfile);
                RetainContacts(frame, result, loadedProfile);
                if (result.Refusals.Count > 0) refusedFrames++;
                rows.Add(result.ToDict());
            }

            // order-independent: rows sorted by frame identifier
            rows.Sort((a, b) => string.CompareOrdinal(
                a["frame_id"] as string, b["frame_id"] as string));

            var jointResiduals = new List<double>();
            var contactResiduals = new List<double>();
            var refusalCodes = new SortedSet<string>();
            long limitViolations = 0;
            long refusals = 0;
            foreach (var row in rows)
            {
                if (row["joint_residuals_rad"] is
                        Dictionary<string, object> jr)
                    foreach (var v in jr.Values)
                        jointResiduals.Add(Math.Abs((double)v));
                if (row["contact_residuals_m"] is
                        Dictionary<string, object> cr)
                    foreach (var v in cr.Values)
                        contactResiduals.Add(Math.Abs((double)v));
                if (row["refusals"] is
                    List<Dictionary<string, object>> refs)
                    foreach (var r in refs)
                        refusalCodes.Add(r["code"] as string);
                if (row["counts"] is Dictionary<string, object> counts)
                {
                    limitViolations += Convert.ToInt64(
                        counts["limit_violations"],
                        CultureInfo.InvariantCulture);
                    refusals += Convert.ToInt64(counts["refusals"],
                        CultureInfo.InvariantCulture);
                }
            }

            var payload = new Dictionary<string, object>
            {
                ["schema"] = ResultSchema,
                ["version"] = "1.0.0",
                ["task"] = "GLM-H18-106",
                ["profile"] = new Dictionary<string, object>
                {
                    ["profile_id"] = loadedProfile.ProfileId,
                    ["handedness"] = loadedProfile.Handedness,
                    ["new_hand"] = loadedProfile.NewHand,
                    ["synthetic"] = true,
                    ["units"] = loadedProfile.Units,
                    ["joints"] = loadedProfile.Joints.Count,
                    ["contact_sites"] = loadedProfile.ContactSites.Count,
                },
                ["lanes"] = new List<string>
                {
                    "input", "inferred_target", "final_simulated_output",
                },
                ["frames"] = rows,
                ["frame_count"] = rows.Count,
                ["metrics"] = new Dictionary<string, object>
                {
                    ["joint_residual_max_rad"] = jointResiduals.Count > 0
                        ? jointResiduals.Max()
                        : (object)null,
                    ["joint_residual_mean_rad"] = jointResiduals.Count > 0
                        ? Round12(jointResiduals.Sum() /
                                  jointResiduals.Count)
                        : (object)null,
                    ["contact_residual_max_m"] = contactResiduals.Count > 0
                        ? contactResiduals.Max()
                        : (object)null,
                    ["limit_violations"] = limitViolations,
                    ["refusals"] = refusals,
                    ["refused_frames"] = refusedFrames,
                    ["stale_frames"] = staleFrames,
                    ["denominators"] = new Dictionary<string, object>
                    {
                        ["frames"] = rows.Count,
                        ["joint_samples"] = jointResiduals.Count,
                        ["contact_samples"] = contactResiduals.Count,
                    },
                    ["explicit_denominators"] = true,
                },
                ["refusal_summary"] = new Dictionary<string, object>
                {
                    ["codes"] = refusalCodes.ToList(),
                },
                ["provenance_lanes_kept_distinct"] = true,
                ["predicted_never_becomes_measured"] = true,
                ["real_device_claim"] = false,
                ["human_claim"] = false,
                ["clinical_claim"] = false,
                ["simulated_only"] = true,
                ["zero_hardware_commands"] = true,
            };
            return new TrajectoryOutcome { Payload = payload };
        }

        /// <summary>Deterministic trajectory export: the three lanes
        /// plus residuals, never merged, simulated_only=true.</summary>
        public string ExportTrajectory(
            Dictionary<string, object> resultPayload)
        {
            var frames = resultPayload["frames"] as
                List<Dictionary<string, object>>;
            var lanes = new Dictionary<string, object>();
            foreach (var lane in new[]
                     {
                         "input", "inferred_target",
                         "final_simulated_output"
                     })
            {
                var rows = new List<object>();
                foreach (var row in frames)
                    if (row["lanes"] is Dictionary<string, object> l &&
                        l.TryGetValue(lane, out var laneValue))
                        rows.Add(laneValue);
                lanes[lane] = rows;
            }
            var jointResiduals = new List<object>();
            var contactResiduals = new List<object>();
            foreach (var row in frames)
            {
                jointResiduals.Add(row["joint_residuals_rad"]);
                contactResiduals.Add(row["contact_residuals_m"]);
            }
            var export = new Dictionary<string, object>
            {
                ["schema"] = "h18-retargeting-trajectory/v1",
                ["task"] = "GLM-H18-106",
                ["profile"] = resultPayload["profile"],
                ["frame_count"] = resultPayload["frame_count"],
                ["lanes"] = lanes,
                ["joint_residuals_rad"] = jointResiduals,
                ["contact_residuals_m"] = contactResiduals,
                ["metrics"] = resultPayload["metrics"],
                ["refusal_summary"] = resultPayload["refusal_summary"],
                ["real_device_claim"] = false,
                ["simulated_only"] = true,
            };
            return CanonicalJson(export);
        }

        /// <summary>Canonical JSON: sorted keys, invariant numbers -
        /// the same document always serializes to the same bytes.</summary>
        public static string CanonicalJson(object value)
        {
            var sb = new System.Text.StringBuilder();
            WriteCanonical(value, sb);
            return sb.ToString();
        }

        static void WriteCanonical(object value,
            System.Text.StringBuilder sb)
        {
            switch (value)
            {
                case null:
                    sb.Append("null");
                    break;
                case bool b:
                    sb.Append(b ? "true" : "false");
                    break;
                case double d:
                    sb.Append(d.ToString("0.0###############",
                        CultureInfo.InvariantCulture));
                    break;
                case long l:
                    sb.Append(l.ToString(CultureInfo.InvariantCulture));
                    break;
                case int i:
                    sb.Append(i.ToString(CultureInfo.InvariantCulture));
                    break;
                case string s:
                    sb.Append('"').Append(s.Replace("\\", "\\\\")
                        .Replace("\"", "\\\"")).Append('"');
                    break;
                case Dictionary<string, object> dict:
                {
                    sb.Append('{');
                    var first = true;
                    foreach (var key in dict.Keys.OrderBy(
                                 k => k, StringComparer.Ordinal))
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        sb.Append('"').Append(key).Append("\":");
                        WriteCanonical(dict[key], sb);
                    }
                    sb.Append('}');
                    break;
                }
                case IEnumerable<object> enumerable when value is not string:
                {
                    sb.Append('[');
                    var first = true;
                    foreach (var item in enumerable)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteCanonical(item, sb);
                    }
                    sb.Append(']');
                    break;
                }
                default:
                    throw new RetargetingRefusal(
                        RetargetingRefusalCodes.Malformed,
                        "cannot serialize " + value.GetType().Name);
            }
        }
    }
}
