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
        // r3 (review hour11): consumer-history isolation — the baseline text
        // snapshot at BeginTextTrial; metrics only count the NEW commits of
        // this trial, never the consumer's accumulated prior text.
        string _baselineText = "";
        double _trialStart = -1;
        double _lastEventTime = -1;
        int _keyActivations;
        bool _trialActive;

        /// <summary>True between BeginTextTrial and Finish/Reset.</summary>
        public bool TrialActive => _trialActive;

        /// <summary>The declared reference text for the current trial.</summary>
        public string ReferenceText => _referenceText;

        /// <summary>
        /// r3: THIS trial's committed text — everything the consumer appended
        /// after the trial began (the consumer's prior history is excluded).
        /// </summary>
        public string CommittedText
        {
            get
            {
                if (_bridge == null) return "";
                var full = _bridge.Text ?? "";
                return _trialActive || _baselineText.Length <= full.Length
                    ? full.Substring(Mathf.Min(_baselineText.Length, full.Length))
                    : "";
            }
        }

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
        /// typable capability is the lab's real one (r5, review hour13):
        /// the 26 letters of the frozen QWERTY grid via letter tips plus
        /// SPACE via the accepted thumb channel; punctuation and other
        /// function keys are refused. Free text = any letter/space string.
        /// The trial clock is monotonic and starts at zero.
        /// </summary>
        public void BeginTextTrial(string referenceText)
        {
            if (_bridge == null)
                throw new InvalidOperationException("bind the consumer before a trial");
            if (referenceText == null)
                throw new ArgumentNullException(nameof(referenceText));
            _referenceText = referenceText;
            _baselineText = _bridge.Text ?? ""; // history isolation baseline
            _trialStart = 0.0;
            _lastEventTime = 0.0;
            _keyActivations = 0;
            _trialActive = true;
        }

        /// <summary>
        /// Builds one legal MANUAL frame for a user-selected fingertip/press
        /// and submits it through the accepted consumer. r2 (review hour10):
        /// the frame now carries a FULL legal joint array per the existing
        /// HandTrackingFrame contract — 32 joint slots with the selected
        /// tip's distal joint (ThumbTip=6/ IndexTip=11 / ... 1-based)
        /// positioned ON the key's frozen board-local rectangle (below the
        /// board plane = pressed), all ten validity slots true — so the
        /// ingress accepts it and the selected side/fingertip/key actually
        /// reaches text/trace/metrics.
        /// </summary>
        public bool SubmitManualKey(SeatedHandSide side, FingertipIdentity tip,
            string kind, char key, double nowSeconds)
        {
            if (!_trialActive)
                throw new InvalidOperationException("no active trial");
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
                throw new ArgumentException("trial clock must be finite", nameof(nowSeconds));
            if (nowSeconds < _lastEventTime)
                throw new ArgumentException(
                    "the trial clock is monotonic; event times cannot go backwards",
                    nameof(nowSeconds));
            if (tip.Side == FingertipIdentity.HandSide.Left && side != SeatedHandSide.Left
                || tip.Side == FingertipIdentity.HandSide.Right && side != SeatedHandSide.Right)
                throw new ArgumentException(
                    "tip side and frame side must agree", nameof(tip));
            // r3 (review hour11): kind must be a known phase and the key must
            // be on the frozen grid BEFORE the clock/activation counters move
            // — an invalid key or kind used to advance the trial clock and
            // pollute the WPM/KSPC denominators.
            if (kind != "Down" && kind != "Up")
                throw new ArgumentException(
                    "kind must be Down or Up", nameof(kind));
            // r3: an OFF-GRID key is a TYPED REFUSED FRAME (return false),
            // not an exception - the clock/activation counters never move.
            // r5 (review hour13): SPACE rides the accepted thumb channel
            // (thumbs hold space only - KeyboardContactIngress.HandleThumbDown
            // validates it by identity); the 26 letters stay on the frozen
            // A-Z grid. Any other key (punctuation, function keys outside
            // the lab's targets) is a refusal, never a silent miss.
            bool thumbSpace = key == ' ' &&
                              tip.Finger == FingertipIdentity.Kind.Thumb;
            if (key != ' ' && !IsOnFrozenGrid(key)) return false;
            if (key == ' ' && !thumbSpace) return false;

            // r4 (review hour12): NOTHING is committed before the consumer's
            // verdict - the frame is submitted first and the timing state
            // (clock + activation counter) only advances when the bridge
            // ACCEPTED it. A refused frame used to leave _lastEventTime
            // advanced (only the activation was rolled back), which shifted
            // the WPM denominator and the monotonic-clock gate.
            bool down = kind == "Down";
            var frame = BuildManualFrame(side, tip, key, nowSeconds, down);
            bool accepted = _bridge.SubmitAuthorizedFrame(frame);
            if (!accepted) return false;
            PoseLabTipFromFrame(frame, tip);

            _lastEventTime = nowSeconds;
            _keyActivations++;
            return true;
        }

        /// <summary>
        /// r14 (review hour0445): DISPLAY-ONLY tip follow owned by THIS
        /// task. The committed scene's hands are the task-built LabHand_*
        /// roots (board scale); the shared bridge's baseline follower
        /// looks for "Hand_L"/"Hand_R" and stays inert on the renamed
        /// roots. The authorized frame's pressed-tip pose is reached by
        /// BENDING the finger chain (_01 30%, _02 60%, _03 fully toward
        /// the target) so the mesh never stretches into a rod (r14 capture
        /// artifact) — all writes are world poses of the lab's own hand
        /// bones; the 20-control route is never touched.
        /// </summary>
        void PoseLabTipFromFrame(HandTrackingFrame frame, FingertipIdentity tip)
        {
            if (frame.jointPoses == null) return;
            int slot = DistalJointSlot(tip.Finger);
            if (slot >= frame.jointPoses.Length) return;
            if (frame.jointValidity == null || !frame.jointValidity[slot]) return;
            bool left = tip.Side == FingertipIdentity.HandSide.Left;
            var handRoot = transform.Find(left ? "LabHand_L" : "LabHand_R");
            if (handRoot == null) return; // baseline without prefabs still plays
            string prefix = FingerChainName(tip.Finger);
            if (prefix == null) return;
            string suffix = left ? ".L" : ".R";
            var tipBone = FindLabBone(handRoot, prefix + "_03" + suffix);
            if (tipBone == null) return;
            Vector3 target = frame.jointPoses[slot].position;
            Vector3 tipWorld = tipBone.position;
            var b02 = FindLabBone(handRoot, prefix + "_02" + suffix);
            var b01 = FindLabBone(handRoot, prefix + "_01" + suffix);
            if (b01 != null)
                b01.position = b01.position + (target - tipWorld) * 0.3f;
            if (b02 != null)
                b02.position = b02.position + (target - tipWorld) * 0.6f;
            tipBone.position = target;
        }

        static string FingerChainName(FingertipIdentity.Kind kind)
        {
            switch (kind)
            {
                case FingertipIdentity.Kind.Thumb: return "thumb_03";
                case FingertipIdentity.Kind.Index: return "index_03";
                case FingertipIdentity.Kind.Middle: return "middle_03";
                case FingertipIdentity.Kind.Ring: return "ring_03";
                case FingertipIdentity.Kind.Pinky: return "pinky_03";
                default: return null;
            }
        }

        static Transform FindLabBone(Transform root, string prefix)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(prefix, StringComparison.Ordinal))
                    return t;
            return null;
        }

        /// <summary>
        /// r7 (review hour15): the lab's FUNCTION-KEY scope — Backspace,
        /// Shift and the held auto-repeat ride the SAME production seam as
        /// a letter: the frame's pressed tip is placed on the dedicated
        /// function-key slot (FunctionKeyAt geometry), the accepted
        /// H12-103 runtime classifies and owns the semantics (Backspace
        /// deletes, Shift latches for the next letter chord, a hold
        /// beyond HoldSeconds fires long-press/auto-repeat). Held repeat
        /// is a DOWN with no Up this trial tick — the ingress closes the
        /// episode on the NEXT frame's exit or the consumer clock.
        /// </summary>
        public bool SubmitFunctionKey(SeatedHandSide side, FingertipIdentity tip,
            string functionKey, string kind, double nowSeconds)
        {
            if (functionKey != "Backspace" && functionKey != "Shift")
                throw new ArgumentException(
                    "functionKey must be Backspace or Shift",
                    nameof(functionKey));
            // the function-key slot position (board-local metres): the
            // column right of the letter field, rows 0/2 (Backspace/Shift)
            var slot = FunctionSlotWorld(functionKey == "Backspace" ? 0 : 2);
            return SubmitManualFrameOnBoard(side, tip, kind, slot, nowSeconds);
        }

        /// <summary>
        /// r7 (review hour15): a HELD key's auto-repeat — the operator
        /// keeps the finger down; the lab submits fresh Down frames at
        /// successive trial times (the production long-press ledger fires
        /// LongPressFired/AutoRepeat from the hold duration, and the
        /// driver-level repeat advances the trial clock honestly).
        /// </summary>
        public bool SubmitHeldRepeat(SeatedHandSide side, FingertipIdentity tip,
            char key, double nowSeconds)
        {
            // a held key is a Down WITHOUT an Up: the episode stays live,
            // the ingress's long-press ledger observes the hold duration
            return SubmitManualKey(side, tip, "Down", key, nowSeconds);
        }

        /// <summary>
        /// r7: the function-key slot centre (board-local metres) — the
        /// SAME columns FunctionKeyAt classifies (right of the letter
        /// field + one-key margin), row 0 = Backspace, row 2 = Shift.
        /// Depth: 5 mm BELOW the plane — inside EnterMeters (4 mm) and
        /// strictly inside the slab gate |n| &lt;= 6 mm (a float 6 mm
        /// press is 6000.00005 um — just outside the um gate).
        /// </summary>
        Vector3 FunctionSlotWorld(int row)
        {
            double left_um = FingertipFrameIngress.LetterFieldRightUM
                + FingertipFrameIngress.FunctionKeyMarginUM;
            float u = (float)(left_um + FingertipFrameIngress.FunctionKeySlotUM * 0.5) / 1e6f;
            float v = (float)(row * 19000f + 8500f) / 1e6f;
            return new Vector3(u, -0.005f, v);
        }

        /// <summary>
        /// r7: shared body of SubmitFunctionKey — a manual frame whose
        /// PRESSED tip sits on an arbitrary board-local point (the letter
        /// grid for SubmitManualKey, a function-key slot otherwise).
        /// Provenance and counters behave exactly like SubmitManualKey.
        /// </summary>
        bool SubmitManualFrameOnBoard(SeatedHandSide side, FingertipIdentity tip,
            string kind, Vector3 boardLocalPressed, double nowSeconds)
        {
            if (!_trialActive)
                throw new InvalidOperationException("no active trial");
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
                throw new ArgumentException("trial clock must be finite", nameof(nowSeconds));
            if (nowSeconds < _lastEventTime)
                throw new ArgumentException(
                    "the trial clock is monotonic; event times cannot go backwards",
                    nameof(nowSeconds));
            if (tip.Side == FingertipIdentity.HandSide.Left && side != SeatedHandSide.Left
                || tip.Side == FingertipIdentity.HandSide.Right && side != SeatedHandSide.Right)
                throw new ArgumentException(
                    "tip side and frame side must agree", nameof(tip));
            if (kind != "Down" && kind != "Up")
                throw new ArgumentException(
                    "kind must be Down or Up", nameof(kind));

            bool down = kind == "Down";
            var frame = BuildManualFrameOnBoard(side, tip, boardLocalPressed, nowSeconds, down);
            bool accepted = _bridge.SubmitAuthorizedFrame(frame);
            if (!accepted) return false;
            PoseLabTipFromFrame(frame, tip);
            _lastEventTime = nowSeconds;
            _keyActivations++;
            return true;
        }

        /// <summary>r7: BuildManualFrame with an explicit board-local
        /// pressed point (no key-character lookup).</summary>
        HandTrackingFrame BuildManualFrameOnBoard(SeatedHandSide side, FingertipIdentity tip,
            Vector3 boardLocalPressed, double nowSeconds, bool pressed)
        {
            var frame = new HandTrackingFrame
            {
                timestamp = nowSeconds,
                side = side,
                trackingOriginId = "manual-lab",
                inputSource = "MANUAL",   // explicit provenance, never DEVICE
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
            };
            for (int kind = 0; kind < 5; kind++)
            {
                int jointSlot = DistalJointSlot((FingertipIdentity.Kind)kind);
                bool isPressedTip = (int)tip.Finger == kind && pressed;
                // pressed tip: ON the target point VERBATIM (the caller
                // bakes the depth sign in: pressed = negative y, the same
                // convention KeyWorld returns); the other nine rest ABOVE
                // the board
                Vector3 world = isPressedTip
                    ? boardLocalPressed
                    : new Vector3(boardLocalPressed.x, 0.02f, boardLocalPressed.z);
                frame.jointPoses[jointSlot] = new Pose(world, Quaternion.identity);
                frame.jointValidity[jointSlot] = true;
            }
            return frame;
        }

        int _cancelEpoch;

        /// <summary>
        /// r5 (review hour13): submits an EPOCH-SWITCH frame - the accepted
        /// ingress treats a declared source switch as a typed cancel of
        /// EVERY live episode ("holds never leak across sources"), freeing
        /// the channels without any Up. The frame carries no press, so a
        /// cancel adds no text and counts no key; the trial clock still
        /// advances (an accepted user action).
        /// </summary>
        public bool SubmitCancel(SeatedHandSide side, FingertipIdentity tip,
            double nowSeconds)
        {
            if (!_trialActive)
                throw new InvalidOperationException("no active trial");
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
                throw new ArgumentException("trial clock must be finite", nameof(nowSeconds));
            if (nowSeconds < _lastEventTime)
                throw new ArgumentException(
                    "the trial clock is monotonic; event times cannot go backwards",
                    nameof(nowSeconds));
            if (tip.Side == FingertipIdentity.HandSide.Left && side != SeatedHandSide.Left
                || tip.Side == FingertipIdentity.HandSide.Right && side != SeatedHandSide.Right)
                throw new ArgumentException(
                    "tip side and frame side must agree", nameof(tip));

            var frame = new HandTrackingFrame
            {
                timestamp = nowSeconds,
                side = side,
                trackingOriginId = "manual-lab",
                inputSource = "MANUAL",
                // a UNIQUE epoch per cancel: each call is a new declared
                // source switch, so the ingress always runs its typed
                // CancelAllLiveEpisodes
                sourceSwitchReason = "manual-cancel-" + (++_cancelEpoch),
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
            };
            for (int kind = 0; kind < 5; kind++)
            {
                int slot = DistalJointSlot((FingertipIdentity.Kind)kind);
                frame.jointPoses[slot] = new Pose(KeyWorld('Q', -0.02f), Quaternion.identity);
                frame.jointValidity[slot] = true;
            }
            bool accepted = _bridge.SubmitAuthorizedFrame(frame);
            if (accepted) _lastEventTime = nowSeconds;
            return accepted;
        }

        /// <summary>r3: whether the key sits on the frozen QWERTY grid.</summary>
        static bool IsOnFrozenGrid(char key)
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            foreach (var row in rows)
                if (row.IndexOf(char.ToUpperInvariant(key)) >= 0) return true;
            return false;
        }

        /// <summary>
        /// r2: builds a COMPLETE legal frame — 32 joint slots, the selected
        /// tip's distal slot posed on the key (pressed below the board
        /// plane / released above it), the remaining nine tips at rest above
        /// the board — so FingertipFrameIngress.SubmitFrame accepts it.
        /// </summary>
        HandTrackingFrame BuildManualFrame(
            SeatedHandSide side, FingertipIdentity tip, char key,
            double nowSeconds, bool pressed)
        {
            var frame = new HandTrackingFrame
            {
                timestamp = nowSeconds,
                side = side,
                trackingOriginId = "manual-lab",
                inputSource = "MANUAL",   // explicit provenance, never DEVICE
                validityWindow = 1.0,
                jointPoses = new Pose[32],
                jointValidity = new bool[32],
            };
            // the frozen QWERTY grid: the pressed key's board-local rectangle
            for (int kind = 0; kind < 5; kind++)
            {
                int jointSlot = DistalJointSlot((FingertipIdentity.Kind)kind);
                // r2: ONLY the selected tip takes the key position (when
                // pressed); the other nine tips rest ABOVE the board -
                // otherwise every tip presses this key simultaneously
                // (e.g. a thumb space commit). KeyWorld's Y already flips
                // the depth sign (pressed = BELOW the board plane).
                bool isPressedTip = (int)tip.Finger == kind && pressed;
                Vector3 world = isPressedTip
                    ? KeySurface(key, 0.006f)
                    : KeySurface(key, -0.02f);
                frame.jointPoses[jointSlot] = new Pose(world, Quaternion.identity);
                frame.jointValidity[jointSlot] = true;
            }
            return frame;
        }

        /// <summary>
        /// The frozen QWERTY grid key position (board-local), mirroring the
        /// accepted GLM-H12-022 test grid.
        /// </summary>
        Vector3 KeyWorld(char key, float depth)
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            long[] offsets = { 0, 4750, 14250 };
            for (int row = 0; row < 3; row++)
            {
                int col = rows[row].IndexOf(char.ToUpperInvariant(key));
                if (col < 0) continue;
                float u = (offsets[row] + (col + 0.5f) * 19000f) / 1e6f;
                float v = (row * 19000f + 8500f) / 1e6f;
                return new Vector3(u, -depth, v);
            }
            throw new ArgumentException(
                "key not on the frozen QWERTY grid", nameof(key));
        }

        /// <summary>
        /// r5: dispatches the surface position for a key - SPACE sits on its
        /// own bar below the letter field, letters on the frozen grid.
        /// </summary>
        Vector3 KeySurface(char key, float depth)
        {
            return key == ' ' ? SpaceWorld(depth) : KeyWorld(key, depth);
        }

        /// <summary>
        /// r5: the space bar's board-local rectangle - centred under the
        /// letter field, outside the A-Z grid rows. The accepted thumb
        /// channel validates SPACE by identity (declared space), so the
        /// bar position only needs to sit inside the board slab.
        /// </summary>
        Vector3 SpaceWorld(float depth)
        {
            return new Vector3(0.1f, -depth, -0.005f);
        }

        /// <summary>ThumbTip-1=5, IndexTip-1=10, ..., LittleTip-1=25.</summary>
        static int DistalJointSlot(FingertipIdentity.Kind kind)
        {
            switch (kind)
            {
                case FingertipIdentity.Kind.Thumb: return 5;
                case FingertipIdentity.Kind.Index: return 10;
                case FingertipIdentity.Kind.Middle: return 15;
                case FingertipIdentity.Kind.Ring: return 20;
                case FingertipIdentity.Kind.Pinky: return 25;
                default: return 25;
            }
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
                Provenance = "MANUAL letters + thumb-space (frozen QWERTY " +
                             "grid; software-only lab, never device)",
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

        // ---- r2 (review hour10): operable in-scene manual input UI -------
        string _uiSide = "Left";
        string _uiTip = "Index";
        string _uiKey = "H";
        string _uiReference = "hello";
        GUIStyle _uiStyle;

        /// <summary>
        /// On-scene operable panel: side/fingertip/key pickers, reference
        /// field, Begin/Finish/Reset and a Press-key button. A user runs a
        /// complete scored trial in the saved scene without test code.
        /// </summary>
        /// <summary>
        /// r6: public GUI field handlers - the test drives the SAME methods
        /// the OnGUI controls invoke (the H15-103 r6 accepted pattern: the
        /// tested path IS the rendered path).
        /// </summary>
        public void OnGuiKeyField(string text) { _uiKey = text; }

        public void OnGuiReferenceField(string text) { _uiReference = text; }

        public void OnGuiSideSelected(string side) { _uiSide = side; }

        public void OnGuiTipSelected(string tip)
        {
            var tips = new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" };
            AssertTipName(tip);
            _uiTip = tip;
        }

        static void AssertTipName(string tip)
        {
            if (System.Array.IndexOf(
                    new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" }, tip) < 0)
                throw new ArgumentException(
                    "tip must be Thumb/Index/Middle/Ring/Pinky", nameof(tip));
        }

        public void OnGuiBeginTrial() { BeginTextTrial(_uiReference); }

        public void OnGuiFinish()
        {
            var metrics = ExportMetrics();
            Debug.Log("[DexterousInputLabDriver] CER=" + metrics.Cer.ToString("0.00") +
                      " WPM=" + metrics.Wpm.ToString("0.0") + " KSPC=" + metrics.Kspc.ToString("0.00") +
                      " committed='" + metrics.Committed + "'");
        }

        double _lastGuiEventTime = double.NegativeInfinity;

        /// <summary>
        /// r6 (review hour14): the Press-key button's handler, extracted so
        /// the test drives the SAME GUI path a user clicks (no API-only
        /// shortcut). r6 semantics: a SINGLE space survives - the thumb
        /// channel types it through the accepted runtime, so the saved
        /// scene can produce free text with word gaps. Anything longer
        /// than one character (or empty) is guarded BEFORE indexing [0].
        /// r7 (review hour15): the GUI clock NO LONGER advances when the
        /// Down is REFUSED — the refused Down returns false without
        /// touching _lastGuiEventTime, no Up is submitted, and the next
        /// valid event's baseline is unpolluted (a refused event used to
        /// push the baseline +0.15 ms and fire a stray Up).
        /// </summary>
        public bool OnGuiPressKey()
        {
            var rawKey = _uiKey ?? "";
            var keyText = rawKey.Length == 1 ? rawKey : rawKey.Trim();
            if (keyText.Length != 1)
            {
                Debug.Log("[DexterousInputLabDriver] type exactly one key");
                return false;
            }
            var side = _uiSide == "Left" ? SeatedHandSide.Left : SeatedHandSide.Right;
            var tipSide = _uiSide == "Left"
                ? FingertipIdentity.HandSide.Left : FingertipIdentity.HandSide.Right;
            var tipKind = (FingertipIdentity.Kind)System.Array.IndexOf(
                new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" }, _uiTip);
            var tip = new FingertipIdentity(tipSide, tipKind);
            // consecutive clicks must issue strictly increasing times: the
            // previous Up lands +0.05 after ITS Down, so a fresh
            // Time.timeAsDouble baseline could run BACKWARDS - anchor on
            // the last issued GUI time instead
            double clock = Math.Max(
                Time.timeAsDouble + 1.0, _lastGuiEventTime + 0.1);
            // space has no case: submit as-is, letters go upper-grid
            var key = keyText[0] == ' '
                ? ' '
                : char.ToUpperInvariant(keyText[0]);
            // r7: the Down verdict GATES everything - a refused Down
            // commits NO state (no clock advance, no stray Up)
            if (!SubmitManualKey(side, tip, "Down", key, clock))
            {
                Debug.Log("[DexterousInputLabDriver] key refused: '" +
                          rawKey + "' (off-grid / not typeable)");
                return false;
            }
            _lastGuiEventTime = clock + 0.05;
            SubmitManualKey(side, tip, "Up", key, clock + 0.05);
            return true;
        }

        /// <summary>r7 (review hour15): the Backspace/Shift buttons'
        /// handler — the SAME GUI-handler pattern: the tested path IS the
        /// rendered path. The pressed tip lands on the dedicated
        /// function-key slot and the accepted H12-103 runtime owns the
        /// semantics (Backspace deletes, Shift latches for the next
        /// chord). Down+Up on the slot (a tap).</summary>
        public bool OnGuiFunctionKey(string functionKey)
        {
            var side = _uiSide == "Left" ? SeatedHandSide.Left : SeatedHandSide.Right;
            var tipSide = _uiSide == "Left"
                ? FingertipIdentity.HandSide.Left : FingertipIdentity.HandSide.Right;
            var tipKind = (FingertipIdentity.Kind)System.Array.IndexOf(
                new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" }, _uiTip);
            var tip = new FingertipIdentity(tipSide, tipKind);
            double clock = Math.Max(
                Time.timeAsDouble + 1.0, _lastGuiEventTime + 0.1);
            if (!SubmitFunctionKey(side, tip, functionKey, "Down", clock))
            {
                Debug.Log("[DexterousInputLabDriver] function key refused: " +
                          functionKey);
                return false;
            }
            _lastGuiEventTime = clock + 0.05;
            SubmitFunctionKey(side, tip, functionKey, "Up", clock + 0.05);
            return true;
        }

        /// <summary>r7: the Hold-repeat button's handler — a Down with no
        /// Up (the episode stays live; the production long-press ledger
        /// fires the repeat from the hold duration).</summary>
        public bool OnGuiHeldRepeat()
        {
            var side = _uiSide == "Left" ? SeatedHandSide.Left : SeatedHandSide.Right;
            var tipSide = _uiSide == "Left"
                ? FingertipIdentity.HandSide.Left : FingertipIdentity.HandSide.Right;
            var tipKind = (FingertipIdentity.Kind)System.Array.IndexOf(
                new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" }, _uiTip);
            var tip = new FingertipIdentity(tipSide, tipKind);
            double clock = Math.Max(
                Time.timeAsDouble + 1.0, _lastGuiEventTime + 0.1);
            var rawKey = _uiKey ?? "";
            var keyText = rawKey.Length == 1 ? rawKey : rawKey.Trim();
            if (keyText.Length != 1)
            {
                Debug.Log("[DexterousInputLabDriver] type exactly one key");
                return false;
            }
            var key = keyText[0] == ' '
                ? ' '
                : char.ToUpperInvariant(keyText[0]);
            if (!SubmitHeldRepeat(side, tip, key, clock))
            {
                Debug.Log("[DexterousInputLabDriver] held repeat refused: '" +
                          rawKey + "'");
                return false;
            }
            _lastGuiEventTime = clock;
            return true;
        }

        private void OnGUI()
        {
            if (_uiStyle == null)
                _uiStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };

            GUI.Box(new Rect(8f, 8f, 300f, 260f), GUIContent.none);
            GUILayout.BeginArea(new Rect(14f, 14f, 288f, 248f));
            GUILayout.Label("DEXTEROUS INPUT LAB — MANUAL trial", _uiStyle);

            GUILayout.BeginHorizontal();
            GUILayout.Label("side", GUILayout.Width(40f));
            if (GUILayout.Button(_uiSide, GUILayout.Width(60f)))
                _uiSide = _uiSide == "Left" ? "Right" : "Left";
            GUILayout.Label("tip", GUILayout.Width(24f));
            if (GUILayout.Button(_uiTip, GUILayout.Width(70f)))
            {
                var tips = new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" };
                _uiTip = tips[(System.Array.IndexOf(tips, _uiTip) + 1) % 5];
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("key", GUILayout.Width(24f));
            _uiKey = GUILayout.TextField(_uiKey, GUILayout.Width(60f));
            GUILayout.Label("reference", GUILayout.Width(64f));
            _uiReference = GUILayout.TextField(_uiReference);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Begin trial", GUILayout.Width(90f)))
                OnGuiBeginTrial();
            if (_trialActive && GUILayout.Button("Press key", GUILayout.Width(80f)))
                OnGuiPressKey();
            if (_trialActive && GUILayout.Button("Backspace", GUILayout.Width(80f)))
                OnGuiFunctionKey("Backspace");
            if (_trialActive && GUILayout.Button("Shift", GUILayout.Width(60f)))
                OnGuiFunctionKey("Shift");
            if (_trialActive && GUILayout.Button("Hold repeat", GUILayout.Width(90f)))
                OnGuiHeldRepeat();
            if (GUILayout.Button("Finish", GUILayout.Width(60f)))
                OnGuiFinish();
            GUILayout.EndHorizontal();

            GUILayout.Label("committed: '" + CommittedText + "'", _uiStyle);
            GUILayout.Label("source: MANUAL (software-only lab)", _uiStyle);
            GUILayout.EndArea();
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
