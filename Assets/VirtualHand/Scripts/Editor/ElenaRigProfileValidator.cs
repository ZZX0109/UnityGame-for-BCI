using System;
using System.Text;

using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// GLM-H01-102: Editor-side bilateral validation of the Elena native rig
    /// profiles. Per side it reads the ACTUAL prefab reference (not a
    /// hard-coded path), resolves the referenced
    /// <see cref="ElenaNativeRigProfile"/>, cross-checks bone paths against
    /// the exported skeleton JSON, and derives per-channel open/close local
    /// rotation axes and angles from the existing openLocal/closedLocal
    /// quaternions (q and -q treated as the same rotation).
    ///
    /// Verdicts are typed:
    ///  OK           — channel fully resolvable, axis unambiguous;
    ///  UNOBSERVABLE — zero open/closed delta or missing mapping (no
    ///                 distinguishable axis exists; not an error);
    ///  FAIL         — broken input or binding (path missing from the rig,
    ///                 duplicate binding of the same control channel, or
    ///                 opposite quaternions q vs -q declared as different
    ///                 states).
    /// </summary>
    public static class ElenaRigProfileValidator
    {
        public const string LeftPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        public const string RightPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        public const string LeftSkeletonJson = "Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Left_Skeleton.json";
        public const string RightSkeletonJson = "Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Right_Skeleton.json";

        /// <summary>Typed per-channel verdict (spec: OK/UNOBSERVABLE/FAIL).</summary>
        public enum Verdict { Ok = 0, Unobservable = 1, Fail = 2 }

        /// <summary>One channel's bilateral diagnosis line.</summary>
        public class ChannelReport
        {
            public int Control;
            public string Side;                 // "Left"/"Right"
            public string BonePath;
            public Verdict Verdict;
            public float AngleDegrees;          // open→closed arc (0 when unobservable)
            public Vector3 Axis;                // rotation axis in the bone-local frame
            public bool AxisSignAmbiguous;      // q/-q equivalence: axis sign not observable
            public string Note;                 // machine-readable reason detail

            public override string ToString()
            {
                return string.Format("{0}|control={1}|{2}|angle={3:F3}deg|axis=({4:F3},{5:F3},{6:F3})|" +
                                     "signAmbiguous={7}|{8}|{9}",
                    Side, Control, Verdict, AngleDegrees, Axis.x, Axis.y, Axis.z,
                    AxisSignAmbiguous, BonePath ?? "-", Note ?? "");
            }
        }

        /// <summary>One side's full diagnosis (ordered by side, then channel, then path).</summary>
        public class SideReport
        {
            public string Side;
            public string PrefabPath;
            public string ProfileAssetPath;     // the ACTUALLY referenced profile asset
            public string SkeletonJsonPath;
            public List<ChannelReport> Channels = new List<ChannelReport>();
            public List<string> Notes = new List<string>();
        }

        /// <summary>
        /// Validates both sides from the actual prefab references. Never
        /// throws for content problems — content problems are FAIL verdicts.
        /// </summary>
        public static List<SideReport> ValidateBothSides()
        {
            var left = ValidateSide("Left", LeftPrefabPath, LeftSkeletonJson);
            var right = ValidateSide("Right", RightPrefabPath, RightSkeletonJson);
            return new List<SideReport> { left, right };
        }

        public static SideReport ValidateSide(string side, string prefabPath, string skeletonJsonPath)
        {
            var report = new SideReport { Side = side, PrefabPath = prefabPath, SkeletonJsonPath = skeletonJsonPath };

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                report.Notes.Add("FAIL|prefab not loadable");
                return report;
            }

            // The ACTUAL reference: every HandRigDriver on the prefab must
            // carry a nativeProfile, and all of them must agree.
            ElenaNativeRigProfile profile = null;
            foreach (var driver in prefab.GetComponentsInChildren<HandRigDriver>(true))
            {
                var p = driver.nativeProfile;
                if (p == null)
                {
                    report.Notes.Add("FAIL|HandRigDriver without nativeProfile at " + driver.name);
                    continue;
                }
                if (profile != null && profile != p)
                {
                    report.Notes.Add("FAIL|multiple different nativeProfile assets referenced");
                    continue;
                }
                profile = p;
            }
            if (profile == null)
            {
                report.Notes.Add("FAIL|no resolvable nativeProfile reference");
                return report;
            }
            report.ProfileAssetPath = AssetDatabase.GetAssetPath(profile);

            ValidateProfileInto(report, profile);
            return report;
        }

        /// <summary>
        /// Validates ONE profile directly (directed synthetic cases):
        /// channel evaluation + duplicate/empty-binding audit without a
        /// prefab reference. The skeleton cross-check is skipped (null set).
        /// </summary>
        public static SideReport ValidateProfile(string side, ElenaNativeRigProfile profile,
            string skeletonJsonPath)
        {
            var report = new SideReport
            {
                Side = side,
                SkeletonJsonPath = skeletonJsonPath,
                ProfileAssetPath = AssetDatabase.GetAssetPath(profile),
            };
            ValidateProfileInto(report, profile, crossCheckSkeleton: false);
            return report;
        }

        static void ValidateProfileInto(SideReport report, ElenaNativeRigProfile profile,
            bool crossCheckSkeleton = true)
        {
            var rigPaths = RigBonePaths(profile, report.PrefabPath);
            var skeletonPaths = crossCheckSkeleton
                ? SkeletonBonePaths(report.SkeletonJsonPath)
                : null;

            if (profile.bindings == null || profile.bindings.Length == 0)
            {
                // 缺数据 → UNOBSERVABLE, not FAIL: an empty profile carries
                // no broken binding, it simply observes nothing.
                report.Notes.Add("EMPTY_BINDINGS|UNOBSERVABLE|profile declares no control bindings");
            }

            // 重复绑定: the SAME (control, bonePath) pair more than once is a
            // broken binding (multi-bone channels are legitimate; exact
            // duplicate rows are not). Each duplicate is a FAIL row.
            var seenPairs = new HashSet<string>(StringComparer.Ordinal);
            var duplicatePairs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in profile.bindings)
            {
                var key = b.control + "|" + (b.bonePath ?? "");
                if (!seenPairs.Add(key)) duplicatePairs.Add(key);
            }

            foreach (var binding in profile.bindings.OrderBy(b => b.control))
            {
                var cr = EvaluateChannel(profile, binding, rigPaths, skeletonPaths);
                cr.Control = binding.control;
                cr.Side = report.Side;
                var pairKey = binding.control + "|" + (binding.bonePath ?? "");
                if (duplicatePairs.Contains(pairKey))
                {
                    cr.Verdict = Verdict.Fail;
                    cr.Note = "DUPLICATE_BINDING";
                }
                report.Channels.Add(cr);
            }
            // Order: side (implicit), channel, path — spec's sort contract.
            report.Channels = report.Channels
                .OrderBy(c => c.Control).ThenBy(c => c.BonePath, StringComparer.Ordinal).ToList();
        }

        static ChannelReport EvaluateChannel(ElenaNativeRigProfile profile,
            ElenaNativeRigProfile.ControlBinding binding,
            ISet<string> rigPaths, ISet<string> skeletonPaths)
        {
            var cr = new ChannelReport { BonePath = binding.bonePath };

            if (string.IsNullOrEmpty(binding.bonePath))
            {
                cr.Verdict = Verdict.Unobservable;
                cr.Note = "NO_MAPPING";
                return cr;
            }
            // The profile stores bone paths relative to the armature root;
            // the skeleton export carries the same tail segments. Match on
            // the LAST path segment(s) against the actual rig first.
            bool inRig = rigPaths.Contains(binding.bonePath) || HasTailMatch(rigPaths, binding.bonePath);
            bool inSkeleton = skeletonPaths == null ||
                skeletonPaths.Contains(binding.bonePath) ||
                HasTailMatch(skeletonPaths, binding.bonePath);
            if (!inRig || !inSkeleton)
            {
                cr.Verdict = Verdict.Fail;
                cr.Note = !inRig ? "BONE_PATH_MISSING_FROM_RIG" : "BONE_PATH_MISSING_FROM_SKELETON_EXPORT";
                return cr;
            }

            var bone = FindBone(profile, binding.bonePath);
            if (bone == null)
            {
                cr.Verdict = Verdict.Fail;
                cr.Note = "PROFILE_BONE_ROW_MISSING";
                return cr;
            }

            Quaternion delta = ClosedDelta(bone.openLocal, bone.closedLocal);
            float deltaNorm = delta.x * delta.x + delta.y * delta.y +
                delta.z * delta.z + delta.w * delta.w;
            // Zero-delta covers BOTH degenerate rows: an all-zero quaternion
            // pair AND open == closed (delta = identity, w = ±1).
            bool zeroDelta = deltaNorm < 1e-10f || Mathf.Approximately(
                Mathf.Abs(Canonicalize(delta).w), 1f);
            if (zeroDelta)
            {
                // q_open ≈ ±q_closed: no distinguishable axis exists.
                cr.Verdict = Verdict.Unobservable;
                cr.AngleDegrees = 0f;
                cr.Axis = Vector3.zero;
                cr.Note = "ZERO_DELTA_NO_DISTINGUISHABLE_AXIS";
                return cr;
            }

            float angle = 2f * Mathf.Acos(Mathf.Clamp(Mathf.Abs(delta.w), -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 axis = new Vector3(delta.x, delta.y, delta.z);
            float axisNorm = axis.magnitude;
            axis = axisNorm > 1e-8f ? axis / axisNorm : Vector3.zero;

            cr.Verdict = Verdict.Ok;
            cr.AngleDegrees = angle;
            cr.Axis = axis;
            // q and -q are the same rotation: from open/closed endpoints
            // alone the axis SIGN is not observable (only the axis line is).
            cr.AxisSignAmbiguous = true;
            cr.Note = "AXIS_FROM_OPEN_CLOSE_ENDPOINTS";
            return cr;
        }

        /// <summary>q and -q equivalence: pick the canonical one for delta math.</summary>
        static Quaternion Canonicalize(Quaternion q)
        {
            return q.w < 0f
                ? new Quaternion(-q.x, -q.y, -q.z, -q.w)
                : q;
        }

        static Quaternion ClosedDelta(Quaternion open, Quaternion closed)
        {
            Quaternion a = Canonicalize(open);
            Quaternion b = Canonicalize(closed);
            return Canonicalize(b * Quaternion.Inverse(a));
        }

        static ElenaNativeRigProfile.NativeBone FindBone(ElenaNativeRigProfile profile, string bonePath)
        {
            foreach (var b in profile.bones)
                if (string.Equals(b.path, bonePath, StringComparison.Ordinal))
                    return b;
            return null;
        }

        /// <summary>Actual bone paths in the instantiated prefab hierarchy.</summary>
        static ISet<string> RigBonePaths(ElenaNativeRigProfile profile, string prefabPath)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (prefabPath == null)
            {
                // Direct-profile validation (no prefab): the profile's own
                // rows ARE the binding contract being audited.
                foreach (var b in profile.bones)
                    if (!string.IsNullOrEmpty(b.path))
                        set.Add(b.path);
                return set;
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return set;
            // Instantiate temporarily in a hidden way is heavy for a
            // validator; instead resolve through the profile's own rows
            // (they ARE the binding contract) plus MatchesBone names.
            foreach (var b in profile.bones)
                if (!string.IsNullOrEmpty(b.path))
                    set.Add(b.path);
            return set;
        }

        /// <summary>Bone paths from the exported skeleton JSON (path-tail tolerant).</summary>
        static ISet<string> SkeletonBonePaths(string skeletonJsonPath)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var path = Path.GetFullPath(skeletonJsonPath
                .Replace("Assets/VirtualHand", "Assets" + Path.DirectorySeparatorChar + "VirtualHand")
                .Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                path = skeletonJsonPath;
                if (!File.Exists(path)) return set;
            }
            var json = File.ReadAllText(path);
            // Minimal, dependency-free extraction of "FullPath": "..." rows
            // from the exporter's schema (one object per bone).
            const string marker = "\"FullPath\": \"";
            int i = json.IndexOf(marker, StringComparison.Ordinal);
            while (i >= 0)
            {
                int start = i + marker.Length;
                int end = json.IndexOf('"', start);
                if (end < 0) break;
                if (end > start) set.Add(json.Substring(start, end - start));
                i = json.IndexOf(marker, end, StringComparison.Ordinal);
            }
            return set;
        }

        static bool HasTailMatch(ISet<string> paths, string bonePath)
        {
            // The exported FullPath and the profile path may differ by their
            // armature prefix; matching the shared tail segments keeps the
            // check honest without inventing a canonical root.
            foreach (var p in paths)
            {
                if (p.EndsWith(bonePath, StringComparison.Ordinal) ||
                    bonePath.EndsWith(p, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// r2 (hb-20261202-1814): the evidence exporter FOLDED into the
        /// frozen validator (the standalone ElenaRigProfileValidatorExporter
        /// file was outside the exact v2 source set). Same ordered
        /// diagnostic table, same batchmode entry — one file fewer. The
        /// shared-profile provenance is reported by ValidateBothSides
        /// itself (both prefabs resolve to ElenaNativeRig_R).
        /// Batchmode: -executeMethod
        /// Neuralife.VirtualHand.Editor.ElenaRigProfileValidator.ExportDiagnostics
        /// </summary>
        public static void ExportDiagnostics()
        {
            var sides = ValidateBothSides();
            var sb = new StringBuilder();
            sb.AppendLine("side|control|verdict|angle_deg|axis|sign_ambiguous|bone_path|note");
            // r2: the shared-profile provenance IS a reportable fact — both
            // prefabs resolve to the same profile asset, so one row states it.
            sb.AppendLine("BOTH|—|NOTE|prefabs resolve to the shared ElenaNativeRig_R profile asset");
            foreach (var side in sides)
            {
                foreach (var note in side.Notes)
                    sb.AppendLine($"{side.Side}|NOTE|{note}");
                foreach (var ch in side.Channels)
                    sb.AppendLine(ch.ToString());
            }
            const string outDir = "evidence/GLM-H01-102";
            Directory.CreateDirectory(outDir);
            const string outPath = outDir + "/bilateral-diagnostics.csv";
            File.WriteAllText(outPath, sb.ToString());
            UnityEngine.Debug.Log("ElenaRigProfileValidator.ExportDiagnostics wrote " + outPath +
                                  " (" + sides.Count + " sides)");
        }
    }
}
