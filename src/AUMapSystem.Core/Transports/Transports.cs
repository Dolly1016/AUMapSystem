namespace AUMapSystem.Core;

/// <summary>
/// 移動装置 1 つ: はしご・ジップライン・移動足場。2 つの乗り降りする位置を結ぶ。種類ごとに、いくつでも置ける。
/// はしごとジップラインは、y の大きい方が上の端。移動足場は、はじめ from の側にある
/// </summary>
public sealed record TransportSpec
{
    public string Id { get; init; } = "";
    /// <summary>表示名</summary>
    public string? Name { get; init; }
    /// <summary>TransportKinds の種類</summary>
    public string Kind { get; init; } = "";
    /// <summary>見た目。はしごは airship・airshipGold・fungle、ジップラインは fungle、移動足場は airship。書かなければ最初の物</summary>
    public string? Style { get; init; }
    /// <summary>端の 1 つ。移動足場は、はじめこちら側にある</summary>
    public TransportEnd From { get; init; } = new();
    /// <summary>もう 1 つの端</summary>
    public TransportEnd To { get; init; } = new();
    /// <summary>ジップラインの上りの秒数（0.5〜30）。書かなければ長さで決まる</summary>
    public double? UpSeconds { get; init; }
    /// <summary>ジップラインの下りの秒数（0.5〜30）。書かなければ長さで決まる</summary>
    public double? DownSeconds { get; init; }
    /// <summary>移動足場が、乗り降りする位置からどれだけ離れて止まるか（0.6〜1.8。書かなければ 1.1）</summary>
    public double? StopDistance { get; init; }
}

/// <summary>移動装置の端: プレイヤーが乗り降りするときに立つ位置。建物を書けば、その建物の座標（建物と一緒に動く）。書かなければワールド座標</summary>
public sealed record TransportEnd
{
    /// <summary>建物。書かなければ屋外</summary>
    public string? Building { get; init; }
    /// <summary>位置（建物の座標。屋外ならワールド座標）</summary>
    public RoomPoint At { get; init; }
    public bool In(string building) => Building != null && Names.Same(Building, building);
}

/// <summary>移動装置の種類。MinLength は、2 つの端の最小の間隔（はしごは高さ、ジップラインは横）</summary>
public sealed record TransportKind(string Id, double MinLength, params string[] Styles)
{
    public string Name => UiText.T("transport." + Id);
    public string StyleOf(TransportSpec t) => t.Style ?? Styles[0];
}

public static class TransportKinds
{
    public const string Ladder = "ladder", Zipline = "zipline", Platform = "platform";
    /// <summary>移動足場の、止まる位置までの既定の距離と、使える範囲（ゲームは、足場から 2 以内のコンソールだけを使える）</summary>
    public const double DefaultStop = 1.1, MinStop = 0.6, MaxStop = 1.8, ConsoleReach = 2.1;
    /// <summary>ゲームのはしごの番号は 1 バイトで、はしご 1 つに 2 つ使う</summary>
    public const int MaxLadders = 127;

    public static readonly TransportKind[] All =
    [
        new(Ladder, 1.5, "airship", "airshipGold", "fungle"),
        new(Zipline, 4, "fungle"),
        new(Platform, DefaultStop + ConsoleReach, "airship"),
    ];
    public static TransportKind? Of(string? id) => All.FirstOrDefault(k => k.Id == id);

    /// <summary>書いてある設定と、使えるか（ほかの種類の設定は使えない）</summary>
    public static IEnumerable<(string Key, double Value, bool Ok)> Settings(TransportSpec t)
    {
        bool zipline = t.Kind == Zipline;
        if (t.UpSeconds is { } up) yield return ("upSeconds", up, zipline && up is >= 0.5 and <= 30);
        if (t.DownSeconds is { } down) yield return ("downSeconds", down, zipline && down is >= 0.5 and <= 30);
        if (t.StopDistance is { } stop) yield return ("stopDistance", stop, t.Kind == Platform && stop is >= MinStop and <= MaxStop);
    }
}

/// <summary>位置の決まった移動装置（端はワールド座標）</summary>
public sealed record PlacedTransport(TransportSpec Spec, TransportKind Kind, WorldPoint From, WorldPoint To)
{
    /// <summary>はしごの 2 つの端が、同じ x にあると見なす差</summary>
    public const double Straight = 1e-3;

    public WorldPoint Top => From.Y >= To.Y ? From : To;
    public WorldPoint Bottom => From.Y >= To.Y ? To : From;
    public double Length => Math.Sqrt((To.X - From.X) * (To.X - From.X) + (To.Y - From.Y) * (To.Y - From.Y));
    public double Stop => Spec.StopDistance ?? TransportKinds.DefaultStop;

    /// <summary>端の呼び名: はしごとジップラインは上・下、移動足場は、はじめに足場がある端・反対の端</summary>
    public string EndName(bool from) =>
        UiText.T("transport.end." + (Kind.Id == TransportKinds.Platform ? from ? "start" : "other" : from == From.Y >= To.Y ? "top" : "bottom"));

    /// <summary>最小の間隔と、今の間隔</summary>
    public (double Min, double Now) Span => Kind.Id switch
    {
        TransportKinds.Ladder => (Kind.MinLength, Math.Abs(To.Y - From.Y)),
        TransportKinds.Zipline => (Kind.MinLength, Math.Abs(To.X - From.X)),
        _ => (Stop + TransportKinds.ConsoleReach, Length),
    };

    public bool IsStraight => Kind.Id != TransportKinds.Ladder || Math.Abs(From.X - To.X) < Straight;

    /// <summary>端のワールド座標（建物が無いか、置いていなければ null）</summary>
    public static WorldPoint? At(MapProject p, TransportEnd end) =>
        end.Building == null ? end.At.Place(new WorldPoint(0, 0)) : p.Buildings.GetValueOrDefault(end.Building) is { } b ? end.At.Place(b.Origin) : null;

    public static PlacedTransport? Of(MapProject p, TransportSpec t) =>
        TransportKinds.Of(t.Kind) is { } kind && At(p, t.From) is { } from && At(p, t.To) is { } to ? new(t, kind, from, to) : null;

    /// <summary>位置の決まった移動装置（書いた順）</summary>
    public static IEnumerable<PlacedTransport> All(MapProject p) => (p.Map.Transports ?? []).Select(t => Of(p, t)).OfType<PlacedTransport>();

    /// <summary>生成できる物（短すぎる物と、まっすぐでないはしごは作れない。検査で知らせる）</summary>
    public static IEnumerable<PlacedTransport> Usable(MapProject p) => All(p).Where(t => t.IsStraight && t.Span is var (min, now) && now >= min - Straight && t.Kind.Styles.Contains(t.Kind.StyleOf(t.Spec)));
}

/// <summary>移動装置の検査。端が歩ける所にあるかは、生成のときに確かめる</summary>
static class TransportValidator
{
    public static void Validate(MapProject p, string aumap, DiagnosticLog d)
    {
        var ids = new HashSet<string>();
        int ladders = 0;
        for (int i = 0; i < (p.Map.Transports?.Count ?? 0); i++)
        {
            var t = p.Map.Transports![i];
            string ptr = $"/transports/{i}";
            if (!ids.Add(Names.Normalize(t.Id))) d.Add(DiagnosticCode.TransportIdDuplicate, aumap, ptr + "/id", new { id = t.Id });
            if (TransportKinds.Of(t.Kind) is not { } kind) { d.Add(DiagnosticCode.TransportKindUnknown, aumap, ptr + "/kind", new { value = t.Kind, kinds = string.Join(", ", TransportKinds.All.Select(k => k.Id)) }); continue; }
            var name = Named.TransportLabel(t);
            if (t.Style != null && !kind.Styles.Contains(t.Style)) d.Add(DiagnosticCode.TransportStyleUnknown, aumap, ptr + "/style", new { name, value = t.Style, styles = string.Join(", ", kind.Styles) });
            foreach (var (key, value, ok) in TransportKinds.Settings(t).Where(s => !s.Ok)) d.Add(DiagnosticCode.TransportSettingInvalid, aumap, $"{ptr}/{key}", new { name, key, value });
            bool missing = false;
            foreach (var (end, key) in new[] { (t.From, "from"), (t.To, "to") })
                if (end.Building != null && !p.Buildings.ContainsKey(end.Building))
                {
                    missing = true;
                    if (p.RoomBuilding(end.Building) is { } b) d.Add(DiagnosticCode.TransportBuildingUnplaced, aumap, $"{ptr}/{key}/building", new { name, building = b.Building.DisplayName });
                    else d.Add(DiagnosticCode.TransportBuildingUnknown, aumap, $"{ptr}/{key}/building", new { name, building = end.Building });
                }
            if (missing || PlacedTransport.Of(p, t) is not { } placed) continue;
            if (!placed.IsStraight) d.Add(DiagnosticCode.LadderNotVertical, aumap, ptr, new { name });
            else if (placed.Span is var (min, now) && now < min - PlacedTransport.Straight) d.Add(DiagnosticCode.TransportTooShort, aumap, ptr, new { name, what = UiText.T("transport.span." + kind.Id), min = Math.Round(min, 2), value = Math.Round(now, 2) });
            if (kind.Id == TransportKinds.Ladder && ++ladders == TransportKinds.MaxLadders + 1) d.Add(DiagnosticCode.LadderTooMany, aumap, ptr, new { max = TransportKinds.MaxLadders });
        }
    }
}
