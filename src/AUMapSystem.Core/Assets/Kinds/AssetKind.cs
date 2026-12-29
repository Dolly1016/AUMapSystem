using System.Text.Json.Nodes;

namespace AUMapSystem.Core;

/// <summary>
/// アセットの種類。種類によって変わることは、どれもこのクラスを継承した物が決める。
/// 種類を足すときは、継承したクラスを 1 つ書いて、下の一覧と、目録の節の順（Written）に並べる
/// </summary>
public abstract class AssetKind(string section, string nameKey)
{
    public static readonly AssetKind Pattern = new PatternKind(), Door = new DoorKind(), Pillar = new PillarKind(), Object = new ObjectKind(), Task = new TaskKind(), Theme = new ThemeKind(),
        ScatterBrush = new ScatterBrushKind(), MeshStamp = new MeshStampKind(), Railing = new RailingKind(), FloorRim = new FloorRimKind(), Minigame = new MinigameKind(),
        Window = new WindowKind(), Frame = new FrameKind(), Sound = new SoundKind(), Footstep = new FootstepKind(), Ambient = new AmbientKind();
    /// <summary>パックの画像（目録に定義の無い物）</summary>
    public static readonly AssetKind Image = new ImageKind();

    /// <summary>目録に定義を書く種類。一覧に出す順</summary>
    public static readonly IReadOnlyList<AssetKind> Defined = [Pattern, Door, Window, Pillar, Object, Task, Theme, ScatterBrush, MeshStamp, Railing, FloorRim, Frame, Sound, Footstep, Ambient, Minigame];
    /// <summary>目録に定義を書く種類。目録に書く順（検査もこの順）</summary>
    public static readonly IReadOnlyList<AssetKind> Written = [Pattern, Door, Window, Pillar, Railing, FloorRim, Frame, Sound, Footstep, Ambient, Object, Task, Theme, ScatterBrush, MeshStamp, Minigame];
    /// <summary>種類を選ぶ欄に出す順</summary>
    public static readonly IReadOnlyList<AssetKind> Listed = [Pattern, Door, Pillar, Object, Task, Theme, ScatterBrush, MeshStamp, Railing, FloorRim, Minigame, Window, Frame, Sound, Footstep, Ambient, Image];

    /// <summary>目録の節の種類（節でなければ null）</summary>
    public static AssetKind? OfSection(string section) => Written.FirstOrDefault(k => k.Section == section);

    /// <summary>定義を書く目録の節（画像は ""）</summary>
    public string Section => section;
    /// <summary>画面に出す名前</summary>
    public string Name => UiText.T(nameKey);
    public override string ToString() => section;

    /// <summary>表示名を / で区切って、まとめられるか</summary>
    public virtual bool AllowsFolders => false;
    /// <summary>画面に出す、アセットの短い名前と、詳しい名前</summary>
    public virtual string ShortName(AssetEntry e) => e.Name;
    public virtual string FullName(AssetEntry e) => e.Name;

    /// <summary>新しいアセットの定義のひな形</summary>
    public virtual JsonObject Template() => new();

    /// <summary>プレビューに使う画像（パックの中のパス。無ければ null）</summary>
    public virtual string? Preview(AssetPack pack, JsonObject def) => null;

    /// <summary>置いた部屋で見せる物か（そうでなければ、画像や形だけで見せる）</summary>
    public virtual bool ShownInRoom(JsonObject? def) => false;

    /// <summary>試聴する物（音でなければ null）</summary>
    public virtual SoundSample? Sample(AssetEntry e) => null;
    public virtual bool HasSound => false;

    /// <summary>この種類だけの項目</summary>
    protected abstract IReadOnlyList<AssetField> OwnFields { get; }
    /// <summary>定義に書ける項目</summary>
    public IEnumerable<AssetField> Fields => AssetField.Common.Concat(OwnFields);

    /// <summary>文字で書く値</summary>
    public virtual IReadOnlyList<string> TextKeys => [];
    /// <summary>文字で書く値のうち、文字でない物（無ければ null）</summary>
    public string? WrongText(JsonObject def) => TextKeys.FirstOrDefault(key => def[key] is { } value && value.Text() == null);

    /// <summary>定義が使える形か（どの種類にもある項目は、呼ぶ側が見る）</summary>
    internal virtual void Check(AssetCheck check) { }

    /// <summary>一覧（aumap-cli assets）に出す、この種類の値</summary>
    public virtual void Describe(AssetEntry e, JsonObject into) { }
}

/// <summary>パックの画像。目録に定義は無い</summary>
sealed class ImageKind() : AssetKind("", "AssetCatalog.KindName.7")
{
    protected override IReadOnlyList<AssetField> OwnFields => [];
    public override string ShortName(AssetEntry e) => Path.GetFileName(e.Name);
    public override string FullName(AssetEntry e) => e.Ref;
}
