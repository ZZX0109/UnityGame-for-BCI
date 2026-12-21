using System;
using System.IO;
using Neuralife.Sdk;
public static class Program
{
    public static int Main(string[] args)
    {
        var csv = File.ReadAllText("Examples/intent.csv");
        var log = SdkChecks.Run(csv);
        Directory.CreateDirectory("Evidence");
        File.WriteAllLines("Evidence/dotnet.txt", log);
        Console.WriteLine(string.Join("\n",log));
        return Array.Exists(log, s => s.StartsWith("FAIL")) ? 1 : 0;
    }
}
