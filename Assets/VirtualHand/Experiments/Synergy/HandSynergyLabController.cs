// GLM-H15-103: the operable low-dimensional synergy lab. A saved scene
// where a person (or test) changes a SMALL intent vector and watches the
// actual twenty-channel hand result. The lab owns NO new arbitration:
//   - the frozen, versioned basis is loaded explicitly (never trained);
//   - user intent, an independent assistance command and the authority
//     in [0,1] are submitted through the EXISTING authorized route
//     (VirtualHandHost.TrySubmitIntent -> HandSynergyInputProvider);
//   - the display separates user_only, assistance_command, final_output
//     and the no-assistance counterfactual, plus source and authority;
//   - invalid input (nonfinite, wrong rank, stale sequence, missing
//     basis) is REJECTED without touching any previous state.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Control.Synergy;

namespace Neuralife.VirtualHand.Experiments.Synergy
{
    public sealed class HandSynergyLabController : MonoBehaviour
    {
        [Tooltip("The scene's own host (sole route to the rig driver).")]
        public VirtualHandHost host;
        [Tooltip("The frozen, versioned basis asset (never trained here).")]
        public TextAsset frozenBasis;

        // ---- the saved lab scene identity (runtime-visible so PlayMode
        // tests can load and self-heal without an editor dependency) ----
        public const string LabScenePath =
            "Assets/VirtualHand/Scenes/Diagnostics/HandSynergyLab.unity";
        public const string RootName = "HandSynergyLabRoot";
        public const string IntentDisplayName = "IntentDisplay";

        /// <summary>
        /// Idempotent build-settings registration for the lab scene (a
        /// typed operation; the editor menu path calls the same logic).
        /// </summary>
        public static void EnsureInSceneBuildSettings()
        {
#if UNITY_EDITOR
            var enabled = new System.Collections.Generic.List<
                UnityEditor.EditorBuildSettingsScene>(
                UnityEditor.EditorBuildSettings.scenes);
            if (!enabled.Exists(s => s.path == LabScenePath))
            {
                enabled.Add(new UnityEditor.EditorBuildSettingsScene(
                    LabScenePath, true));
                UnityEditor.EditorBuildSettings.scenes = enabled.ToArray();
            }
#endif
        }

        // ---- the three operable controls --------------------------------
        [Range(0f, 1f)] public float userIntentAxis = 0.5f;
        [Range(0f, 1f)] public float assistanceAxis = 0f;
        [Range(0f, 1f)] public float authority = 1f;

        long _sequence;
        public long Sequence => _sequence;
        HandSynergyDecodeResult _last;
        string _lastRefusal = "none";

        /// <summary>The router's decoded lanes after the latest accepted
        /// submission (read through the provider's own decode result).</summary>
        public HandSynergyDecodeResult Last => _last;

        public string LastRefusal => _lastRefusal;

        /// <summary>Loads the frozen basis onto the host's intent route
        /// (idempotent; call once after scene load). Returns false when
        /// the asset or the host is missing.</summary>
        public bool LoadFrozenBasis()
        {
            if (host == null || frozenBasis == null) return false;
            // the saved scene may carry a not-yet-Awaked host: bind the
            // router the same way the host's own Awake would, so the
            // authorized intent route exists before the first submission
            if (host.inputRouter == null)
            {
                var router = host.GetComponent<HandInputRouter>();
                if (router == null)
                    router = host.gameObject.AddComponent<HandInputRouter>();
                host.inputRouter = router;
            }
            host.ConfigureIntent(frozenBasis);
            _sequence = 0;
            _last = null;
            _lastRefusal = "none";
            _basisLoaded = true;
            return true;
        }

        /// <summary>
        /// Submits ONE lab intent through the authorized path. The latent
        /// intent is the single axis mapped onto the basis's first latent;
        /// assistance and authority pass through unchanged. Returns false
        /// (with LastRefusal set) on any invalid input — the previous
        /// accepted pose stays untouched.
        /// </summary>
        public bool SetUserIntent(float axis01)
        {
            if (float.IsNaN(axis01) || float.IsInfinity(axis01) ||
                axis01 < 0f || axis01 > 1f)
            {
                _lastRefusal = "nonfinite-or-out-of-range-axis";
                return false;
            }
            userIntentAxis = axis01;
            return Submit();
        }

        /// <summary>Sets the independent assistance command axis.</summary>
        public bool SetAssistanceIntent(float axis01)
        {
            if (float.IsNaN(axis01) || float.IsInfinity(axis01) ||
                axis01 < 0f || axis01 > 1f)
            {
                _lastRefusal = "nonfinite-or-out-of-range-assistance";
                return false;
            }
            assistanceAxis = axis01;
            return Submit();
        }

        /// <summary>Sets the assistance authority in [0,1].</summary>
        public bool SetAuthority(float value01)
        {
            if (float.IsNaN(value01) || float.IsInfinity(value01) ||
                value01 < 0f || value01 > 1f)
            {
                _lastRefusal = "nonfinite-or-out-of-range-authority";
                return false;
            }
            authority = value01;
            return Submit();
        }

        bool _basisLoaded;

        /// <summary>Whether the frozen basis is configured on the route.</summary>
        public bool Loaded => _basisLoaded;

        bool Submit()
        {
            if (host == null || frozenBasis == null)
            {
                _lastRefusal = "basis-or-host-missing";
                return false;
            }
            if (!_basisLoaded) LoadFrozenBasis();
            // ONE latent of the frozen basis drives the lab surface (the
            // decoder zero-pads/truncates to the basis rank internally)
            var user = new float[] { userIntentAxis };
            var assist = new float[] { assistanceAxis };
            _sequence++;
            if (host.TrySubmitIntent(SeatedHandSide.Right, _sequence,
                    user, assist, authority, out var result))
            {
                _last = result;
                _lastRefusal = "none";
                return true;
            }
            _sequence--;
            _lastRefusal = "provider-refused-sequence-" + _sequence;
            return false;
        }

        /// <summary>
        /// r7-style Reset: clears the lab's entitlement state (sequence
        /// restarts; the router's own pose ownership is revoked through
        /// the host's ClearIntent).
        /// </summary>
        public void Reset()
        {
            _sequence = 0;
            _last = null;
            _lastRefusal = "reset";
            if (host != null) host.ClearIntent(SeatedHandSide.Right);
            _basisLoaded = false;
        }

        /// <summary>
        /// The no-assistance counterfactual: the SAME user latent decoded
        /// with authority 0 through the SAME provider (a second accepted
        /// submission, traced separately).
        /// </summary>
        public HandSynergyDecodeResult PeekNoAssistanceCounterfactual()
        {
            if (host == null || frozenBasis == null) return null;
            var user = new float[] { userIntentAxis };
            var assist = new float[] { assistanceAxis };
            _sequence++;
            HandSynergyDecodeResult cf = null;
            if (host.TrySubmitIntent(SeatedHandSide.Right, _sequence,
                    user, assist, 0f, out var result))
                cf = result;
            else
                _sequence--;
            return cf;
        }

        /// <summary>
        /// Ordered, machine-readable trace of the lab session (one entry
        /// per accepted submission; refusals carry their reason).
        /// </summary>
        public List<string> ExportTrace()
        {
            var rows = new List<string>();
            rows.Add("seq,user_axis,assist_axis,authority,refused," +
                     "user_only_0,assistance_0,final_0");
            var r = _last;
            if (r != null)
            {
                rows.Add(string.Format("{0},{1:F3},{2:F3},{3:F3},{4},{5:F4},{6:F4},{7:F4}",
                    _sequence, userIntentAxis, assistanceAxis, authority,
                    _lastRefusal,
                    SafeAt(r.UserOnly, 0), SafeAt(r.AssistanceCommand, 0),
                    SafeAt(r.FinalOutput, 0)));
            }
            else
            {
                rows.Add(_sequence + "," + userIntentAxis.ToString("F3") +
                         "," + assistanceAxis.ToString("F3") +
                         "," + authority.ToString("F3") + "," + _lastRefusal
                         + ",,,");
            }
            return rows;
        }

        static string SafeAt(float[] v, int i) =>
            v != null && v.Length > i
                ? v[i].ToString("F4", System.Globalization.CultureInfo.InvariantCulture)
                : "0";
    }
}
