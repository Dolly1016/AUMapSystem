using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>部屋割りの編集（RoomsEdit）を見せるビューの土台（部屋割り・ミニマップ）</summary>
public abstract class RoomsCanvas : WorldCanvas
{
    protected readonly RoomsEdit edit;

    /// <summary>aumap-render の最初の結果を待っている</summary>
    public bool Waiting { get; set; } = true;
    /// <summary>知らせ（ステータスバーに出す）</summary>
    public event Action<string>? Message;
    /// <summary>ビューの中で部屋を選んだ（null は、選択を外した）</summary>
    public event Action<string?>? Picked;

    protected RoomsCanvas(RoomsEdit edit)
    {
        this.edit = edit;
        edit.Changed += Refresh;
    }

    public abstract void Refresh();
    /// <summary>全体が見えるようにする</summary>
    public abstract void FitAll();

    protected void Say(string text) => Message?.Invoke(text);
    protected void Pick(string? room) => Picked?.Invoke(room);

    /// <summary>部屋の一覧での番号（色を決める）</summary>
    protected int IndexOf(string? room) => room == null ? -1 : edit.Rooms.ToList().FindIndex(r => Names.Same(r.Id, room));
}
