using System;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// GLM-H10-152: exports the versioned evidence trace for the palm rotation
    /// lab. Runs the same runtime component the PlayMode tests exercise,
    /// against explicitly synthetic scripted transforms, and writes the
    /// inhand-palm-motion/v1 trace to evidence/GLM-H10-152/trace.json.
    /// Run via: -executeMethod Neuralife.VirtualHand.Editor.PalmRotationLabTraceExporter.Run
    /// </summary>
    public static class PalmRotationLabTraceExporter
    {
        private const string TracePath = "evidence/GLM-H10-152/trace.json";

        public static void Run()
        {
            var palm = new GameObject("SyntheticPalm");
            var obj = new GameObject("SyntheticObject");
            try
            {
                var lab = palm.AddComponent<PalmRotationLab>();
                lab.palm = palm.transform;
                lab.objectTransform = obj.transform;
                lab.targetLocalRotation = Quaternion.Euler(0f, 90f, 0f);

                // Deterministic normal case: stationary palm, 90° object turn.
                if (!lab.BeginTrial("synthetic-stationary-90deg"))
                {
                    throw new InvalidOperationException("BeginTrial failed");
                }
                if (!lab.RecordPose(0f))
                {
                    throw new InvalidOperationException("RecordPose(0) rejected");
                }
                obj.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                if (!lab.RecordPose(1f))
                {
                    throw new InvalidOperationException("RecordPose(1) rejected");
                }
                var result = lab.CompleteTrial();
                if (result == null || result.Status != "completed")
                {
                    throw new InvalidOperationException("expected completed trial");
                }
                if (Mathf.Abs(result.RelativeNetAngleRad.Value - Mathf.PI / 2f) > PalmRotationLab.AngleToleranceRad)
                {
                    throw new InvalidOperationException("expected 90° relative movement, got "
                        + result.RelativeNetAngleRad.Value + " rad");
                }
                if (result.ResidualAngleRad.Value > PalmRotationLab.AngleToleranceRad)
                {
                    throw new InvalidOperationException("expected residual within tolerance, got "
                        + result.ResidualAngleRad.Value + " rad");
                }

                lab.ExportTrace(TracePath);
                Debug.Log("[PalmRotationLabTraceExporter] trace written to " + TracePath
                    + " net_rad=" + result.RelativeNetAngleRad.Value
                    + " residual_rad=" + result.ResidualAngleRad.Value);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(palm);
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
