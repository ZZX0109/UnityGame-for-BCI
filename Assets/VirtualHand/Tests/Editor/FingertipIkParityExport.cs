// H05-102 r2 (hour17): exports a parity case for the Python oracle.
// The test solves ONE real-Elena two-target case, then writes the chain
// geometry (frozen bind localPositions), the solved control vector and
// the achieved tip positions to evidence/GLM-H05-102/parity-case.json.
// The Python script re-runs the SAME forward kinematics from the same
// controls and must reproduce the same tip positions within tolerance.
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipIkParityExport
    {
        const string RigPath = "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";

        [Test]
        public void Export_ParityCase()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ElenaNativeRigProfile>(RigPath);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var instance = (GameObject)UnityEngine.Object.Instantiate(prefab);
            try
            {
                var provider = FingertipIkPoseProvider.BuildFromProfile(
                    profile, instance.transform, "R", null);

                var indexTip = provider.TipBindPosition(1);
                var middleTip = provider.TipBindPosition(2);
                var targets = new[]
                {
                    new FingertipIkTarget
                    { Digit = 1, Position = indexTip + new Vector3(0f, -0.002f, 0f) },
                    new FingertipIkTarget
                    { Digit = 2, Position = middleTip + new Vector3(0f, -0.002f, 0f) },
                };
                var result = provider.SolveTargets(targets, null);

                var chainPos = provider.ExportChainLocalPositionsForParity();
                // Hand-built JSON (JsonUtility cannot express nested arrays).
                var sb = new System.Text.StringBuilder();
                sb.Append("{\n \"contract\": \"h05-102-parity/1.0\",\n");
                sb.Append(" \"chainLocalPos\": [\n");
                for (int d = 0; d < chainPos.Length; d++)
                {
                    sb.Append("  [");
                    for (int k = 0; k < chainPos[d].Length; k++)
                    {
                        var v = chainPos[d][k];
                        sb.Append($"[{v.x:R},{v.y:R},{v.z:R}]{(k < chainPos[d].Length - 1 ? "," : "")}");
                    }
                    sb.Append($"]{(d < chainPos.Length - 1 ? "," : "")}\n");
                }
                sb.Append(" ],\n \"dofDigit\": [");
                sb.Append(string.Join(",", provider.ExportDofDigitForParity()));
                sb.Append("],\n \"dofChainIndex\": [");
                sb.Append(string.Join(",", provider.ExportDofChainIndexForParity()));
                sb.Append("],\n \"controls\": [");
                var cs = result.Controls;
                for (int i = 0; i < cs.Length; i++)
                    sb.Append(cs[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                        + (i < cs.Length - 1 ? "," : ""));
                sb.Append("],\n \"targets\": [");
                for (int i = 0; i < targets.Length; i++)
                {
                    var t = targets[i].Position;
                    sb.Append($"{{\"digit\":{targets[i].Digit},\"p\":[{t.x:R},{t.y:R},{t.z:R}]}}");
                    if (i < targets.Length - 1) sb.Append(",");
                }
                sb.Append("],\n \"achieved\": [");
                for (int i = 0; i < result.Tips.Length; i++)
                {
                    var p = result.Tips[i].AchievedPosition;
                    sb.Append($"{{\"digit\":{result.Tips[i].Digit},\"p\":[{p.x:R},{p.y:R},{p.z:R}]}}");
                    if (i < result.Tips.Length - 1) sb.Append(",");
                }
                sb.Append("]\n}\n");
                Directory.CreateDirectory("evidence/GLM-H05-102");
                File.WriteAllText("evidence/GLM-H05-102/parity-case.json", sb.ToString());
                Assert.That(File.Exists("evidence/GLM-H05-102/parity-case.json"), Is.True);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
    }
}
