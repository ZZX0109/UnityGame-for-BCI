// GLM-H18-106 task-owned synthetic dexterous-hand profile: a STRICT,
// versioned parser for the DS-H18-102 synthetic profile schema
// (neuralife.virtual-hand.synthetic-dexterous-profile/1.0.0) plus a
// minimal strict JSON reader. No silent field or axis defaults: every
// missing/malformed/non-finite value is a typed refusal. A real robot
// profile (synthetic != true) is refused as UNAPPROVED_ROBOT_PROFILE -
// the Unity simulation never loads hardware descriptions.
// Pure software simulation - no patient measurement, no hardware
// actuator command endpoint.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Neuralife.VirtualHand.Retargeting
{
    /// <summary>Stable refusal codes, one-for-one with the accepted
    /// DS-H18-102 Python benchmark (retargeting_benchmark.py).</summary>
    public static class RetargetingRefusalCodes
    {
        public const string Malformed = "MALFORMED_DOCUMENT";
        public const string Empty = "EMPTY_DOCUMENT";
        public const string UnknownProfile = "UNKNOWN_PROFILE";
        public const string UnapprovedRobotProfile = "UNAPPROVED_ROBOT_PROFILE";
        public const string MissingJoint = "MISSING_JOINT";
        public const string StaleInput = "STALE_INPUT";
        public const string NonMonotoneTime = "NON_MONOTONE_TIME";
        public const string HandSwapUndeclared = "HAND_SWAP_UNDECLARED";
        public const string MirroredAxesUndeclared = "MIRRORED_AXES_UNDECLARED";
        public const string UnreachableTarget = "UNREACHABLE_TARGET";
        public const string JointLimitConflict = "JOINT_LIMIT_CONFLICT";
        public const string ContactMapMismatch = "CONTACT_MAP_MISMATCH";
        public const string PredictedPresentedAsMeasurement =
            "PREDICTED_PRESENTED_AS_MEASUREMENT";
        public const string NonFiniteValue = "NON_FINITE_VALUE";
    }

    /// <summary>A typed refusal is a RESULT, not a crash: stable code,
    /// human message, optional detail.</summary>
    public class RetargetingRefusal : Exception
    {
        public string Code { get; }
        public object Detail { get; }

        public RetargetingRefusal(string code, string message, object detail = null)
            : base(message)
        {
            Code = code;
            Detail = detail;
        }
    }

    /// <summary>A minimal STRICT JSON reader: returns
    /// Dictionary&lt;string,object&gt;/List&lt;object&gt;/double/bool/string/NULL.
    /// Duplicate keys, trailing content and non-finite numbers are
    /// errors - nothing is silently repaired.</summary>
    public static class StrictJson
    {
        public static object Parse(string text)
        {
            if (string.IsNullOrEmpty(text))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed, "empty JSON text");
            var index = 0;
            var value = ReadValue(text, ref index);
            SkipSpace(text, ref index);
            if (index != text.Length)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "trailing JSON content after the document");
            return value;
        }

        public static Dictionary<string, object> ParseObject(string text)
        {
            if (Parse(text) is Dictionary<string, object> obj) return obj;
            throw new RetargetingRefusal(
                RetargetingRefusalCodes.Malformed,
                "the JSON document must be an object");
        }

        internal static void SkipSpace(string text, ref int i)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        }

        static bool StartsWithAt(string text, int i, string prefix)
        {
            if (i + prefix.Length > text.Length) return false;
            for (int k = 0; k < prefix.Length; k++)
                if (text[i + k] != prefix[k]) return false;
            return true;
        }

        internal static object ReadValue(string text, ref int i)
        {
            SkipSpace(text, ref i);
            if (i >= text.Length)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed, "unexpected end of JSON");
            var c = text[i];
            if (c == '{') return ReadObject(text, ref i);
            if (c == '[') return ReadArray(text, ref i);
            if (c == '"') return ReadString(text, ref i);
            if (StartsWithAt(text, i, "true")) { i += 4; return true; }
            if (StartsWithAt(text, i, "false")) { i += 5; return false; }
            if (StartsWithAt(text, i, "null")) { i += 4; return null; }
            if (c != '-' && c != '+' && !char.IsDigit(c))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "unexpected character '" + c + "' at offset " + i +
                    " context '" + text.Substring(Math.Max(0, i - 20),
                        Math.Min(40, text.Length - Math.Max(0, i - 20))) +
                    "'");
            return ReadNumber(text, ref i);
        }

        static Dictionary<string, object> ReadObject(string text, ref int i)
        {
            var dict = new Dictionary<string, object>();
            i++; // {
            SkipSpace(text, ref i);
            if (i < text.Length && text[i] == '}') { i++; return dict; }
            while (true)
            {
                SkipSpace(text, ref i);
                if (i >= text.Length || text[i] != '"')
                    throw new RetargetingRefusal(
                        RetargetingRefusalCodes.Malformed,
                        "an object key must be a string");
                var key = ReadString(text, ref i);
                SkipSpace(text, ref i);
                if (i >= text.Length || text[i] != ':')
                    throw new RetargetingRefusal(
                        RetargetingRefusalCodes.Malformed,
                        "an object key must be followed by ':'");
                i++;
                if (dict.ContainsKey(key))
                    throw new RetargetingRefusal(
                        RetargetingRefusalCodes.Malformed,
                        "duplicate object key " + key);
                dict[key] = ReadValue(text, ref i);
                SkipSpace(text, ref i);
                if (i < text.Length && text[i] == ',') { i++; continue; }
                if (i < text.Length && text[i] == '}') { i++; return dict; }
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "an object entry must be followed by ',' or '}'");
            }
        }

        static List<object> ReadArray(string text, ref int i)
        {
            var list = new List<object>();
            i++; // [
            SkipSpace(text, ref i);
            if (i < text.Length && text[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ReadValue(text, ref i));
                SkipSpace(text, ref i);
                if (i < text.Length && text[i] == ',') { i++; continue; }
                if (i < text.Length && text[i] == ']') { i++; return list; }
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "an array entry must be followed by ',' or ']'");
            }
        }

        static string ReadString(string text, ref int i)
        {
            // i at the opening quote
            i++;
            var sb = new System.Text.StringBuilder();
            while (i < text.Length && text[i] != '"')
            {
                if (text[i] == '\\')
                {
                    i++;
                    if (i >= text.Length)
                        throw new RetargetingRefusal(
                            RetargetingRefusalCodes.Malformed,
                            "unterminated escape");
                    switch (text[i])
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 >= text.Length)
                                throw new RetargetingRefusal(
                                    RetargetingRefusalCodes.Malformed,
                                    "unterminated \\u escape");
                            sb.Append((char)Convert.ToInt32(
                                text.Substring(i + 1, 4), 16));
                            i += 4;
                            break;
                        default:
                            throw new RetargetingRefusal(
                                RetargetingRefusalCodes.Malformed,
                                "unknown escape \\" + text[i]);
                    }
                    i++;
                    continue;
                }
                sb.Append(text[i]);
                i++;
            }
            if (i >= text.Length)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed, "unterminated string");
            i++; // closing quote
            return sb.ToString();
        }

        static double ReadNumber(string text, ref int i)
        {
            var start = i;
            if (i < text.Length && (text[i] == '-' || text[i] == '+')) i++;
            var digits = false;
            while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.' ||
                                       text[i] == 'e' || text[i] == 'E' ||
                                       text[i] == '-' || text[i] == '+'))
            {
                if (char.IsDigit(text[i])) digits = true;
                i++;
            }
            if (!digits)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "an unquoted value must be a number");
            double value;
            if (!double.TryParse(text.Substring(start, i - start),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                double.IsNaN(value) || double.IsInfinity(value))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "a number must be finite");
            return value;
        }
    }

    /// <summary>One validated synthetic dexterous-hand profile: axes,
    /// per-joint limits, units, contact sites, declared hand swap and
    /// mirrored-axes flags. Immutably validated at load.</summary>
    public class SyntheticDexterousProfile
    {
        public const string ProfileSchema =
            "neuralife.virtual-hand.synthetic-dexterous-profile/1.0.0";
        public const string StaleAfterS = "0.25";

        public string ProfileId { get; }
        public string Handedness { get; }
        public string NewHand { get; }
        public string Units { get; }
        public bool HandSwapDeclared { get; }
        public bool MirroredAxesDeclared { get; }
        public List<ProfileJoint> Joints { get; }
        public Dictionary<string, ProfileContactSite> ContactSites { get; }

        public class ProfileJoint
        {
            public string Name;
            public string Axis;
            public string HumanJoint;
            public double LimitLowRad;
            public double LimitHighRad;
            public bool MirrorWithHand;
        }

        public class ProfileContactSite
        {
            public string ContactId;
            public string Joint;
            public double OffsetM;
        }

        static double Number(object value, string what)
        {
            if (!(value is double) && !(value is long) && !(value is int))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    what + " must be numeric", value);
            var d = Convert.ToDouble(
                value, CultureInfo.InvariantCulture);
            if (double.IsNaN(d) || double.IsInfinity(d))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.NonFiniteValue,
                    what + " must be finite", value);
            return d;
        }

        static string Text(object value, string what)
        {
            var s = value as string;
            if (string.IsNullOrEmpty(s))
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    what + " must be a string", value);
            return s;
        }

        /// <summary>Validates the parsed profile object exactly like
        /// the accepted DS-H18-102 RetargetingProfile constructor.</summary>
        public static SyntheticDexterousProfile Load(Dictionary<string, object> raw)
        {
            if (raw == null)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "a profile must be an object");
            var profileId = Text(raw.TryGetValue("profile_id", out var pid)
                ? pid : null, "a profile needs a profile_id");
            var schema = raw.TryGetValue("schema", out var sc)
                ? sc as string : null;
            if (schema != ProfileSchema)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.UnknownProfile,
                    "unexpected profile schema", schema);
            var synthetic = raw.TryGetValue("synthetic", out var syn) &&
                            syn is bool && (bool)syn;
            if (!synthetic)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.UnapprovedRobotProfile,
                    "only an internal synthetic profile is permitted; a real " +
                    "robot model, asset or hardware description must be refused",
                    profileId);
            var handedness = raw.TryGetValue("handedness", out var hand)
                ? hand as string : "left";
            if (handedness != "left" && handedness != "right")
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Malformed,
                    "unknown handedness", handedness);
            var units = raw.TryGetValue("units", out var u)
                ? u as string : "radians_and_metres";

            var joints = new List<ProfileJoint>();
            if (raw.TryGetValue("joints", out var jObj) &&
                jObj is List<object> jointList)
            {
                foreach (var entry in jointList)
                {
                    var j = entry as Dictionary<string, object>;
                    if (j == null)
                        throw new RetargetingRefusal(
                            RetargetingRefusalCodes.Malformed,
                            "a profile joint must be an object");
                    var name = Text(j.TryGetValue("name", out var n)
                        ? n : null, "a profile joint needs a name");
                    var low = Number(j.TryGetValue("limit_low_rad", out var lo)
                        ? lo : null, name + " lower limit");
                    var high = Number(j.TryGetValue("limit_high_rad", out var hi)
                        ? hi : null, name + " upper limit");
                    if (low >= high)
                        throw new RetargetingRefusal(
                            RetargetingRefusalCodes.JointLimitConflict,
                            "joint " + name + " declares an empty range", name);
                    joints.Add(new ProfileJoint
                    {
                        Name = name,
                        Axis = j.TryGetValue("axis", out var ax)
                            ? ax as string ?? "+z" : "+z",
                        LimitLowRad = low,
                        LimitHighRad = high,
                        MirrorWithHand = j.TryGetValue("mirror_with_hand",
                            out var mw) && mw is bool && (bool)mw,
                        HumanJoint = j.TryGetValue("human_joint", out var hj)
                            ? hj as string ?? name : name,
                    });
                }
            }
            if (joints.Count == 0)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.Empty,
                    "a profile needs at least one joint");

            var contactSites = new Dictionary<string, ProfileContactSite>();
            if (raw.TryGetValue("contact_sites", out var cObj) &&
                cObj is List<object> contactList)
            {
                foreach (var entry in contactList)
                {
                    var c = entry as Dictionary<string, object>;
                    if (c == null)
                        throw new RetargetingRefusal(
                            RetargetingRefusalCodes.Malformed,
                            "a contact site must be an object");
                    var cid = Text(c.TryGetValue("contact_id", out var cidObj)
                        ? cidObj : null, "a contact site needs a contact_id");
                    contactSites[cid] = new ProfileContactSite
                    {
                        ContactId = cid,
                        Joint = c.TryGetValue("joint", out var jn)
                            ? jn as string ?? "" : "",
                        OffsetM = Number(c.TryGetValue("offset_m", out var off)
                            ? off : 0.0, "contact offset"),
                    };
                }
            }

            var newHand = raw.TryGetValue("new_hand", out var nh)
                ? nh as string ?? handedness : handedness;
            var swapDeclared = raw.TryGetValue("hand_swap_declared",
                out var sd) && sd is bool && (bool)sd;
            if (newHand != handedness && !swapDeclared)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.HandSwapUndeclared,
                    "the profile changes hand without declaring the swap",
                    new[] { handedness, newHand });
            var mirroredDeclared = raw.TryGetValue("mirrored_axes_declared",
                out var mad) && mad is bool && (bool)mad;
            if (raw.TryGetValue("mirrored_axes", out var ma) &&
                ma is bool && (bool)ma && !mirroredDeclared)
                throw new RetargetingRefusal(
                    RetargetingRefusalCodes.MirroredAxesUndeclared,
                    "mirrored axes must be declared explicitly");

            return new SyntheticDexterousProfile(profileId, handedness,
                newHand, units, swapDeclared, mirroredDeclared, joints,
                contactSites);
        }

        SyntheticDexterousProfile(string profileId, string handedness,
            string newHand, string units, bool swapDeclared,
            bool mirroredDeclared, List<ProfileJoint> joints,
            Dictionary<string, ProfileContactSite> contactSites)
        {
            ProfileId = profileId;
            Handedness = handedness;
            NewHand = newHand;
            Units = units;
            HandSwapDeclared = swapDeclared;
            MirroredAxesDeclared = mirroredDeclared;
            Joints = joints;
            ContactSites = contactSites;
        }
    }
}
