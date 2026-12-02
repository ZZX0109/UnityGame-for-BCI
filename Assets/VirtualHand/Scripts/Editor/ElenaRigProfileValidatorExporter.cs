#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// GLM-H01-102 evidence exporter: runs the bilateral validator against
    /// the ACTUAL prefabs/profiles and writes the ordered diagnostic table.
    /// Invoked in batchmode:  -executeMethod
    /// Neuralife.VirtualHand.Editor.ElenaRigProfileValidatorExporter.ExportDiagnostics
    /// </summary>
    public static class ElenaRigProfileValidatorExporter
    {
        public static void ExportDiagnostics()
        {
            var sides = ElenaRigProfileValidator.ValidateBothSides();
            var sb = new StringBuilder();
            sb.AppendLine("side|control|verdict|angle_deg|axis|sign_ambiguous|bone_path|note");
            foreach (var side in sides)
            {
                foreach (var note in side.Notes)
                    sb.AppendLine($"{side.Side}|NOTE|{note}");
                foreach (var ch in side.Channels)
                    sb.AppendLine(ch.ToString());
            }
            const string outDir = "evidence/GLM-H01-102";
            Directory.CreateDirectory(outDir);
            const string outPath = outDir + "/bilateral-diagnostics.csv";
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log("ElenaRigProfileValidatorExporter wrote " + outPath +
                      " (" + sides.Count + " sides)");
        }
    }
}
#endif
