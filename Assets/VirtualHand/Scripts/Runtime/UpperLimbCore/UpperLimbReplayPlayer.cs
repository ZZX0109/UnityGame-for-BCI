using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>
    /// Replays version-1/2 joint command JSONL or version-2/3/4 motion traces through
    /// the same authorized controller path used by live software input.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Replay Player")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbReplayPlayer : MonoBehaviour
    {
        [Serializable]
        struct ReplayRecordHeader
        {
            public string recordType;
            public int schemaVersion;
        }

        struct ReplaySample
        {
            public SeatedHandSide side;
            public double timestampS;
            public bool hasOriginalInputMetadata;
            public UpperLimbInputProvenance originalProvenance;
            public string originalSourceId;
            public bool hasConfidence;
            public float confidence;
            public int elbowFlexionConventionVersion;
            public UpperLimbJointAngles jointAngles;
            public bool hasAssistance;
            public UpperLimbJointAngles assistanceAngles;
            public string assistanceSourceId;
            public float[] handControls20;
            public bool hasHandControls;
        }

        public BilateralUpperLimbController controller;
        public TextAsset framesJsonl;
        public string recordedTraceFolder = "NeuralifeUpperLimb";
        public bool loop;
        public bool playOnStart;

        readonly List<ReplaySample> _frames = new List<ReplaySample>();
        int _nextFrame;
        int _handControlFrameCount;
        float _playStartedAt;
        float _pausedElapsedS;
        double _sourceStartedAt;
        bool _isLoaded;
        bool _isPlaying;
        bool _hasPausedPlayback;
        string _status = "No replay loaded.";
        string _loadedSource = string.Empty;

        public bool IsPlaying => _isPlaying;
        public int FrameCount => _frames.Count;
        public int HandControlFrameCount => _handControlFrameCount;
        public int NextFrameIndex => _nextFrame;
        public string Status => _status;
        public string LoadedSource => _loadedSource;

        void Start()
        {
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (framesJsonl && TryLoad(out _) && playOnStart)
                Play();
        }

        void Update()
        {
            if (!_isPlaying || _frames.Count == 0)
                return;
            float elapsed = Time.unscaledTime - _playStartedAt;
            int guard = 0;
            while (_nextFrame < _frames.Count && guard++ < _frames.Count)
            {
                ReplaySample next = _frames[_nextFrame];
                if (elapsed + 0.0001f < next.timestampS - _sourceStartedAt)
                    break;
                if (!ApplyFrame(next))
                {
                    _isPlaying = false;
                    _hasPausedPlayback = false;
                    return;
                }
                _nextFrame++;
            }
            if (_nextFrame >= _frames.Count)
            {
                if (loop)
                {
                    _nextFrame = 0;
                    _sourceStartedAt = _frames[0].timestampS;
                    _playStartedAt = Time.unscaledTime;
                    _pausedElapsedS = 0f;
                    _hasPausedPlayback = false;
                    _status = "Replay loop restarted.";
                }
                else
                {
                    _isPlaying = false;
                    _pausedElapsedS = 0f;
                    _hasPausedPlayback = false;
                    _status = "Replay completed.";
                }
            }
        }

        public bool TryLoad(out string error)
        {
            if (!framesJsonl)
            {
                error = "No JSONL replay asset is assigned.";
                ResetLoadState(error);
                return false;
            }
            return TryLoadJsonl(framesJsonl.text, framesJsonl.name, out error);
        }

        /// <summary>Loads a completed recorder file from persistentDataPath/NeuralifeUpperLimb.</summary>
        public bool TryLoadLatestRecordedTrace(out string error)
        {
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            UpperLimbTraceRecorder recorder = GetComponent<UpperLimbTraceRecorder>();
            if (!recorder && controller) recorder = controller.GetComponent<UpperLimbTraceRecorder>();
            if (recorder && recorder.IsRecording)
            {
                error = "Stop the active trace recorder before loading its latest file.";
                _status = error;
                return false;
            }

            try
            {
                string persistentRoot = Path.GetFullPath(Application.persistentDataPath);
                string configuredEvidenceDirectory = Environment.GetEnvironmentVariable(
                    UpperLimbTraceRecorder.EvidenceDirectoryVariable);
                bool usesExplicitEvidenceDirectory = !string.IsNullOrWhiteSpace(
                    configuredEvidenceDirectory);
                string traceSubdirectory = recorder &&
                    !string.IsNullOrWhiteSpace(recorder.folderName)
                        ? recorder.folderName : recordedTraceFolder;
                string traceDirectory = Path.GetFullPath(
                    UpperLimbTraceRecorder.ResolveEvidenceDirectory(traceSubdirectory));
                if (!usesExplicitEvidenceDirectory && !IsChildPath(persistentRoot, traceDirectory))
                {
                    error = "The recorded-trace folder must stay inside persistentDataPath.";
                    ResetLoadState(error);
                    return false;
                }
                if (!Directory.Exists(traceDirectory))
                {
                    error = "No upper-limb trace folder exists yet: " + traceDirectory;
                    ResetLoadState(error);
                    return false;
                }

                string[] files = Directory.GetFiles(
                    traceDirectory, "upper-limb-v*-*.ndjson", SearchOption.TopDirectoryOnly);
                if (files.Length == 0)
                {
                    error = "No completed upper-limb motion trace was found in " + traceDirectory;
                    ResetLoadState(error);
                    return false;
                }
                Array.Sort(files, (left, right) =>
                {
                    int timeOrder = File.GetLastWriteTimeUtc(right).CompareTo(File.GetLastWriteTimeUtc(left));
                    return timeOrder != 0 ? timeOrder : string.CompareOrdinal(left, right);
                });
                var candidateErrors = new List<string>();
                for (int i = 0; i < files.Length; i++)
                {
                    string path = files[i];
                    string candidateError;
                    try
                    {
                        if (TryLoadJsonl(File.ReadAllText(path), path, out candidateError))
                        {
                            if (i > 0)
                                _status += " Skipped " + i.ToString(CultureInfo.InvariantCulture) +
                                           " newer unusable trace(s).";
                            error = string.Empty;
                            return true;
                        }
                    }
                    catch (Exception exception)
                    {
                        candidateError = "Could not read file: " + exception.Message;
                    }

                    candidateErrors.Add(Path.GetFileName(path) + ": " + candidateError);
                }

                error = "No readable completed upper-limb motion trace was found in " + traceDirectory +
                        ". " + string.Join(" | ", candidateErrors.ToArray());
                ResetLoadState(error);
                return false;
            }
            catch (Exception exception)
            {
                error = "Could not read the latest recorded trace: " + exception.Message;
                ResetLoadState(error);
                return false;
            }
        }

        /// <summary>Parses v1 commands and mixed v2/v3/v4/v5 trace, receipt, and event JSONL streams.</summary>
        public bool TryLoadJsonl(string jsonl, out string error) =>
            TryLoadJsonl(jsonl, "provided JSONL", out error);

        bool TryLoadJsonl(string jsonl, string source, out string error)
        {
            error = string.Empty;
            _isPlaying = false;
            _nextFrame = 0;
            _pausedElapsedS = 0f;
            _hasPausedPlayback = false;
            _frames.Clear();
            _handControlFrameCount = 0;
            _isLoaded = false;
            _loadedSource = string.Empty;
            if (string.IsNullOrWhiteSpace(jsonl))
            {
                error = "Replay JSONL is empty.";
                ResetLoadState(error);
                return false;
            }

            string[] lines = jsonl.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            double lastLeft = double.NegativeInfinity;
            double lastRight = double.NegativeInfinity;
            long lastLeftSequence = 0;
            long lastRightSequence = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                    continue;

                try
                {
                    ReplayRecordHeader header = JsonUtility.FromJson<ReplayRecordHeader>(line);
                    if (header.recordType == "upper_limb_control_event" ||
                        header.recordType == "upper_limb_input_frame_receipt")
                        continue;

                    ReplaySample sample;
                    if (header.recordType == "upper_limb_motion_frame")
                    {
                        if (!TryParseMotionFrame(line, out sample, out error))
                            return FailLine(i, error, out error);
                        _handControlFrameCount++;
                    }
                    else
                    {
                        if (!TryParseCommandFrame(line, out sample, out long sequence, out error))
                            return FailLine(i, error, out error);
                        ref long lastSequence = ref (sample.side == SeatedHandSide.Left
                            ? ref lastLeftSequence : ref lastRightSequence);
                        if (sequence <= lastSequence)
                            return FailLine(i, "Replay sequence numbers must strictly increase per side.", out error);
                        lastSequence = sequence;
                    }

                    ref double last = ref (sample.side == SeatedHandSide.Left
                        ? ref lastLeft : ref lastRight);
                    if (sample.timestampS <= last)
                        return FailLine(i, "Replay timestamps must strictly increase per side.", out error);
                    last = sample.timestampS;
                    _frames.Add(sample);
                }
                catch (Exception exception)
                {
                    return FailLine(i, "Invalid JSON: " + exception.Message, out error);
                }
            }

            if (_frames.Count == 0)
            {
                error = "Replay JSONL contains no supported motion frames.";
                ResetLoadState(error);
                return false;
            }
            _frames.Sort((left, right) =>
            {
                int timeOrder = left.timestampS.CompareTo(right.timestampS);
                return timeOrder != 0 ? timeOrder : left.side.CompareTo(right.side);
            });
            _sourceStartedAt = _frames[0].timestampS;
            _isLoaded = true;
            _loadedSource = source ?? string.Empty;
            _status = "Loaded " + _frames.Count.ToString(CultureInfo.InvariantCulture) +
                      " replay frames; " + _handControlFrameCount.ToString(CultureInfo.InvariantCulture) +
                      " include recorded hand channels.";
            return true;
        }

        static bool TryParseCommandFrame(
            string line, out ReplaySample sample, out long sequence, out string error)
        {
            sample = default;
            sequence = 0;
            error = string.Empty;
            UpperLimbReplayCommandFrame frame = JsonUtility.FromJson<UpperLimbReplayCommandFrame>(line);
            if ((frame.schemaVersion != 1 && frame.schemaVersion != 2) ||
                (frame.schemaVersion == 1 && HasClavicleInput(frame.jointAngles)) ||
                frame.provenance != UpperLimbInputProvenance.Replay ||
                frame.originalProvenance == UpperLimbInputProvenance.Unknown ||
                !Enum.IsDefined(typeof(UpperLimbInputProvenance), frame.originalProvenance) ||
                string.IsNullOrWhiteSpace(frame.sourceId) ||
                (frame.side != SeatedHandSide.Left && frame.side != SeatedHandSide.Right) ||
                frame.sequence <= 0 || !IsFiniteNonNegative(frame.timestampS) ||
                !frame.jointAngles.IsFinite || frame.elbowFlexionConventionVersion < 0 ||
                frame.elbowFlexionConventionVersion > 1 ||
                (frame.hasConfidence && !IsValidConfidence(frame.confidence)))
            {
                error = "The line does not satisfy the version-1/2 replay frame contract.";
                return false;
            }

            sample = new ReplaySample
            {
                side = frame.side,
                timestampS = frame.timestampS,
                hasOriginalInputMetadata = true,
                originalProvenance = frame.originalProvenance,
                originalSourceId = frame.sourceId.Trim(),
                hasConfidence = frame.hasConfidence,
                confidence = frame.hasConfidence ? frame.confidence : 0f,
                elbowFlexionConventionVersion = frame.elbowFlexionConventionVersion,
                jointAngles = frame.jointAngles
            };
            sequence = frame.sequence;
            return true;
        }

        static bool TryParseMotionFrame(string line, out ReplaySample sample, out string error)
        {
            sample = default;
            error = string.Empty;
            UpperLimbMotionFrame frame = JsonUtility.FromJson<UpperLimbMotionFrame>(line);
            if (frame.recordType != "upper_limb_motion_frame" ||
                (frame.schemaVersion != 2 && frame.schemaVersion != 3 &&
                 frame.schemaVersion != 4 && frame.schemaVersion != 5) ||
                (frame.schemaVersion == 2 && (HasClavicleInput(frame.userInputAngles) ||
                    HasClavicleInput(frame.assistanceAngles) ||
                    HasClavicleInput(frame.finalOutputAngles) || HasClavicleInput(frame.jointAngles))) ||
                ((frame.schemaVersion == 4 || frame.schemaVersion == 5) && (!frame.hasKinematicReferencePose ||
                    !IsFiniteVector(frame.kinematicShoulderPositionBodyM) ||
                    !IsFiniteVector(frame.kinematicElbowPositionBodyM) ||
                    !IsFiniteVector(frame.kinematicWristPositionBodyM) ||
                    !IsFiniteQuaternion(frame.kinematicUpperArmRotationBody) ||
                    !IsFiniteQuaternion(frame.kinematicForearmRotationBody) ||
                    !IsFiniteQuaternion(frame.kinematicWristRotationBody) ||
                    !IsFinitePositive(frame.calibratedUpperArmLengthM) ||
                    !IsFinitePositive(frame.calibratedForearmLengthM))) ||
                (frame.schemaVersion == 5 &&
                    (frame.angleUnit != "rad" || frame.canonicalAngleUnit != "rad" ||
                     frame.legacyAngleUnit != "deg" ||
                     !AnglesMatchRadians(frame.userInputAnglesRad, frame.userInputAngles) ||
                     !AnglesMatchRadians(frame.assistanceAnglesRad, frame.assistanceAngles) ||
                     !AnglesMatchRadians(frame.finalOutputAnglesRad, frame.finalOutputAngles) ||
                     !AnglesMatchRadians(frame.jointAnglesRad, frame.jointAngles) ||
                     !AnglesMatchRadians(frame.jointVelocityRadS, frame.jointVelocityDegS) ||
                     !AnglesMatchRadians(frame.jointAccelerationRadS2, frame.jointAccelerationDegS2))) ||
                !frame.hasPose || !frame.isValid ||
                (frame.side != SeatedHandSide.Left && frame.side != SeatedHandSide.Right) ||
                frame.elbowFlexionConventionVersion < 0 || frame.elbowFlexionConventionVersion > 1 ||
                !IsFiniteNonNegative(frame.timestampS) || !frame.userInputAngles.IsFinite ||
                !IsValidHandControls(frame.finalHandControls20) ||
                (frame.hasAssistance && (!frame.assistanceAngles.IsFinite ||
                    frame.assistanceAngles.ApproximatelyEquals(default, 0.000001f) ||
                    string.IsNullOrWhiteSpace(frame.assistanceSourceId))) ||
                !Enum.IsDefined(typeof(UpperLimbInputProvenance), frame.provenance) ||
                (frame.hasConfidence && !IsValidConfidence(frame.confidence)))
            {
                error = "The line does not satisfy its versioned motion-frame contract.";
                return false;
            }

            UpperLimbInputProvenance originalProvenance = frame.originalProvenance;
            string originalSourceId = frame.originalSourceId;
            bool hasOriginalInputMetadata = frame.provenance != UpperLimbInputProvenance.Replay &&
                frame.provenance != UpperLimbInputProvenance.Unknown;
            if (frame.provenance != UpperLimbInputProvenance.Replay)
            {
                originalProvenance = frame.provenance;
                originalSourceId = frame.sourceId;
            }
            else
            {
                hasOriginalInputMetadata = frame.hasOriginalInputMetadata ||
                    (originalProvenance != UpperLimbInputProvenance.Unknown &&
                     !string.IsNullOrWhiteSpace(originalSourceId));
            }
            if (hasOriginalInputMetadata &&
                (originalProvenance == UpperLimbInputProvenance.Unknown ||
                 !Enum.IsDefined(typeof(UpperLimbInputProvenance), originalProvenance) ||
                 string.IsNullOrWhiteSpace(originalSourceId)))
            {
                error = "The motion frame has incomplete original input provenance.";
                return false;
            }
            if (!hasOriginalInputMetadata)
            {
                originalProvenance = UpperLimbInputProvenance.Unknown;
                originalSourceId = string.Empty;
            }

            sample = new ReplaySample
            {
                side = frame.side,
                timestampS = frame.timestampS,
                hasOriginalInputMetadata = hasOriginalInputMetadata,
                originalProvenance = originalProvenance,
                originalSourceId = hasOriginalInputMetadata ? originalSourceId.Trim() : string.Empty,
                hasConfidence = frame.hasConfidence,
                confidence = frame.hasConfidence ? frame.confidence : 0f,
                elbowFlexionConventionVersion = frame.elbowFlexionConventionVersion,
                jointAngles = frame.schemaVersion == 5
                    ? frame.userInputAnglesRad.ToDegrees() : frame.userInputAngles,
                hasAssistance = frame.hasAssistance,
                assistanceAngles = frame.hasAssistance ? frame.assistanceAngles : default,
                assistanceSourceId = frame.hasAssistance ? frame.assistanceSourceId.Trim() : string.Empty,
                handControls20 = (float[])frame.finalHandControls20.Clone(),
                hasHandControls = true
            };
            return true;
        }

        static bool IsValidHandControls(float[] controls)
        {
            if (controls == null || controls.Length != 20)
                return false;
            for (int i = 0; i < controls.Length; i++)
                if (float.IsNaN(controls[i]) || float.IsInfinity(controls[i]) ||
                    controls[i] < 0f || controls[i] > 1f)
                    return false;
            return true;
        }

        static bool HasClavicleInput(UpperLimbJointAngles angles) =>
            Mathf.Abs(angles.clavicleProtractionDeg) > 0.0001f ||
            Mathf.Abs(angles.clavicleElevationDeg) > 0.0001f ||
            Mathf.Abs(angles.clavicleAxialRotationDeg) > 0.0001f;

        static bool AnglesMatchRadians(
            UpperLimbJointAnglesRadians radians, UpperLimbJointAngles legacyDegrees) =>
            radians.IsFinite && legacyDegrees.IsFinite &&
            radians.ToDegrees().ApproximatelyEquals(legacyDegrees, 0.001f);

        static bool IsFiniteNonNegative(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0d;

        static bool IsFinitePositive(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;

        static bool IsFiniteVector(Vector3 value) =>
            IsFiniteComponent(value.x) && IsFiniteComponent(value.y) && IsFiniteComponent(value.z);

        static bool IsFiniteQuaternion(Quaternion value) =>
            IsFiniteComponent(value.x) && IsFiniteComponent(value.y) &&
            IsFiniteComponent(value.z) && IsFiniteComponent(value.w) &&
            value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w > 0.000001f;

        static bool IsFiniteComponent(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        static bool IsValidConfidence(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f && value <= 1f;

        static bool IsChildPath(string parent, string candidate)
        {
            string prefix = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(candidate).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        bool FailLine(int zeroBasedLine, string detail, out string error)
        {
            error = "Line " + (zeroBasedLine + 1).ToString(CultureInfo.InvariantCulture) + ": " + detail;
            ResetLoadState(error);
            return false;
        }

        void ResetLoadState(string message)
        {
            _frames.Clear();
            _handControlFrameCount = 0;
            _isLoaded = false;
            _isPlaying = false;
            _nextFrame = 0;
            _pausedElapsedS = 0f;
            _hasPausedPlayback = false;
            _loadedSource = string.Empty;
            _status = message;
        }

        public bool Play()
        {
            if (_isPlaying && controller && controller.IsReady)
                return true;
            _isPlaying = false;
            if (!_isLoaded && !TryLoad(out _))
                return false;
            if (!controller || !controller.TrySetInputProvenance(UpperLimbInputProvenance.Replay) ||
                !controller.IsReady)
            {
                _status = "Replay lane could not obtain Host authorization.";
                return false;
            }
            bool startsFreshPlayback = _nextFrame >= _frames.Count || !_hasPausedPlayback;
            if (_nextFrame >= _frames.Count)
            {
                _nextFrame = 0;
                _pausedElapsedS = 0f;
                _hasPausedPlayback = false;
            }
            else if (!_hasPausedPlayback)
            {
                _pausedElapsedS = 0f;
            }
            if (startsFreshPlayback && !controller.ResetReplayMetadata())
            {
                _status = "Replay source metadata could not be reset for a new pass.";
                return false;
            }
            _sourceStartedAt = _frames[0].timestampS;
            _playStartedAt = Time.unscaledTime - _pausedElapsedS;
            _isPlaying = true;
            _hasPausedPlayback = false;
            _status = "Replay is running from " + Path.GetFileName(_loadedSource) + ".";
            return true;
        }

        public void Pause()
        {
            if (_isPlaying)
            {
                _pausedElapsedS = Mathf.Max(0f, Time.unscaledTime - _playStartedAt);
                _hasPausedPlayback = _nextFrame < _frames.Count;
            }
            _isPlaying = false;
            _status = "Replay paused at frame " + _nextFrame.ToString(CultureInfo.InvariantCulture) + ".";
        }

        public bool Step()
        {
            if (!_isLoaded && !TryLoad(out _))
                return false;
            if (!controller || !controller.TrySetInputProvenance(UpperLimbInputProvenance.Replay) ||
                !controller.IsReady)
            {
                _status = "Replay lane could not obtain Host authorization.";
                return false;
            }
            if (_nextFrame >= _frames.Count)
                _nextFrame = 0;
            if (_nextFrame == 0 && !_hasPausedPlayback && !controller.ResetReplayMetadata())
            {
                _status = "Replay source metadata could not be reset for a new pass.";
                return false;
            }
            bool applied = ApplyFrame(_frames[_nextFrame]);
            if (applied)
            {
                _nextFrame++;
                if (!_isPlaying)
                {
                    _pausedElapsedS = Mathf.Max(0f,
                        (float)(_frames[_nextFrame - 1].timestampS - _frames[0].timestampS));
                    _hasPausedPlayback = _nextFrame < _frames.Count;
                }
                _status = "Stepped to frame " + _nextFrame.ToString(CultureInfo.InvariantCulture) + ".";
            }
            return applied;
        }

        public void Stop()
        {
            _isPlaying = false;
            _nextFrame = 0;
            _pausedElapsedS = 0f;
            _hasPausedPlayback = false;
            _status = "Replay stopped.";
        }

        bool ApplyFrame(ReplaySample frame)
        {
            if (frame.elbowFlexionConventionVersion == 0)
            {
                if (!controller || !controller.bodyController ||
                    !controller.bodyController.TryGetUpperLimbGeometry(
                        frame.side, out UpperLimbArmGeometry geometry))
                {
                    _status = "Legacy replay cannot resolve a calibrated elbow reference for this side.";
                    return false;
                }
                frame.jointAngles.elbowFlexionDeg += geometry.restElbowFlexionDeg;
                if (!frame.jointAngles.IsFinite)
                {
                    _status = "Legacy replay elbow conversion produced a non-finite joint target.";
                    return false;
                }
            }
            bool clamped;
            bool accepted = frame.hasAssistance
                ? controller.TrySetJointAnglesWithAssistance(
                    frame.side, frame.jointAngles, frame.assistanceAngles, 1f,
                    frame.assistanceSourceId, out _, out clamped)
                : controller.TrySetJointAngles(frame.side, frame.jointAngles, out _, out clamped);
            if (!accepted)
            {
                _status = "Replay frame refused by the upper-limb controller.";
                return false;
            }
            if (!controller.TrySetReplayMetadata(frame.side, frame.hasOriginalInputMetadata,
                    frame.originalProvenance, frame.originalSourceId,
                    frame.hasConfidence, frame.confidence))
            {
                _status = "Replay provenance metadata could not be preserved.";
                return false;
            }
            if (frame.hasHandControls && !controller.TrySetHandControls(frame.side, frame.handControls20))
            {
                _status = "Replay frame was accepted, but recorded hand channels were refused.";
                return false;
            }
            _status = clamped
                ? "Replay frame accepted with ROM clamping."
                : frame.hasHandControls
                    ? "Replay frame and recorded hand channels accepted."
                    : "Replay frame accepted.";
            return true;
        }
    }
}
