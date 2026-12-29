using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// 手元の Among Us から取り出したエディタ用のデータ（aumap-game import が書く）。配布しない。
///   gamedata/game.json        ゲームの言語（SupportedLangs の名前と、その言語での名前）と、部屋の種類（SystemTypes）の訳（言語 → 文字）
///   gamedata/count_icon.png   アドミンの人数の印
///   gamedata/media/           アセットパック amongUs の画像と音（GameAssets）
/// ドア・ベント・移動装置の一覧と大きさは、ツールに入っている（GameAssets の parts）。画像を抽出していなければ、表示できないことを示す模様（Unavailable）になる
/// </summary>
public sealed class GameData
{
    public const string FileName = "game.json";
    public const string CountIconFile = "count_icon.png";
    /// <summary>一覧の、部品の節と、その中の種類（画像を置くディレクトリの名前も同じ）</summary>
    public const string PartsSection = "parts", DoorsDir = "doors", VentsDir = "vents", TransportsDir = "transports";

    /// <summary>ドアの種類に template が無いときのドアの部品（プラグインの DoorPlacer と同じ。横のドア・縦のドア）</summary>
    public const string FrontDoorPath = "Electrical/BottomDoor", SideDoorPath = "Office/RightDoor";

    /// <summary>読む所を変える環境変数（自動テストと、取り込みの試しで使う）</summary>
    public const string DirVariable = "AUMAP_GAME_DATA";

    public static string Dir => Environment.GetEnvironmentVariable(DirVariable) is { Length: > 0 } set ? set
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AUMapEditor", "gamedata");

    /// <summary>
    /// ゲームの言語（並びはゲームの番号順）。手元の Among Us から取り出した物が無ければ、既定（Default）。
    /// Id は SupportedLangs の名前（プラグインは今の言語を languageID.ToString() で引くので、訳はこの名前で書く）
    /// </summary>
    public IReadOnlyList<GameLanguage> Languages { get; init; } = GameLanguage.Default;

    /// <summary>部屋の種類 → 言語 → 訳</summary>
    public IReadOnlyDictionary<string, Dictionary<string, string>> SystemTypes { get; init; } = new Dictionary<string, Dictionary<string, string>>();
    /// <summary>人数の印の PNG</summary>
    public string CountIconPath { get; init; } = "";
    const int CountIconWidth = 30, CountIconHeight = 25;
    /// <summary>ドアの部品のパス（Polus の船からの道のり。ドアの種類の template）→ ドアの絵</summary>
    public IReadOnlyDictionary<string, GameDoor> Doors { get; init; } = new Dictionary<string, GameDoor>();

    /// <summary>出力のドア（kind が front か side、template が空なら既定の部品）の画像。知らない部品なら null</summary>
    public GameDoor? Door(string? template, string? kind) =>
        Doors.GetValueOrDefault(string.IsNullOrEmpty(template) ? (kind == "front" ? FrontDoorPath : SideDoorPath) : template);

    /// <summary>ベントの見た目（VentStyles）→ 閉じたベントの画像（1 単位の画素は、船の中での縮尺を含む）</summary>
    public IReadOnlyDictionary<string, GameSprite> Vents { get; init; } = new Dictionary<string, GameSprite>();
    /// <summary>移動装置のスプライトの名前（TransportSprite）→ 画像</summary>
    public IReadOnlyDictionary<string, GameSprite> Transports { get; init; } = new Dictionary<string, GameSprite>();

    static GameData? cached;

    /// <summary>覚えた中身を捨てる（ゲームから取り込み直した後に、次の Load で読み直す）</summary>
    public static void Forget() => cached = null;

    /// <summary>置き場から読む（無ければ空。1 度読んだら覚えておく）</summary>
    public static GameData Load(string? dir = null)
    {
        if (dir == null && cached != null) return cached;
        dir ??= Dir;
        var types = new Dictionary<string, Dictionary<string, string>>();
        var path = Path.Combine(dir, FileName);
        if (File.Exists(path))
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path))?["systemTypes"] is JsonObject st)
                    foreach (var (k, v) in st)
                        if (v is JsonObject langs) types[k] = langs.ToDictionary(x => x.Key, x => x.Value?.GetValue<string>() ?? "");
            }
            catch (Exception e) when (Faults.IsUnreadable(e)) { }   // 読めなければ無いのと同じ
        var languages = new List<GameLanguage>();
        if (File.Exists(path))
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path))?["languages"] is JsonArray ls)
                    foreach (var l in ls.OfType<JsonObject>())
                        if (l["id"]?.GetValue<string>() is { Length: > 0 } id) languages.Add(new GameLanguage(id, l["name"]?.GetValue<string>() ?? id));
            }
            catch (Exception e) when (Faults.IsUnreadable(e)) { }   // 読めなければ既定
        var icon = Path.Combine(dir, CountIconFile);
        var data = new GameData
        {
            SystemTypes = types, CountIconPath = File.Exists(icon) ? icon : Unavailable.File(CountIconWidth, CountIconHeight),
            Languages = languages.Count > 0 ? languages : GameLanguage.Default,
            Doors = ReadDoors(Parts(DoorsDir), dir), Vents = ReadSprites(Parts(VentsDir), dir), Transports = ReadSprites(Parts(TransportsDir), dir),
        };
        if (dir == Dir) cached = data;
        return data;
    }

    static JsonNode Parts(string kind) => GameAssets.Manifest[PartsSection]![kind]!;

    /// <summary>{"sprites": {名前: {"image": "vents/….png"（media の中）, "size", "pivot", "ppu"}}}</summary>
    static Dictionary<string, GameSprite> ReadSprites(JsonNode parts, string dir) => parts["sprites"]!.AsObject().ToDictionary(x => x.Key, x =>
    {
        var s = x.Value!;
        var file = Path.Combine(dir, "media", (string)s["image"]!);
        int w = (int)s["size"]![0]!, h = (int)s["size"]![1]!;
        return new GameSprite(x.Key, File.Exists(file) ? file : Unavailable.File(w, h), w, h, s["pivot"]![0]!.GetValue<double>(), s["pivot"]![1]!.GetValue<double>(), s["ppu"]!.GetValue<double>());
    }, StringComparer.Ordinal);

    /// <summary>{"templates": {部品の道のり: {"scaleX", "flipX", "flipY", "open": 画像の名前, "closed": 画像の名前}}, "sprites": …}</summary>
    static Dictionary<string, GameDoor> ReadDoors(JsonNode parts, string dir)
    {
        var sprites = ReadSprites(parts, dir);
        return parts["templates"]!.AsObject().ToDictionary(x => x.Key, x => new GameDoor(x.Key, x.Value!["scaleX"]!.GetValue<double>(), (bool)x.Value["flipX"]!, (bool)x.Value["flipY"]!,
            sprites[(string)x.Value["open"]!], sprites[(string)x.Value["closed"]!]), StringComparer.Ordinal);
    }

    /// <summary>ゲームの部屋の種類の訳（日本語、無ければ英語。無ければ null）</summary>
    public string? Translate(string systemType) =>
        SystemTypes.TryGetValue(systemType, out var l) ? l.GetValueOrDefault("Japanese") ?? l.GetValueOrDefault("English") : null;
}

/// <summary>
/// ゲームのスプライトの絵（Image は PNG のパス。大きさはスプライトの矩形の画素、Pivot はその中の左下からの割合、Ppu は 1 単位の画素）
/// </summary>
public sealed record GameSprite(string Name, string Image, int Width, int Height, double PivotX, double PivotY, double Ppu)
{
    /// <summary>基準点からの範囲（単位。縮尺 1、反転なし）</summary>
    public (double X0, double Y0, double X1, double Y1) Bounds =>
        (-PivotX * Width / Ppu, -PivotY * Height / Ppu, (1 - PivotX) * Width / Ppu, (1 - PivotY) * Height / Ppu);
}

/// <summary>
/// Polus のドアの部品（PlainDoor）: Path は船からの道のり、ScaleX は船の中での横の縮尺（lossyScale の x）、
/// Open・Closed は開け閉めのアニメーション（OpenDoorAnim・CloseDoorAnim）の最後のコマの絵
/// </summary>
public sealed record GameDoor(string Path, double ScaleX, bool FlipX, bool FlipY, GameSprite Open, GameSprite Closed);

/// <summary>ゲームの言語: Id は SupportedLangs の名前（訳を書くときのキー）、Name はその言語での名前（日本語、Español など）</summary>
public sealed record GameLanguage(string Id, string Name)
{
    /// <summary>既定の言語（Among Us の SupportedLangs の 16 言語。番号順）。ゲームから取り込んだ物があれば、そちらを使う</summary>
    public static readonly IReadOnlyList<GameLanguage> Default = new GameLanguage[]
    {
        new("English", "English"), new("Latam", "Español (Latinoamérica)"), new("Brazilian", "Português (Brasil)"), new("Portuguese", "Português"),
        new("Korean", "한국어"), new("Russian", "Русский"), new("Dutch", "Nederlands"), new("Filipino", "Bisaya"),
        new("French", "Français"), new("German", "Deutsch"), new("Italian", "Italiano"), new("Japanese", "日本語"),
        new("Spanish", "Español"), new("SChinese", "简体中文"), new("TChinese", "繁體中文"), new("Irish", "Gaeilge"),
    };
}
