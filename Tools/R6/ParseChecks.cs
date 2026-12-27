using System;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
class ParseChecks
{
    static int Main(string[] args)
    {
        int errors=0, count=0;
        foreach(var file in Directory.GetFiles(args[0],"*.cs",SearchOption.AllDirectories))
        {
            count++;
            var tree=CSharpSyntaxTree.ParseText(File.ReadAllText(file),new CSharpParseOptions(LanguageVersion.CSharp9),file);
            foreach(var d in tree.GetDiagnostics())if(d.Severity==DiagnosticSeverity.Error){
                Console.WriteLine(d);errors++;
            }
        }
        Console.WriteLine($"{count} C# sources parsed, {errors} syntax errors. No Unity type checking.");
        return count==0||errors>0?1:0;
    }
}
