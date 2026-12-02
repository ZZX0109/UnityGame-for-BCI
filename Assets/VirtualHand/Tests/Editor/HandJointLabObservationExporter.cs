#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-107 evidence exporter: with NO prior action script, binds the
    /// real two-hand lab, drives each side's observation-channel combination
    /// (self-selected), and writes the ordered signed axis-angle table plus
    /// the 30-path flexion regression receipt.
    /// -executeMethod Neuralife.VirtualHand.Tests.HandJointLabObservationExporter.Export
    /// </summary>
    public static class HandJointLabObservationExporter
    {
        public static void Export()
        {
            GameObject leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab");
            GameObject rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            if (leftPrefab == null || rightPrefab == null)
                throw new InvalidOperationException("Elena prefabs must resolve");

            var root = new GameObject("H02-107ExporterRoot");
            try
            {
                var lab = root.AddComponent<HandJointLab>();
                var left = UnityEngine.Object.Instantiate(leftPrefab, root.transform);
                var right = UnityEngine.Object.Instantiate(rightPrefab, root.transform);
                lab.leftDriver = left.GetComponentInChildren<HandRigDriver>(true);
                lab.rightDriver = right.GetComponentInChildren<HandRigDriver>(true);
                lab.Bind();

                var sb = new StringBuilder();
                sb.AppendLine("side|channel|control_index|label|centered_value|excursion_value|" +
                              "signed_delta_deg|sign_resolvable|sign_note|delta_axis|bone_path|coupled_count");

                foreach (var side in new[] { HandSide.Left, HandSide.Right })
                {
                    lab.ResetControls(side);
                    for (int channel = 0; channel < HandJointLab.ObservationChannelCount; channel++)
                    {
                        int controlIndex = HandJointLab.ObservationControlIndices[channel];
                        float centered = lab.GetObservationControl(side, channel);

                        // Self-selected combination: full excursion for each
                        // observation channel in isolation.
                        lab.SetObservationControl(side, channel, 1f);
                        var signed = lab.ReadSignedJoint(side, channel, Vector3.right);
                        sb.AppendLine(string.Format(
                            "{0}|obs{1}|{2}|{3}|{4:F2}|1.00|{5:F3}|{6}|{7}|({8:F3},{9:F3},{10:F3})|{11}|{12}",
                            side, channel, controlIndex,
                            HandJointLab.ControlLabels[controlIndex], centered,
                            signed.SignedDeltaDeg, signed.SignResolvable,
                            signed.SignNote ?? "",
                            signed.DeltaAxis.x, signed.DeltaAxis.y, signed.DeltaAxis.z,
                            signed.BonePath ?? "",
                            lab.GetObservationCoupledPaths(side, channel).Count));
                        lab.ResetControls(side);
                    }

                    // The original 30-path flexion regression receipt.
                    int flexed = 0;
                    for (int channel = 0; channel < HandJointLab.FlexionChannelCount; channel++)
                    {
                        lab.SetFlexionControl(side, channel, 1f);
                        var reading = lab.ReadDrivenJoint(side, channel);
                        if (reading.Valid && reading.DeltaDeg > 2f) flexed++;
                        lab.ResetControls(side);
                    }
                    sb.AppendLine(string.Format("{0}|REGRESSION|flexion_targets_moved={1}/15", side, flexed));
                }

                const string outDir = "evidence/GLM-H02-107";
                Directory.CreateDirectory(outDir);
                const string outPath = outDir + "/observation-export.csv";
                File.WriteAllText(outPath, sb.ToString());
                Debug.Log("HandJointLabObservationExporter wrote " + outPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
#endif
