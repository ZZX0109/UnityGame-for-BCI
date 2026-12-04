using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Writes v2 motion frames and control events as UTF-8 JSONL under persistentDataPath.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Trace Recorder")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbTraceRecorder : MonoBehaviour
    {
        public BilateralUpperLimbController controller;
        public string folderName = "NeuralifeUpperLimb";
        public bool recordOnStart = true;
        [Min(1f)] public float framesPerSecond = 50f;

        StreamWriter _writer;
        float _lastFlushTime;
        string _filePath;
        double _nextLeftFrameTimestampS;
        double _nextRightFrameTimestampS;

        public string FilePath => _filePath;
        public bool IsRecording => _writer != null;

        void Start()
        {
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (!controller)
            {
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
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (!controller)
            {
                error = "BilateralUpperLimbController is missing.";
                return false;
            }
            try
            {
                string directory = UpperLimbLabEvidenceCapture.ResolveEvidenceDirectory(folderName);
                Directory.CreateDirectory(directory);
                string fileName = "upper-limb-v2-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") +
                    "-" + Guid.NewGuid().ToString("N") + ".ndjson";
                _filePath = Path.Combine(directory, fileName);
                _writer = new StreamWriter(_filePath, false, new UTF8Encoding(false));
                _writer.AutoFlush = false;
                _nextLeftFrameTimestampS = 0d;
                _nextRightFrameTimestampS = 0d;
                controller.MotionFrameProduced += WriteFrame;
                controller.ControlEventProduced += WriteControlEvent;
                Debug.Log("[UpperLimbTraceRecorder] Recording: " + _filePath);
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not open trace file: " + exception.Message;
                return false;
            }
        }

        void Update()
        {
            if (_writer != null && Time.unscaledTime - _lastFlushTime >= 0.5f)
            {
                _writer.Flush();
                _lastFlushTime = Time.unscaledTime;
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
            _writer.WriteLine(JsonUtility.ToJson(frame));
        }

        void WriteControlEvent(UpperLimbControlEvent controlEvent)
        {
            if (_writer == null) return;
            _writer.WriteLine(JsonUtility.ToJson(controlEvent));
            _writer.Flush();
            _lastFlushTime = Time.unscaledTime;
        }

        public void StopRecording() => Close();

        void Close()
        {
            if (_writer == null)
                return;
            if (controller)
            {
                controller.MotionFrameProduced -= WriteFrame;
                controller.ControlEventProduced -= WriteControlEvent;
            }
            _writer.Flush();
            _writer.Dispose();
            _writer = null;
        }
    }
}
