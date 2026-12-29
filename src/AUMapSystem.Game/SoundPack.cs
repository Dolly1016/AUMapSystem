using System.Text.Json.Nodes;
using AUMapSystem.Core;
using Fmod5Sharp;

namespace AUMapSystem.Game;

/// <summary>ゲームの音 1 つ（名前と長さ（秒）、中身を読む方法）</summary>
public sealed record SoundClip(string Name, double Length, Func<byte[]> Read);

/// <summary>船の環境音の設定</summary>
public sealed record AmbientData(SoundClip Clip, int MapId, double Volume, double? Distance, double? Walls, bool Muffled, double Fade);

public sealed record SoundSources(List<SoundClip> Clips, List<(string Name, List<SoundClip> Clips)> Footsteps, List<AmbientData> Ambients);

/// <summary>
/// ゲームの音から、アセットパック amongUsSounds を作る。名前は SoundNames.json の表（表に無い音は「その他/もとの名前」）。
///   pack.json の sounds      {"name", "file": 試聴に使う音, "game": {"clip", "length"}}
///   pack.json の footsteps   ゲームの足音の組（SoundGroup）
///   pack.json の ambients    くり返し鳴る環境音。船に設定があれば、その音量・距離
/// UID は、もとの名前と長さから決める（表の名前を直しても、マップの参照は変わらない）
/// </summary>
public static class SoundPack
{
    /// <summary>これより長い音（音楽）は入れない（秒）</summary>
    const double LongestSound = 60;
    /// <summary>環境音にする、いちばん短い音（秒）</summary>
    const double ShortestAmbient = 0.8;
    const string AmbientFolder = "環境音/", Other = "その他/";

    /// <summary>ゲームの形（FSB5）の音を、Ogg Vorbis か WAV にして読む音</summary>
    public static SoundClip Decoded(SoundClip clip)
    {
        var bytes = clip.Read();   // バンドルを閉じる前に読む
        return clip with { Read = () => FsbLoader.LoadFsbFromByteArray(bytes).Samples[0].RebuildAsStandardFileFormat(out var data, out _) && data != null ? data : throw new InvalidDataException(clip.Name) };
    }

    static JsonObject Names()
    {
        using var s = typeof(SoundPack).Assembly.GetManifestResourceStream("SoundNames.json")!;
        return JsonNode.Parse(s)!.AsObject();
    }

    static string Key(SoundClip c) => FormattableString.Invariant($"{c.Name}@{c.Length}");
    static string Uid(string section, string key) => AssetPack.DerivedUid(section, key);

    /// <summary>音の名前: 表（"名前@長さ" か "名前"）→ 足音（種類と番号）→ その他</summary>
    static string NameOf(JsonObject names, SoundClip c)
    {
        var clips = names["clips"]!;
        if ((string?)(clips[Key(c)] ?? clips[c.Name]) is { } name) return name;
        foreach (var (kind, label) in names["footsteps"]!.AsObject())
            if (c.Name.StartsWith("Footstep" + kind, StringComparison.Ordinal) && int.TryParse(c.Name[("Footstep" + kind).Length..], out int n)) return $"足音/{label} {n}";
        return Other + c.Name;
    }

    public static (JsonObject Sections, SortedDictionary<string, byte[]> Files) Build(SoundSources source, Action<string> log)
    {
        var names = Names();
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var sounds = new SortedDictionary<string, (string Uid, JsonObject Def)>(StringComparer.Ordinal);
        var ambients = new SortedDictionary<string, (string Uid, JsonObject Def)>(StringComparer.Ordinal);
        var used = new HashSet<string>();
        foreach (var c in source.Clips)
        {
            if (c.Length > LongestSound || !used.Add(Key(c))) continue;   // 同じ名前・同じ長さの音は、同じ音
            byte[] data;
            try { data = c.Read(); }
            catch (Exception e) { log(UiText.T("gameImport.soundFailed", new { name = c.Name, error = e.Message })); continue; }
            var name = NameOf(names, c);
            if (sounds.ContainsKey(name)) name = $"{name}（{c.Name}）";
            var uid = Uid(SoundAssets.Sounds, Key(c));
            var file = $"{SoundAssets.Folder}{uid}{(data.AsSpan().StartsWith("OggS"u8) ? ".ogg" : ".wav")}";
            files[file] = data;
            sounds[name] = (uid, new JsonObject { ["name"] = name, ["file"] = file, ["game"] = new JsonObject { ["clip"] = c.Name, ["length"] = c.Length } });
            if (!name.StartsWith(AmbientFolder, StringComparison.Ordinal) || c.Length < ShortestAmbient) continue;
            // 船の設定（マップの番号の順で、最初の物）。こもった音で鳴らしている船があれば、それも別に
            foreach (var muffled in new[] { false, true })
            {
                var set = source.Ambients.FirstOrDefault(a => a.Clip.Name == c.Name && a.Clip.Length == c.Length && a.Muffled == muffled);
                if (set == null && muffled) continue;
                var label = name[AmbientFolder.Length..] + (muffled ? "（こもった音）" : "");
                var def = new JsonObject { ["name"] = label, ["sound"] = uid };
                if (set != null && set.Volume != AmbientInfo.DefaultVolume) def["volume"] = Math.Min(AmbientInfo.MaxVolume, set.Volume);
                if (set?.Distance is { } distance) def["distance"] = distance;
                if (set?.Walls is { } walls) def["walls"] = walls;
                if (muffled) def["muffled"] = true;
                if (set != null && set.Fade != AmbientInfo.DefaultFade) def["fade"] = set.Fade;
                ambients[label] = (Uid(SoundAssets.Ambients, Key(c) + (muffled ? "/muffled" : "")), def);
            }
        }
        var steps = new JsonObject();
        foreach (var (group, clips) in source.Footsteps)
        {
            var kind = group.EndsWith("Footsteps", StringComparison.Ordinal) ? group[..^"Footsteps".Length] : group;
            var list = clips.Where(c => used.Contains(Key(c))).Select(c => (JsonNode)Uid(SoundAssets.Sounds, Key(c))).ToArray();
            if (list.Length > 0) steps[Uid(SoundAssets.Footsteps, group)] = new JsonObject { ["name"] = (string?)names["footsteps"]![kind] ?? group, ["sounds"] = new JsonArray(list) };
        }
        static JsonObject Items(SortedDictionary<string, (string Uid, JsonObject Def)> items) => new(items.Values.Select(i => KeyValuePair.Create(i.Uid, (JsonNode?)i.Def)));
        return (new JsonObject { [SoundAssets.Sounds] = Items(sounds), [SoundAssets.Footsteps] = steps, [SoundAssets.Ambients] = Items(ambients) }, files);
    }
}
