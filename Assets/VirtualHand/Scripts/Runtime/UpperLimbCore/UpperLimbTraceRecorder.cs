using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Writes accepted v1 bilateral motion frames as UTF-8 JSONL under persistentDataPath.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Trace Recorder")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbTraceRecorder : MonoBehaviour
    {
        public BilateralUpperLimbController controller;
        public string folderName = "NeuralifeUpperLimb";

        StreamWriter _writer;
        float _lastFlushTime;
        string _filePath;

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
            try
            {
                string directory = Path.Combine(Application.persistentDataPath, folderName);
                Directory.CreateDirectory(directory);
                string fileName = "upper-limb-v1-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + ".ndjson";
                _filePath = Path.Combine(directory, fileName);
                _writer = new StreamWriter(_filePath, false, new UTF8Encoding(false));
                _writer.AutoFlush = false;
                controller.MotionFrameProduced += WriteFrame;
                Debug.Log("[UpperLimbTraceRecorder] Recording: " + _filePath);
            }
            catch (Exception exception)
            {
                Debug.LogError("[UpperLimbTraceRecorder] Could not open trace file: " + exception.Message);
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
            _writer.WriteLine(JsonUtility.ToJson(frame));
        }

        void Close()
        {
            if (_writer == null)
                return;
            if (controller)
                controller.MotionFrameProduced -= WriteFrame;
            _writer.Flush();
            _writer.Dispose();
            _writer = null;
        }
    }
}
