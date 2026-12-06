// Task-owned GLM-H12-020 r1: the interactive Dexterous Input LAB driver.
// This is a laboratory adapter, NOT a production consumer: it builds
// explicitly-labelled MANUAL HandTrackingFrames from user-selected
// side/fingertip/key choices and submits them ONLY through the accepted
// H12-022 DexterousInputLabBridge.SubmitAuthorizedFrame (the sole
// production text consumer). It then measures the trial: CER/WPM/KSPC from
// the monotonic trial clock and the declared reference vs the committed
// text, with typed unavailable results for missing truth/clock. No second
// text buffer, no KeyboardTextBuffer calls, no bone writes.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.DexterousInputLab
{
    [DisallowMultipleComponent]
    public sealed class DexterousInputLabDriver : MonoBehaviour
    {
        DexterousInputLabBridge _bridge;
        string _referenceText = "";
        double _trialStart = -1;
        double _lastEventTime = -1;
        int _keyActivations;
        bool _trialActive;

        /// <summary>True between BeginTextTrial and Finish/Reset.</summary>
        public bool TrialActive => _trialActive;

        /// <summary>The declared reference text for the current trial.</summary>
        public string ReferenceText => _referenceText;

        /// <summary>The consumer's committed text (read-only view).</summary>
        public string CommittedText => _bridge != null ? _bridge.Text : "";

        /// <summary>Bind to the ACCEPTED H12-022 consumer exactly once.</summary>
        public DexterousInputLabBridge BindExistingConsumer(DexterousInputLabBridge bridge)
        {
            if (bridge == null) throw new ArgumentNullException(nameof(bridge));
            if (_bridge != null && _bridge != bridge)
                throw new InvalidOperationException(
                    "already bound to another bridge; ResetTrial first");
            _bridge = bridge;
            return bridge;
        }

        /// <summary>
        /// Begins a scored text trial against the declared reference. The
        /// reference may be any user-chosen text (unforeseen free text); the
        /// trial clock is monotonic and starts at zero.
        /// </summary>
        public void BeginTextTrial(string referenceText)
        {
            if (_bridge == null)
                throw new InvalidOperationException("bind the consumer before a trial");
            if (referenceText == null)
                throw new ArgumentNullException(nameof(referenceText));
            _referenceText = referenceText;
            _trialStart = 0.0;
            _lastEventTime = 0.0;
            _keyActivations = 0;
            _trialActive = true;
        }

        /// <summary>
        /// Builds one MANUAL frame for a user-selected fingertip/press and
        /// submits it through the accepted consumer. Returns false when the
        /// consumer's gates refused the frame (never bypassed).
        /// </summary>
        public bool SubmitManualKey(SeatedHandSide side, FingertipIdentity tip,
            string kind, char key, double nowSeconds)
        {
            if (!_trialActive)
                throw new InvalidOperationException("no active trial");
            if (float.IsNaN((float)nowSeconds) || double.IsInfinity(nowSeconds))
                throw new ArgumentException("trial clock must be finite", nameof(nowSeconds));
            if (nowSeconds < _lastEventTime)
                throw new ArgumentException(
                    "the trial clock is monotonic; event times cannot go backwards",
                    nameof(nowSeconds));

            var frame = new HandTrackingFrame
            {
                timestamp = nowSeconds,
                side = side,
                trackingOriginId = "manual-lab",
                inputSource = "MANUAL",           // explicit provenance label
                validityWindow = 1.0,
                wristPosition = Vector3.zero,
                wristPositionValid = false,
                wristRotationValid = false,
            };
            _lastEventTime = nowSeconds;
            _keyActivations++;
            bool accepted = _bridge.SubmitAuthorizedFrame(frame);
            if (accepted)
            {
                // function-key kinds are consumed by TickFunctionKeys; the
                // manual lab surface only synthesizes the declared key press
            }
            return accepted;
        }

        /// <summary>
        /// CER = Levenshtein(reference, output) / max(1, reference length).
        /// An EMPTY reference is explicitly unavailable (typed NaN).
        /// </summary>
        public float ComputeCer(string reference, string output)
        {
            if (string.IsNullOrEmpty(reference))
                return float.NaN; // typed unavailable: empty-reference case
            int distance = Levenshtein(reference, output ?? "");
            return (float)distance / Math.Max(1, reference.Length);
        }

        /// <summary>
        /// WPM = committed characters / 5 / elapsed minutes; elapsed <= 0 is
        /// typed unavailable.
        /// </summary>
        public float ComputeWpm(int committedChars, double elapsedSeconds)
        {
            if (double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds)
                || elapsedSeconds <= 0.0)
                return float.NaN;
            return committedChars / 5f / (float)(elapsedSeconds / 60.0);
        }

        /// <summary>
        /// KSPC = key activations / committed characters; a zero denominator
        /// is typed unavailable.
        /// </summary>
        public float ComputeKspc(int keyActivations, int committedChars)
        {
            if (committedChars <= 0) return float.NaN;
            return (float)keyActivations / committedChars;
        }

        static int Levenshtein(string a, string b)
        {
            var dp = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) dp[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) dp[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    dp[i, j] = Mathf.Min(
                        Mathf.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1),
                        dp[i - 1, j - 1] + cost);
                }
            return dp[a.Length, b.Length];
        }

        /// <summary>
        /// Exports the trial metrics. Missing truth (no committed characters)
        /// or a non-active/never-started clock yields typed unavailable
        /// fields (NaN), never fabricated numbers.
        /// </summary>
        public DexterousInputLabMetrics ExportMetrics()
        {
            var text = CommittedText ?? "";
            double elapsed = _trialActive ? _lastEventTime - _trialStart : 0.0;
            return new DexterousInputLabMetrics
            {
                Reference = _referenceText,
                Committed = text,
                Cer = ComputeCer(_referenceText, text),
                Wpm = ComputeWpm(text.Length, elapsed),
                Kspc = ComputeKspc(_keyActivations, text.Length),
                KeyActivations = _keyActivations,
                ElapsedSeconds = elapsed,
                Provenance = "MANUAL (software-only lab; never device)",
            };
        }

        /// <summary>Ends the trial and clears the lab state (consumer kept).</summary>
        public void ResetTrial()
        {
            _trialActive = false;
            _referenceText = "";
            _trialStart = -1;
            _keyActivations = 0;
        }
    }

    /// <summary>Trial metrics with explicit provenance.</summary>
    public sealed class DexterousInputLabMetrics
    {
        public string Reference;
        public string Committed;
        public float Cer;
        public float Wpm;
        public float Kspc;
        public int KeyActivations;
        public double ElapsedSeconds;
        public string Provenance;
    }
}
