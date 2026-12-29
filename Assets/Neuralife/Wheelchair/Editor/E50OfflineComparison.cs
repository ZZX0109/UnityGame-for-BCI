using System;
using System.IO;
using Neuralife.Wheelchair;
using UnityEditor;
using UnityEngine;

public sealed class E50OfflineComparison : EditorWindow
{
    E50Series baseline, candidate;
    long offsetUs, toleranceUs=10000;
    string result, error;

    [MenuItem("Neuralife/E50/Compare offline motion")]
    public static void Open()
    {
        var window = GetWindow<E50OfflineComparison>("E50 轨迹对比");
        window.minSize = new Vector2(410,480);
    }

    void Choose(string channel,ref E50Series series)
    {
        if (GUILayout.Button(channel+" CSV"))
        {
            string path=EditorUtility.OpenFilePanel(channel,"","csv");
            if (!string.IsNullOrEmpty(path))
            {
                result=error=null;
                series=null;
                try
                {
                    using var input=File.OpenText(path);
                    series=E50Series.Read(input);
                }
                catch (Exception e) { error=e.Message; }
            }
        }
        if (series==null) return;
        GUILayout.Label($"{series.Source} · {series.Trial}", EditorStyles.boldLabel);
        GUILayout.Label($"{series.Clock}  /  {series.Reference}  /  {series.Conditions}",EditorStyles.wordWrappedLabel);
        GUILayout.Label($"{series.Samples.Count} 帧，失效 {series.InvalidCount}，时间间隙 {series.GapCount} 处");
    }

    void OnGUI()
    {
        EditorGUILayout.HelpBox("仅用于离线观测对比。两份记录须使用相同坐标和参考点。不会修改车型或生成实车标定结论。",MessageType.Info);
        Choose("选择基准",ref baseline);
        EditorGUILayout.Space();
        Choose("选择对比记录",ref candidate);
        EditorGUILayout.Space();
        EditorGUI.BeginChangeCheck();
        offsetUs=EditorGUILayout.LongField("对比时间加值 (μs)",offsetUs);
        toleranceUs=EditorGUILayout.LongField("配对容差 (μs)",toleranceUs);
        if (EditorGUI.EndChangeCheck()) result=null;
        using (new EditorGUI.DisabledScope(baseline==null || candidate==null))
        {
            if (GUILayout.Button("按时间配对并计算差异"))
            {
                result=error=null;
                try
                {
                    var d=baseline.Compare(candidate,offsetUs,toleranceUs);
                    string Rms(double sq,int n,string unit)
                        => n==0 ? "不可观测" : $"{E50Series.Difference.Rms(sq,n):F4} {unit}  ({n} 帧)";
                    string last=d.LastPositionM.HasValue ? $"{d.LastPositionM:F4} m" : "不可观测";
                    result=$"有效配对 {d.Pairs}，排除档位冲突 {d.GearConflicts}\n"+
                        $"位置 RMSE    {Rms(d.PositionSq,d.Positions,"m")}\n"+
                        $"航向 RMSE    {Rms(d.HeadingSq,d.Headings,"°")}\n"+
                        $"速度 RMSE    {Rms(d.SpeedSq,d.Speeds,"m/s")}\n"+
                        $"转速 RMSE    {Rms(d.YawRateSq,d.YawRates,"°/s")}\n"+
                        $"最后一对可观测位置之差    {last}";
                }
                catch (InvalidDataException e) { error=e.Message; }
            }
        }
        if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error,MessageType.Error);
        if (!string.IsNullOrEmpty(result)) EditorGUILayout.HelpBox(result,MessageType.None);
    }
}
