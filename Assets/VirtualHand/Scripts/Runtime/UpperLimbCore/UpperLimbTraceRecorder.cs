using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Writes v5 motion frames, source-frame receipts, and control events as UTF-8 JSONL.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Trace Recorder")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbTraceRecorder : MonoBehaviour
    {
        internal const string EvidenceDirectoryVariable = "NEURALIFE_UPPER_LIMB_EVIDENCE_DIR";
        public BilateralUpperLimbController controller;
        public string folderName = "NeuralifeUpperLimb";
        public bool recordOnStart = true;
        [Min(1f)] public float framesPerSecond = 50f;

        StreamWriter _writer;
        float _lastFlushTime;
        string _filePath;
        string _lastError = string.Empty;
        double _nextLeftFrameTimestampS;
        double _nextRightFrameTimestampS;

        public string FilePath => _filePath;
        public bool IsRecording => _writer != null;
        public string LastError => _lastError;

        void Start()
        {
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (!controller)
            {
                _lastError = "BilateralUpperLimbController is missing.";
                Debug.LogError("[UpperLimbTraceRecorder] BilateralUpperLimbController is missing.");
                return;
            }
            if (recordOnStart && !StartRecording(out string error))
                Debug.LogError("[UpperLimbTraceRecorder] " + error);
        }

        public bool StartRecording(out string error)
        {
            error = string.Empty;
            if (_writer != null) return true;
            _lastError = string.Empty;
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (!controller)
            {
                error = "BilateralUpperLimbController is missing.";
                _lastError = error;
                return false;
            }
            try
            {
                string directory = ResolveEvidenceDirectory(folderName);
                Directory.CreateDirectory(directory);
                string fileName = "upper-limb-v5-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") +
                    "-" + Guid.NewGuid().ToString("N") + ".ndjson.partial";
                _filePath = Path.Combine(directory, fileName);
                _writer = new StreamWriter(_filePath, false, new UTF8Encoding(false));
                _writer.AutoFlush = false;
                _nextLeftFrameTimestampS = 0d;
                _nextRightFrameTimestampS = 0d;
                controller.MotionFrameProduced += WriteFrame;
                controller.ControlEventProduced += WriteControlEvent;
                controller.InputFrameReceiptProduced += WriteInputFrameReceipt;
                Debug.Log("[UpperLimbTraceRecorder] Recording: " + _filePath);
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not open trace file: " + exception.Message;
                StreamWriter partialWriter = _writer;
                _writer = null;
                Unsubscribe();
                if (partialWriter != null)
                {
                    try
                    {
                        partialWriter.Dispose();
                    }
                    catch (Exception disposeException)
                    {
                        error += " | Could not close partial trace: " + disposeException.Message;
                    }
                }
                _lastError = error;
                return false;
            }
        }

        void Update()
        {
            if (_writer != null && Time.unscaledTime - _lastFlushTime >= 0.5f)
            {
                try
                {
                    _writer.Flush();
                    _lastFlushTime = Time.unscaledTime;
                }
                catch (Exception exception)
                {
                    StopAfterIoError("periodic flush", exception);
                }
            }
        }

        void OnDisable() => Close();
        void OnDestroy() => Close();

        void WriteFrame(UpperLimbMotionFrame frame)
        {
            if (_writer == null || !frame.isValid)
                return;
            double intervalS = 1d / Mathf.Max(1f, framesPerSecond);
            if (frame.side == SeatedHandSide.Left)
            {
                if (frame.timestampS + 0.000001d < _nextLeftFrameTimestampS) return;
                _nextLeftFrameTimestampS = frame.timestampS + intervalS;
            }
            else if (frame.side == SeatedHandSide.Right)
            {
                if (frame.timestampS + 0.000001d < _nextRightFrameTimestampS) return;
                _nextRightFrameTimestampS = frame.timestampS + intervalS;
            }
            else
            {
                return;
            }
            try
            {
                _writer.WriteLine(JsonUtility.ToJson(frame));
            }
            catch (Exception exception)
            {
                StopAfterIoError("motion frame write", exception);
            }
        }

        void WriteControlEvent(UpperLimbControlEvent controlEvent)
        {
            if (_writer == null) return;
            try
            {
                _writer.WriteLine(JsonUtility.ToJson(controlEvent));
                _writer.Flush();
                _lastFlushTime = Time.unscaledTime;
            }
            catch (Exception exception)
            {
                StopAfterIoError("control event write", exception);
            }
        }

        void WriteInputFrameReceipt(UpperLimbInputFrameReceipt receipt)
        {
            if (_writer == null) return;
            try
            {
                UpperLimbInputFrameReceipt jsonSafeReceipt = receipt;
                jsonSafeReceipt.maximumSilenceS = ToFiniteOrZero(jsonSafeReceipt.maximumSilenceS);
                jsonSafeReceipt.frame = ToFiniteJsonFrame(jsonSafeReceipt.frame);
                _writer.WriteLine(JsonUtility.ToJson(jsonSafeReceipt));
            }
            catch (Exception exception)
            {
                StopAfterIoError("source-frame receipt write", exception);
            }
        }

        static UpperLimbJointInputFrame ToFiniteJsonFrame(UpperLimbJointInputFrame frame)
        {
            frame.timestampS = ToFiniteOrZero(frame.timestampS);
            frame.confidence = ToFiniteOrZero(frame.confidence);
            UpperLimbJointAnglesRadians angles = frame.jointAnglesRad;
            angles.shoulderFlexionRad = ToFiniteOrZero(angles.shoulderFlexionRad);
            angles.shoulderAbductionRad = ToFiniteOrZero(angles.shoulderAbductionRad);
            angles.shoulderRotationRad = ToFiniteOrZero(angles.shoulderRotationRad);
            angles.elbowFlexionRad = ToFiniteOrZero(angles.elbowFlexionRad);
            angles.forearmPronationRad = ToFiniteOrZero(angles.forearmPronationRad);
            angles.wristFlexionRad = ToFiniteOrZero(angles.wristFlexionRad);
            angles.wristDeviationRad = ToFiniteOrZero(angles.wristDeviationRad);
            angles.clavicleProtractionRad = ToFiniteOrZero(angles.clavicleProtractionRad);
            angles.clavicleElevationRad = ToFiniteOrZero(angles.clavicleElevationRad);
            angles.clavicleAxialRotationRad = ToFiniteOrZero(angles.clavicleAxialRotationRad);
            frame.jointAnglesRad = angles;
            return frame;
        }

        static float ToFiniteOrZero(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;

        static double ToFiniteOrZero(double value) =>
            double.IsNaN(value) || double.IsInfinity(value) ? 0d : value;

        public void StopRecording() => Close();

        void Close()
        {
            StreamWriter writer = _writer;
            if (writer == null) return;
            _writer = null;
            Unsubscribe();
            bool canFinalize = true;
            try
            {
                writer.Flush();
            }
            catch (Exception exception)
            {
                canFinalize = false;
                _lastError = "Final flush failed: " + exception.Message;
                Debug.LogError("[UpperLimbTraceRecorder] " + _lastError);
            }
            try
            {
                writer.Dispose();
            }
            catch (Exception exception)
            {
                canFinalize = false;
                _lastError = string.IsNullOrEmpty(_lastError)
                    ? "Close failed: " + exception.Message
                    : _lastError + " | Close failed: " + exception.Message;
                Debug.LogError("[UpperLimbTraceRecorder] " + _lastError);
            }
            if (!canFinalize || string.IsNullOrEmpty(_filePath)) return;
            const string partialSuffix = ".partial";
            if (!_filePath.EndsWith(".ndjson" + partialSuffix, StringComparison.OrdinalIgnoreCase))
            {
                _lastError = "Completed trace path did not have the expected .ndjson.partial suffix.";
                Debug.LogError("[UpperLimbTraceRecorder] " + _lastError);
                return;
            }
            string completedPath = _filePath.Substring(0, _filePath.Length - partialSuffix.Length);
            try
            {
                File.Move(_filePath, completedPath);
                _filePath = completedPath;
            }
            catch (Exception exception)
            {
                _lastError = "Could not publish completed trace: " + exception.Message;
                Debug.LogError("[UpperLimbTraceRecorder] " + _lastError);
            }
        }

        void StopAfterIoError(string operation, Exception exception)
        {
            StreamWriter writer = _writer;
            if (writer == null) return;
            _writer = null;
            Unsubscribe();
            _lastError = "Recording stopped after " + operation + " failed: " + exception.Message;
            Debug.LogError("[UpperLimbTraceRecorder] " + _lastError);
            try
            {
                writer.Dispose();
            }
            catch (Exception disposeException)
            {
                Debug.LogError("[UpperLimbTraceRecorder] Failed to close the trace after an I/O error: " +
                               disposeException.Message);
            }
        }

        internal static string ResolveEvidenceDirectory(string defaultSubdirectory)
        {
            string configured = Environment.GetEnvironmentVariable(EvidenceDirectoryVariable);
            if (!string.IsNullOrWhiteSpace(configured))
                return Path.GetFullPath(configured);

            string persistentRoot = Path.GetFullPath(Application.persistentDataPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string subdirectory = string.IsNullOrWhiteSpace(defaultSubdirectory)
                ? "NeuralifeUpperLimb" : defaultSubdirectory;
            string candidate = Path.GetFullPath(Path.Combine(persistentRoot, subdirectory));
            string prefix = persistentRoot + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "The upper-limb trace folder must stay inside persistentDataPath unless an explicit evidence directory is configured.");
            return candidate;
        }

        void Unsubscribe()
        {
            if (!controller) return;
            controller.MotionFrameProduced -= WriteFrame;
            controller.ControlEventProduced -= WriteControlEvent;
            controller.InputFrameReceiptProduced -= WriteInputFrameReceipt;
        }
    }
}
