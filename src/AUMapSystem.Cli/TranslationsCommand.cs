using System.Text.Json.Nodes;
using AUMapSystem.Core;
using AUMapSystem.Operations;

namespace AUMapSystem.Cli;

/// <summary>翻訳のキーごとの訳と、訳の無い言語。kind・name は、操作 translation.set にそのまま書ける</summary>
static class TranslationsCommand
{
    public static int Run(string[] args)
    {
        var line = new CommandLine(args, [], []);
        line.AtMost(1);
        var project = MapProject.Load(line.Map(), new DiagnosticLog());
        var languages = GameData.Load().Languages;
        CommandOutput.Print(new JsonObject
        {
            ["ok"] = true, ["revision"] = project.Files.Revision(project.AumapFile),
            ["languages"] = new JsonArray(languages.Select(l => (JsonNode)new JsonObject { ["id"] = l.Id, ["name"] = l.Name }).ToArray()),
            ["translations"] = new JsonArray(Translations.Keys(project.Map).Select(k =>
            {
                var text = Translations.Of(project.Map, k);
                var o = new JsonObject { ["kind"] = k.Kind };
                if (k.Name != "") o["name"] = k.Name;
                o["text"] = new JsonObject(text.Select(t => KeyValuePair.Create(t.Key, (JsonNode?)t.Value)));
                o["missing"] = ProjectCommands.Strings(languages.Where(l => !text.ContainsKey(l.Id)).Select(l => l.Id));
                return (JsonNode)o;
            }).ToArray()),
        });
        return ExitCodes.Ok;
    }
}
