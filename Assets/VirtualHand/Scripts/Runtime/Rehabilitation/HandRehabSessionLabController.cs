// Task-owned GLM-H17-121 r1: a saved, user-operable rehabilitation session
// lab. The controller couples the ACCEPTED RehabExerciseProfile /
// HandExercisePattern / RehabSessionRecorder data modules to the diagnostic
// HandJointLab read: the pattern renders an animated TARGET pose, and a
// repetition only COUNTS when the OBSERVED actual hand output (the controls
// the user/route actually drove into the lab) tracks the target through the
// closing/holding phase within tolerance. Target-only playback scores zero
// patient contribution by construction: with no observed input the tracker
// never leaves the "no observation" state, so Step()'s repetition is
// recorded as an assisted/failed cycle, never a success. No second rig
// writer, no bone writes: observed state is read through the lab's own
// GetControl.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    [DisallowMultipleComponent]
    public sealed class HandRehabSessionLabController : MonoBehaviour
    {
        /// <summary>Session lifecycle (spec functions).</summary>
        public enum SessionState
        {
            Idle,
            Running,
            Paused,
            Finished,
        }

        [Header("Wiring (saved scene)")]
        public HandJointLab lab;

        [Header("Session configuration")]
        public float targetTolerance = 0.25f;
        public float assistanceFraction; // 0 = fully voluntary

        HandExercisePattern _pattern;
        RehabExerciseProfile _profile;
        RehabSessionRecorder _recorder;
        SessionState _state = SessionState.Idle;
        float _patternClock;
        float _cadence;
        // observation tracking for the CURRENT repetition
        bool _closingObserved;
        bool _holdingObserved;
        int _countedRepetitions;
        readonly List<string> _trace = new List<string>();
        string _sourceLabel = "MANUAL";
        // GLM-H17-124 r2 (review hour1715): the source SNAPSHOT for the
        // CURRENT repetition cycle, frozen when the cycle's Closing phase
        // is first observed. The session-wide label stays mutable (the UI
        // can relabel future samples), but a counted cycle is attributed
        // to the source that was live when IT started — and labelled
        // mixed-source when the label changed during it.
        string _cycleSource = "MANUAL";
        bool _cycleSourceChanged;
        bool _cycleSourceFrozen;

        public SessionState State => _state;
        public HandExercisePattern Pattern => _pattern;
        public RehabSessionRecorder Recorder => _recorder;
        public int CountedRepetitions => _countedRepetitions;
        public IReadOnlyList<string> Trace => _trace;

        /// <summary>
        /// Selects the exercise (profile + pattern) for the next session.
        /// Rejected while a session is running — select, then start.
        /// </summary>
        public void SelectPattern(RehabExerciseProfile profile, HandExercisePattern pattern)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (pattern == null) throw new ArgumentNullException(nameof(pattern));
            if (_state == SessionState.Running || _state == SessionState.Paused)
                throw new InvalidOperationException(
                    "cannot reselect a pattern while a session is running; pause or finish first");
            _profile = profile;
            _pattern = pattern;
            _cadence = Mathf.Max(1f, profile.CadencePerMinute);
            _trace.Clear();
            _trace.Add("SELECT profile=" + profile.ProfileId + " pattern=" + pattern.PatternId +
                " source=" + _sourceLabel);
        }

        /// <summary>
        /// r2 (review hour08): TRUSTED provenance labels only. A free-form
        /// string let a caller label software input as DEVICE. The accepted
        /// set mirrors the spec data_contract provenance list; anything else
        /// is a typed refusal.
        /// </summary>
        public static readonly string[] TrustedSourceLabels =
        {
            "MANUAL", "REPLAY", "MODEL_PREDICTION", "ASSISTANCE", "FINAL_OUTPUT",
        };

        /// <summary>
        /// Labels the provenance of the CURRENT observed input. Only the
        /// spec's provenance set is trusted — DEVICE and other free-form
        /// labels are refused, so software input can never masquerade as a
        /// device measurement.
        /// </summary>
        public void SetSourceLabel(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
                throw new ArgumentException("source label is required", nameof(source));
            string normalized = source.ToUpperInvariant();
            if (System.Array.IndexOf(TrustedSourceLabels, normalized) < 0)
                throw new ArgumentException(
                    "untrusted provenance label '" + source + "': use one of " +
                    string.Join(", ", TrustedSourceLabels), nameof(source));
            _sourceLabel = normalized;
        }

        /// <summary>Starts (or restarts) the session with a fresh recorder.</summary>
        public void StartSession()
        {
            if (_profile == null || _pattern == null)
                throw new InvalidOperationException(
                    "select a pattern before starting a session");
            if (lab == null || !lab.IsBound)
                throw new InvalidOperationException("the lab must be bound before a session starts");
            _recorder = new RehabSessionRecorder(_profile, "session-" + Time.unscaledTime.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            _state = SessionState.Running;
            _patternClock = 0f;
            _closingObserved = false;
            _holdingObserved = false;
            _countedRepetitions = 0;
            _activePatientInputSeq = 0;
            _mirrorWriteSeq = 0;
            // GLM-H17-124 r2: the cycle-source snapshot re-arms per session
            _cycleSource = _sourceLabel;
            _cycleSourceChanged = false;
            _cycleSourceFrozen = false;
            // r4: a new session re-arms the authorized credential bar —
            // the chain keeps its epoch/revision across sessions, so the
            // first qualifying frame of THIS session must be newer than
            // whatever the previous session qualified on
            _lastQualifiedRevision = 0;
            _lastQualifiedEpoch = 0;
            // r5/r6 (reviews hour10+hour12): resetting the bar to 0 would
            // let a snapshot that was ALREADY live before the session
            // started qualify as this session's first patient input. The
            // per-side session-start watermark records each side's chain
            // position so only frames published AT or AFTER the session
            // — on that side — can qualify.
            CaptureSessionStartWatermark();
            _trace.Add("START " + _recorder.SessionId +
                " watermarkL=(" + SessionStartEpoch(SeatedHandSide.Left) +
                "," + SessionStartRevision(SeatedHandSide.Left) + ")" +
                " watermarkR=(" + SessionStartEpoch(SeatedHandSide.Right) +
                "," + SessionStartRevision(SeatedHandSide.Right) + ")");
        }

        // ---- r? GLM-H17-122: mirror contribution isolation -----------------
        // While a mirror-therapy adapter is attached and armed, the TARGET
        // side's observed controls are MIRROR_DERIVED display motion, so
        // they are excluded from voluntary scoring: mirror-only animation
        // counts zero voluntary successes. An optional explicit target-side
        // patient input restores scoring ONLY through a REGISTERED INPUT
        // EVENT — with source, side and a timestamp — and the NEXT mirror
        // write to the target side REVOKES it again (r2, review hour17: a
        // persistent flag let a mirrored pose pose as "active patient").

        /// <summary>The mirror adapter whose target side is excluded from
        /// voluntary scoring (null = no mirror active; normal scoring).
        /// Subscribing the adapter's mirror-write notification keeps the
        /// revocation automatic.</summary>
        public MirrorExerciseLabAdapter MirrorAdapter
        {
            get => _mirrorAdapter;
            set
            {
                if (_mirrorAdapter != null)
                    _mirrorAdapter.TargetSideWritten -= OnMirrorWroteTarget;
                _mirrorAdapter = value;
                if (_mirrorAdapter != null)
                    _mirrorAdapter.TargetSideWritten += OnMirrorWroteTarget;
            }
        }
        private MirrorExerciseLabAdapter _mirrorAdapter;

        /// <summary>Monotonic sequence of the last REGISTERED active-
        /// patient input event (0 = none yet). A counter, not a clock:
        /// multiple events can land in ONE frame and order still holds.</summary>
        long _activePatientInputSeq;

        /// <summary>
        /// r4 (review 2026-12-07 substantive): the authorized-input chain
        /// the eligibility credential comes from. The lab's own controls
        /// can be written by ANY software caller, so target-side movement
        /// alone is NOT patient evidence — the movement must be backed by
        /// a fresh authorized-input publication (Revision advancing) on
        /// the target side. Null wiring (no scene host) => registration is
        /// conservatively refused, exactly as the review allows.
        /// </summary>
        public VirtualHandHost authorizedInputHost;

        /// <summary>r4: authorized Revision at the last ACCEPTED active-
        /// patient registration (the credential bar the next one must
        /// clear). A frozen/stale chain cannot qualify.</summary>
        long _lastQualifiedRevision;

        /// <summary>r4: authorized Epoch at the last ACCEPTED registration
        /// (epoch may also advance; both must be seen together).</summary>
        long _lastQualifiedEpoch;

        /// <summary>Monotonic sequence of the last mirror write to the
        /// target side (0 = none yet).</summary>
        long _mirrorWriteSeq;

        /// <summary>Shared monotonic event ordering for input events vs.
        /// mirror writes (last writer wins, whatever the frame).</summary>
        static long _orderSeq;

        /// <summary>
        /// r10 (review 20261207-hour1545): the OPTIONAL active-patient
        /// scoring path is CONSERVATIVELY DISABLED. Value comparisons
        /// (frame content vs lab state, r9) can never prove that the
        /// authorized frame CAUSED the observed target-side motion:
        /// lab.SetControl is not wired to the sole authorized input
        /// chain, so any software caller can stage matching numbers and
        /// the causal link is unverifiable from the outside. Until the
        /// router owner freezes a public API that makes the authorized
        /// frame the ONLY writer of the lab's target-side controls, this
        /// lab keeps both-hands MIRROR training with the conservative
        /// mirror-side exclusion standing for the whole session — no
        /// voluntary credit is ever granted on unprovable evidence, and
        /// every registration attempt is traced honestly as disabled.
        /// Re-enable only after the Codex-owned interface freeze lands
        /// (the review's option b).
        /// </summary>
        public bool RegisterActivePatientInput(HandSide side)
        {
            var target = MirrorAdapter != null ? MirrorAdapter.TargetSide
                : (HandSide?)null;
            _trace.Add("ACTIVE_PATIENT disabled side=" + side +
                " target=" + target +
                " reason=causal-link-unprovable-without-frozen-api" +
                " (conservative exclusion stands) seq=" + _orderSeq);
            return false;
        }

        /// <summary>
        /// r6 (review 20261207-hour12): the whitelist of authorized
        /// sources that may count as ACTIVE patient input. Only MANUAL
        /// (a deliberate live software action in this lab) and DEVICE (a
        /// real tracked measurement, when the host grants it) qualify.
        /// Replay is theater; Inference/Assistance are predictive or
        /// machine-assisted, not the patient's own action; FinalOutput
        /// is a composed lane, never a provenance of voluntary motion.
        /// </summary>
        static bool ActivePatientSourceAllowed(
            AuthorizedHandInputSource source)
        {
            return source == AuthorizedHandInputSource.Manual ||
                   source == AuthorizedHandInputSource.Device;
        }

        /// <summary>
        /// r9 (review 20261207-hour15): the frame-content-vs-lab match
        /// <summary>
        /// r5/r6 (reviews hour10+hour12): the session-start credential bar,
        /// PER SIDE. A snapshot at/below its OWN side's bar belongs to a
        /// previous session (or a pre-session replay) and cannot qualify
        /// as this session's patient input. Per-side matters: a global
        /// max would let the HEALTHY side's high revision suppress the
        /// patient side's lower but genuinely FRESH frame.
        /// </summary>
        readonly Dictionary<SeatedHandSide, (long epoch, long revision)>
            _sessionStartWatermark = new
            Dictionary<SeatedHandSide, (long, long)>();

        long SessionStartEpoch(SeatedHandSide side) =>
            _sessionStartWatermark.TryGetValue(side, out var w)
                ? w.epoch : 0;

        long SessionStartRevision(SeatedHandSide side) =>
            _sessionStartWatermark.TryGetValue(side, out var w)
                ? w.revision : 0;

        void CaptureSessionStartWatermark()
        {
            _sessionStartWatermark.Clear();
            if (authorizedInputHost == null) return;
            foreach (SeatedHandSide s in new[]
                { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                if (!authorizedInputHost.TryGetAuthorizedInputSnapshot(
                        s, out var s0) || !s0.Active) continue;
                _sessionStartWatermark[s] = (s0.Epoch, s0.Revision);
            }
        }

        /// <summary>Called by the adapter after EVERY mirror write to the
        /// target side — revokes any active-patient eligibility.</summary>
        void OnMirrorWroteTarget()
        {
            _mirrorWriteSeq = ++_orderSeq;
        }

        /// <summary>
        /// GLM-H17-122: the side whose observed controls are currently
        /// EXCLUDED from voluntary scoring (the mirror's target side), or
        /// null when no mirror is armed. The exclusion stands unless a
        /// registered active-patient input event is NEWER than the last
        /// mirror write — an event, never a persistent flag.
        /// </summary>
        public HandSide? VoluntaryExcludedSide()
        {
            // r10 (review hour1545): the active-patient path is
            // conservatively disabled — the mirror-side exclusion stands
            // for the WHOLE session because no registration can prove
            // its causal link yet.
            if (MirrorAdapter == null) return null;
            return MirrorAdapter.TargetSide;
        }

        /// <summary>Pauses dose accounting (recorded by the recorder).</summary>
        public void PauseSession()
        {
            if (_state != SessionState.Running) return;
            _recorder.Pause();
            _state = SessionState.Paused;
            _trace.Add("PAUSE t=" + _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>Resumes a paused session.</summary>
        public void ResumeSession()
        {
            if (_state != SessionState.Paused) return;
            _recorder.Resume();
            _state = SessionState.Running;
            _trace.Add("RESUME t=" + _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The spec entry point: records the OBSERVED actual pose (the
        /// controls currently in the lab, i.e. what the route/user actually
        /// drove) and checks it against the current phase's target. Called by
        /// the controller's own fixed update; public for tests.
        /// GLM-H17-124: a match is recorded as SOFTWARE OUTPUT (the source
        /// label goes into the REP trace line); it is never reported as
        /// verified voluntary patient contribution — value equality with
        /// the target proves nothing about who wrote the lab controls.
        /// </summary>
        public void RecordObservedPose()
        {
            if (_recorder == null || _state != SessionState.Running) return;
            var phase = _recorder.Phase;
            bool inScoringPhase = phase == RehabSessionRecorder.RepetitionPhase.Closing
                || phase == RehabSessionRecorder.RepetitionPhase.Holding;
            if (!inScoringPhase) return;

            var target = CurrentTarget();
            // the observed hand state: every pattern channel read from the lab
            float worst = 0f;
            // GLM-H17-124 r3 (review hour1745): freeze the cycle's source
            // attribution at the cycle's FIRST SCORING SAMPLE — any phase,
            // not only Closing (a caller could switch labels before Closing
            // and escape the mixed-source marking). Afterwards, every
            // sample compares the live label against the frozen one: any
            // difference inside the cycle marks the whole cycle
            // mixed-source, and earlier samples can never be re-branded.
            if (!_cycleSourceFrozen)
            {
                _cycleSource = _sourceLabel;
                _cycleSourceChanged = false;
                _cycleSourceFrozen = true;
            }
            if (_sourceLabel != _cycleSource) _cycleSourceChanged = true;
            // GLM-H17-122: the mirror's target side carries MIRROR_DERIVED
            // display motion — excluded from voluntary scoring entirely, so
            // a mirrored image can never masquerade as patient movement.
            var side = _profile.Side == RehabSide.Left ? HandSide.Left : HandSide.Right;
            if (VoluntaryExcludedSide() == side) return;
            for (int i = 0; i < _pattern.Channels.Count; i++)
            {
                float observed = lab.GetControl(side, _pattern.Channels[i]);
                worst = Mathf.Max(worst, Mathf.Abs(observed - target[i]));
            }
            bool tracked = worst <= targetTolerance;
            if (phase == RehabSessionRecorder.RepetitionPhase.Closing) _closingObserved |= tracked;
            if (phase == RehabSessionRecorder.RepetitionPhase.Holding) _holdingObserved |= tracked;
        }

        /// <summary>
        /// Finishes the session and builds the record. r2 (review hour08):
        /// the record separates TARGET CYCLES (what the pattern animated,
        /// recorder count — possibly including untracked cycles) from
        /// OBSERVED SUCCESSES (CountedRepetitions — cycles the user's own
        /// hand output actually tracked), so a target-only cycle can never
        /// be presented as a completed exercise.
        /// </summary>
        public RehabSessionRecord FinishSession()
        {
            if (_recorder == null)
                throw new InvalidOperationException("no session to finish");
            _trace.Add("FINISH targetCycles=" + _recorder.CompletedRepetitions +
                " softwareMatchedCycles=" + _countedRepetitions +
                " verifiedVoluntaryCycles=0" +
                " (no causal authorized-frame link; conservative)" +
                " source=" + _sourceLabel);
            _state = SessionState.Finished;
            var record = _recorder.BuildRecord();
            // r2: explicit separation on the record itself — the recorder's
            // count is the TARGET cycle count, not a patient-success claim.
            record.TrainingMode = record.TrainingMode ?? _profile.TrainingMode.ToString();
            record.Provenance = RehabSessionRecorder.SessionProvenance;
            TargetCycles = _recorder.CompletedRepetitions;
            ObservedSuccesses = _countedRepetitions;
            return record;
        }

        /// <summary>r2: target-animated cycles (never a success claim).</summary>
        public int TargetCycles { get; private set; }

        /// <summary>r2: repetitions the OBSERVED hand output tracked.
        /// GLM-H17-124 (review 20261207-hour16): this is a SOFTWARE-MATCH
        /// count only — value equality with the pattern target proves
        /// nothing about WHO drove the lab (any software caller can write
        /// the controls). Use SoftwareMatchedCycles for the honest name.
        /// </summary>
        public int ObservedSuccesses { get; private set; }

        /// <summary>
        /// GLM-H17-124: the honest name for the matched-cycle count — cycles
        /// where the lab output matched the target. This is SOFTWARE
        /// OUTPUT evidence (MANUAL, REPLAY, MODEL_PREDICTION, ASSISTANCE
        /// and FINAL_OUTPUT are ALL software lanes); it is never a claim
        /// about the patient. Reads the LIVE counter (ObservedSuccesses
        /// only snapshots it at FinishSession).
        /// </summary>
        public int SoftwareMatchedCycles => _countedRepetitions;

        /// <summary>
        /// GLM-H17-124: independently proven voluntary patient
        /// contribution. Conservatively ZERO — the controller has no
        /// causal authorized-frame→observed-output link (that integration
        /// is owned downstream by Codex), and value equality cannot
        /// establish provenance. REPLAY, MODEL_PREDICTION, ASSISTANCE,
        /// FINAL_OUTPUT and mirror-derived matches are never relabelled
        /// voluntary.
        /// </summary>
        public int VerifiedVoluntaryCycles => 0;

        /// <summary>r5: the CURRENT target vector, exposed read-only so
        /// the on-scene UI (and tests driving the UI path) can track it —
        /// the same vector RecordObservedPose scores against.</summary>
        public float[] CurrentTargetForDisplay() => CurrentTarget();

        /// <summary>GLM-H17-122 test/UI seam: the recorder's phase clock
        /// normalized 0..1 across the current close-open cycle (0 = cycle
        /// start, 0.5 = close/hold boundary, 1 = cycle end). Read-only
        /// mirror-sweep driver.</summary>
        public float RecordedPhase01()
        {
            float phaseLength = 60f / _cadence;
            return (_patternClock % phaseLength) / phaseLength;
        }

        public float TargetTolerance => targetTolerance;

        float[] CurrentTarget()
        {
            float phaseLength = 60f / _cadence;
            float phase01 = (_patternClock % phaseLength) / phaseLength;
            // close on the first half, open on the second half
            float normalized = phase01 <= 0.5f ? phase01 * 2f : (1f - phase01) * 2f;
            return _pattern.TargetAt(normalized);
        }

        void Update()
        {
            if (_state != SessionState.Running || _recorder == null) return;
            float dt = Time.unscaledDeltaTime;
            _patternClock += dt;
            RecordObservedPose();
            bool completed = _recorder.Step(dt);
            if (completed)
            {
                // A repetition is a SUCCESS only if the observed hand output
                // tracked the target through BOTH the closing and the holding
                // phase. Target-only playback never sets the flags.
                if (_closingObserved && _holdingObserved)
                {
                    _countedRepetitions++;
                    // GLM-H17-124 r2 (review hour1715): the REP line carries
                    // the source SNAPSHOT frozen when this cycle STARTED —
                    // not the mutable session-wide label. A caller that
                    // switches SetSourceLabel mid-cycle cannot re-brand
                    // samples recorded under an earlier label; if the label
                    // changed during the cycle, the line says so.
                    _trace.Add("REP " + _countedRepetitions +
                        " software-match src=" + _cycleSource +
                        (_cycleSourceChanged ? " mixed-source" : "") +
                        " t=" + _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
                else
                {
                    _trace.Add("REP untracked (target-only or off-target) t=" +
                        _recorder.SessionElapsedS.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
                _closingObserved = false;
                _holdingObserved = false;
                // GLM-H17-124 r2: the NEXT cycle freezes its own source
                // snapshot when its Closing phase is first observed
                _cycleSourceFrozen = false;
            }
        }

        /// <summary>Exports the provenance-labelled trace as JSON lines.</summary>
        public string ExportTraceJson()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"source\": \"").Append(_sourceLabel).Append("\", ");
            sb.Append("\"provenance\": \"").Append(RehabSessionRecorder.SessionProvenance).Append("\", ");
            sb.Append("\"targetCycles\": ").Append(TargetCycles).Append(", ");
            sb.Append("\"softwareMatchedCycles\": ").Append(SoftwareMatchedCycles).Append(", ");
            sb.Append("\"verifiedVoluntaryCycles\": ").Append(VerifiedVoluntaryCycles).Append(", ");
            sb.Append("\"verifiedVoluntaryNote\": \"zero: no causal authorized-frame link; value equality is not provenance\", ");
            sb.Append("\"state\": \"").Append(_state.ToString()).Append("\", ");
            sb.Append("\"trace\": [");
            for (int i = 0; i < _trace.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('\"').Append(_trace[i].Replace("\"", "'")).Append('\"');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        // ---- r3 (review hour09): operable user entry points ---------------
        // The saved scene must let a user actually RUN a session: pick a
        // pattern, start/pause/resume/finish, and drive the observed hand
        // input — not only tests calling methods directly.

        /// <summary>Preset pattern ids the on-scene UI offers.</summary>
        public string[] SelectablePatterns =>
            new[] { "flat_hand", "hook_fist", "full_fist", "table_hand", "single_index" };

        /// <summary>
        /// User-facing pattern selection by id (wired to the on-scene UI).
        /// </summary>
        public void SelectPatternById(string patternId)
        {
            HandExercisePattern pattern = patternId switch
            {
                "flat_hand" => HandExercisePattern.FlatHand(),
                "hook_fist" => HandExercisePattern.HookFist(),
                "full_fist" => HandExercisePattern.FullFist(),
                "table_hand" => HandExercisePattern.TableHand(),
                "single_index" => HandExercisePattern.SingleFinger("index"),
                _ => throw new ArgumentException("unknown pattern id: " + patternId, nameof(patternId)),
            };
            var profile = new RehabExerciseProfile(
                "profile_" + patternId, patternId, pattern,
                RehabSide.Right, RehabTrainingMode.Guided,
                FingerControlProfileKind.Independent,
                repetitions: 3, holdSeconds: 0.3f, restSeconds: 0.2f,
                cadencePerMinute: 60f, difficultyMin: 0f, difficultyMax: 1f);
            SelectPattern(profile, pattern);
        }

        /// <summary>
        /// User-facing observed-input entry: applies one control value to one
        /// hand THROUGH the lab (the same authorized path the sliders use).
        /// The saved-scene UI calls this; tests may drive it directly.
        /// </summary>
        public bool ApplyObservedControl(HandSide side, int controlIndex, float value)
        {
            if (lab == null || !lab.IsBound) return false;
            bool applied = lab.SetControl(side, controlIndex, value);
            if (applied) UiAppliedControlChanges++;
            return applied;
        }

        private string _uiSelected = "flat_hand";
        private GUIStyle _uiStyle;

        /// <summary>
        /// On-scene operable controls: pattern buttons, Start/Pause/Resume/
        /// Finish, and an observed-input slider bank for the right hand.
        /// </summary>
        private void OnGUI()
        {
            if (_uiStyle == null)
                _uiStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };

            GUI.Box(new Rect(8f, 8f, 320f, 250f), GUIContent.none);
            GUILayout.BeginVertical();
            GUILayout.Space(6f);
            GUILayout.Label("REHAB SESSION — pick a pattern:", _uiStyle);
            foreach (string id in SelectablePatterns)
            {
                if (GUILayout.Button(id, GUILayout.Width(280f)))
                    _uiSelected = id;
            }
            GUILayout.Label("selected: " + _uiSelected, _uiStyle);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start", GUILayout.Width(70f)))
            {
                SelectPatternById(_uiSelected);
                StartSession();
            }
            if (GUILayout.Button("Pause", GUILayout.Width(70f))) PauseSession();
            if (GUILayout.Button("Resume", GUILayout.Width(70f))) ResumeSession();
            if (GUILayout.Button("Finish", GUILayout.Width(70f)))
            {
                FinishSession();
                System.IO.File.WriteAllText(System.IO.Path.Combine(
                    Application.persistentDataPath, "rehab-session-trace.json"),
                    ExportTraceJson());
            }
            GUILayout.EndHorizontal();

            // r4 (review hour10/11): BILATERAL, ALL-20-CHANNEL observed
            // input — the r3 UI only exposed right-hand control 0, so a
            // user could not actually perform hook/multi-finger/bilateral
            // tasks. The side toggle + channel selector + slider bank let
            // the user drive EVERY channel of EITHER hand while the
            // session runs; every change goes through the authorized
            // ApplyObservedControl (lab.SetControl) path.
            if (lab != null && lab.IsBound && _state == SessionState.Running)
            {
                GUILayout.Label("observed input — hand:", _uiStyle);
                GUILayout.BeginHorizontal();
                _guiSide = GUILayout.Toggle(_guiSide == HandSide.Left,
                    "LEFT", GUILayout.Width(130f))
                    ? HandSide.Left : _guiSide;
                _guiSide = GUILayout.Toggle(_guiSide == HandSide.Right,
                    "RIGHT", GUILayout.Width(130f))
                    ? HandSide.Right : _guiSide;
                GUILayout.EndHorizontal();

                GUILayout.Label("channel (0-19):", _uiStyle);
                _guiChannel = Mathf.Clamp(
                    GUILayout.HorizontalSlider(_guiChannel, 0f, 19f,
                        GUILayout.Width(280f)), 0f, 19f);
                int ch = Mathf.RoundToInt(_guiChannel);
                var key = (_guiSide, ch);
                if (!_guiValues.TryGetValue(key, out float guiValue))
                    _guiValues[key] = 0f; // a NEW slider starts at 0
                guiValue = _guiValues[key];
                GUILayout.Label("channel " + ch + " = " +
                    guiValue.ToString("F2"), _uiStyle);
                float v = GUILayout.HorizontalSlider(
                    guiValue, 0f, 1f, GUILayout.Width(280f));
                ApplyObservedControlViaGui(_guiSide, ch, v);
            }
            GUILayout.Label(State + "  softwareMatched=" +
                SoftwareMatchedCycles + "  verifiedVoluntary=" +
                VerifiedVoluntaryCycles, _uiStyle);
            // r5 (review 20261207-hour10): the UI must not present the
            // software MANUAL lane as a real patient measurement — the
            // provenance stays on screen, every frame.
            GUILayout.Label("input source: " + _sourceLabel +
                " (software simulation, not a patient measurement)",
                _uiStyle);
            // GLM-H17-124: the success counter itself is labelled honestly
            // — a lab-output match is software output, and the verified
            // voluntary count stays zero until a causal authorized-frame
            // link exists.
            GUILayout.Label("matches are software output; verified " +
                "voluntary = 0 (no causal link yet)", _uiStyle);
            GUILayout.EndVertical();
        }

        /// <summary>
        /// r5 (review hour12): the OnGUI slider-apply path, extracted so
        /// the repaint guard is TESTABLE. OnGUI repaints many times per
        /// second; without a delta guard the unconditional apply
        /// incremented UiAppliedControlChanges on every repaint even when
        /// the slider never moved. Count ONLY REAL user changes: the
        /// (side, channel) pair must carry a NEW value different from the
        /// last applied one, and lab.SetControl is authoritative about
        /// whether anything changed.
        /// </summary>
        public void ApplyObservedControlViaGui(HandSide side, int channel,
            float value)
        {
            if (lab == null || !lab.IsBound ||
                _state != SessionState.Running) return;
            var key = (side, channel);
            if (!_guiValues.TryGetValue(key, out float baseline))
                _guiValues[key] = 0f;
            if (Mathf.Approximately(baseline, value)) return; // repaint
            if (ApplyObservedControl(side, channel, value))
                _guiValues[key] = value; // ONLY a real change updates state
        }

        /// <summary>r5 test seam: N simulated OnGUI repaints with the
        /// current GUI state — with unchanged values the count must not
        /// move.</summary>
        public void SimulateOnGuiRepaints(int n)
        {
            for (int i = 0; i < n; i++)
                foreach (var key in _guiValues.Keys.ToList())
                    ApplyObservedControlViaGui(key.Item1, key.Item2,
                        _guiValues[key]);
        }

        HandSide _guiSide = HandSide.Right;
        float _guiChannel;
        // r5: last applied value per (side, channel) — the repaint guard's
        // baseline map (a repaint with an unchanged slider applies nothing)
        readonly Dictionary<(HandSide, int), float> _guiValues =
            new Dictionary<(HandSide, int), float>();

        /// <summary>r4: how many observed-input changes the UI applied on
        /// the current session (test-visible proof that the OnGUI bank is
        /// wired to the same authorized path the tests drive).</summary>
        public int UiAppliedControlChanges { get; private set; }
    }
}
