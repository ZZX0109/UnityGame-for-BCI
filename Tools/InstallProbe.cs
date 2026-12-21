using System;
using System.IO;
using System.Linq;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.UI;
using UnityEngine;

// Copied only to the new test project's Assets/Editor. Nothing references the original games.
public static class InstallProbe
{
    public static void Run()
    {
        const string name = "com.neuralife.sdk";
        var info = PackageInfo.GetAllRegisteredPackages().Single(p => p.name == name);
        if (info.version != "1.0.0" || info.source != PackageSource.LocalTarball)
            throw new Exception("Local tarball did not resolve");
        var sample = Sample.FindByPackage(name, info.version).Single();
        if (!sample.Import(Sample.ImportOptions.OverridePreviousImports | Sample.ImportOptions.HideImportWindow))
            throw new Exception("Sample import failed");
        File.WriteAllLines("installed.txt", new[] {
            "Unity " + Application.unityVersion, name + "@" + info.version, info.source.ToString(),
            "sample=" + sample.displayName, "dependencies=" + string.Join(",",info.dependencies.Select(d => d.name))
        });
        Debug.Log("SDK04 local sample imported");
    }
}
