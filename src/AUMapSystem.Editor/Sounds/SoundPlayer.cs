using System.Runtime.InteropServices;
using AUMapSystem.Audio;
using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>音のアセットの中身を読んで、鳴らす。鳴るのは、いつも 1 つだけ</summary>
public static class SoundPlayer
{
    /// <summary>足音の試聴の、1 歩の間隔（秒）と歩数</summary>
    const double StepSeconds = 0.35;
    const int Steps = 6;

    /// <summary>波形の区切りの数と、覚えておく音の数（読んだ音は大きいので、最近の物だけ）</summary>
    const int Bars = 240, Kept = 16;

    static readonly List<(string Key, SoundData? Sound)> recent = new();
    static readonly Dictionary<string, float[]?> waves = new();   // null は、読んでいるところか、読めなかった音
    static readonly SemaphoreSlim reading = new(Math.Clamp(Environment.ProcessorCount / 4, 1, 4));

    /// <summary>WAV を鳴らす（loop なら、くり返し）。null なら止める。画面のテストでは差し替える</summary>
    internal static Action<byte[]?, bool> Output = Play;

    /// <summary>読んだ音を忘れる（Among Us から抽出し直したとき）</summary>
    public static void Forget() { lock (recent) recent.Clear(); waves.Clear(); }

    /// <summary>Among Us のデータが無くて、鳴らせない音か</summary>
    public static bool Unavailable(AssetEntry e) => Sources(e) is { Count: > 0 } sounds && sounds.All(s => s.Pack.IsGame) && !GameAssets.Extracted;

    static SoundData? Read(SoundInfo? sound)
    {
        if (sound?.File == null) return null;
        var key = Key(sound);
        lock (recent) if (recent.FindIndex(x => x.Key == key) is >= 0 and var i) return recent[i].Sound;
        SoundData? data = null;
        try { if (sound.Read() is { } bytes) data = SoundData.Read(bytes); }
        catch (InvalidDataException) { }   // 理由は、検査で出す
        lock (recent)
        {
            recent.Add((key, data));
            if (recent.Count > Kept) recent.RemoveAt(0);
        }
        return data;
    }

    static string Key(SoundInfo sound) => sound.File == null ? sound.Ref : sound.Pack.FileKey(sound.File);

    /// <summary>試聴する音に使う、音のアセット</summary>
    static IReadOnlyList<SoundInfo> Sources(AssetEntry e) => e.Kind.Sample(e)?.Sounds ?? [];

    /// <summary>波形。まだなら null を返し、裏で読み終わったら ready を画面のスレッドで呼ぶ（読めなければ呼ばない）</summary>
    public static float[]? Wave(AssetEntry e, Action ready)
    {
        var key = e.Kind + "|" + string.Join("|", Sources(e).Select(Key));
        if (waves.TryGetValue(key, out var known)) { if (known == null) Waiting(key, ready); return known; }
        waves[key] = null;
        Waiting(key, ready);
        _ = Task.Run(async () =>
        {
            await reading.WaitAsync();
            float[]? wave;
            try { wave = Of(e)?.Peaks(Bars); }
            finally { reading.Release(); }
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (wave != null) waves[key] = wave;
                if (waiting.Remove(key, out var all) && wave != null) foreach (var a in all) a();
            });
        });
        return null;
    }
    static readonly Dictionary<string, HashSet<Action>> waiting = new();
    static void Waiting(string key, Action ready) => (waiting.TryGetValue(key, out var all) ? all : waiting[key] = new()).Add(ready);

    /// <summary>試聴できるか（中身は、まだ読まない）</summary>
    public static bool CanPlay(AssetEntry e) => Sources(e).Any(s => s.File != null) && !Unavailable(e);

    /// <summary>長さ（秒）。ゲームの音は、書いてある長さ。足音は決まらない</summary>
    public static double? Length(AssetEntry e) => e.Kind.Sample(e) is not { Steps: false, Sounds: [var sound] } ? null : sound.Game is { Length: > 0 } game ? game.Length : Read(sound)?.Length;

    /// <summary>試聴する音。足音は、続けて何歩か。鳴らせなければ null</summary>
    public static SoundData? Of(AssetEntry e)
    {
        if (e.Kind.Sample(e) is not { } sample) return null;
        var sounds = sample.Sounds.Select(Read).OfType<SoundData>().ToList();
        return sounds.Count == 0 ? null : !sample.Steps ? sounds[0]
            : SoundData.Sequence(Enumerable.Range(0, Steps).Select(i => sounds[i % sounds.Count]).ToList(), StepSeconds);
    }

    /// <summary>鳴らす。環境音は、その音量で、止めるまでくり返す</summary>
    public static void Start(AssetEntry e, double? volume = null)
    {
        if (e.Kind.Sample(e) is { } sample && Of(e) is { } sound) Output(sound.ToWav(volume ?? sample.Volume), sample.Loops);
    }

    public static void Stop() => Output(null, false);

    // ---------------------------------------------------------------- 再生

    const uint Async = 1, NoDefault = 2, Memory = 4, Loop = 8;
    static GCHandle playing;

    [DllImport("winmm.dll", SetLastError = true)]
    static extern bool PlaySoundW(IntPtr sound, IntPtr module, uint flags);

    static void Play(byte[]? wav, bool loop)
    {
        PlaySoundW(IntPtr.Zero, IntPtr.Zero, 0);   // 前の音を止めてから、その中身を放す
        if (playing.IsAllocated) playing.Free();
        if (wav == null) return;
        playing = GCHandle.Alloc(wav, GCHandleType.Pinned);
        PlaySoundW(playing.AddrOfPinnedObject(), IntPtr.Zero, Async | NoDefault | Memory | (loop ? Loop : 0));
    }
}
