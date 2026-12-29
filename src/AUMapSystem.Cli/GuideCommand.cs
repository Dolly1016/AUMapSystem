using System.Reflection;
using AUMapSystem.Core;

namespace AUMapSystem.Cli;

/// <summary>ツールに入っている使い方の説明（Guide/*.md）。項目を書かなければ、最初に読む物（start）</summary>
static class GuideCommand
{
    const string First = "start";

    public static int Run(string[] args)
    {
        var line = new CommandLine(args, [], []);
        line.AtMost(1);
        var topic = line.Positional.FirstOrDefault() ?? First;
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream($"Guide/{topic}")
            ?? throw new UsageException($"項目は {string.Join("・", assembly.GetManifestResourceNames().Where(n => n.StartsWith("Guide/")).Select(n => n["Guide/".Length..]).Order())} のどれかです: {topic}");
        using var reader = new StreamReader(stream);
        Console.WriteLine(reader.ReadToEnd().TrimEnd());
        return ExitCodes.Ok;
    }
}
