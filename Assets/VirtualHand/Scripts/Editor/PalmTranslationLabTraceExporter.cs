using System;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// GLM-H10-151: exports the versioned evidence trace for the palm
    /// translation lab. Runs the same runtime component the PlayMode tests
    /// exercise, against explicitly synthetic scripted transforms, and writes
    /// the inhand-palm-motion/v1 trace to evidence/GLM-H10-151/trace.json.
    /// Run via: -executeMethod Neuralife.VirtualHand.Editor.PalmTranslationLabTraceExporter.Run
    /// </summary>
    public static class PalmTranslationLabTraceExporter
    {
        private const string TracePath = "evidence/GLM-H10-151/trace.json";

        public static void Run()
        {
            var palm = new GameObject("SyntheticPalm");
            var obj = new GameObject("SyntheticObject");
            try
            {
                var lab = palm.AddComponent<PalmTranslationLab>();
                lab.palm = palm.transform;
                lab.objectTransform = obj.transform;

                // Deterministic normal case: palm stationary, 40 mm object move.
                obj.transform.position = new Vector3(0.02f, 0f, 0f);
                if (!lab.BeginTrial("synthetic-stationary-40mm"))
                {
                    throw new InvalidOperationException("BeginTrial failed");
                }
                if (!lab.RecordPose(0f))
                {
                    throw new InvalidOperationException("RecordPose(0) rejected");
                }
                obj.transform.position = new Vector3(-0.02f, 0f, 0f);
                if (!lab.RecordPose(1f))
                {
                    throw new InvalidOperationException("RecordPose(1) rejected");
                }
                var result = lab.CompleteTrial();
                if (result == null || result.Status != "completed")
                {
                    throw new InvalidOperationException("expected completed trial");
                }
                if (Mathf.Abs(result.RelativeDisplacementM.Value - 0.04f) > PalmTranslationLab.PositionToleranceM)
                {
                    throw new InvalidOperationException("expected 40 mm relative displacement, got "
                        + result.RelativeDisplacementM.Value);
                }

                lab.ExportTrace(TracePath);
                Debug.Log("[PalmTranslationLabTraceExporter] trace written to " + TracePath
                    + " displacement_m=" + result.RelativeDisplacementM.Value);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(palm);
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
