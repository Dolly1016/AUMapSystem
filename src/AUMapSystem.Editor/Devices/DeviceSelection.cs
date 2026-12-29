using AUMapSystem.Core;

namespace AUMapSystem.Editor;

/// <summary>「ベント・サボタージュ・タスク」のウィンドウで選んだ物。選んだ物で変わることは、どれもここに聞く</summary>
public abstract record DeviceSelection
{
    /// <summary>まだあるか</summary>
    public abstract bool Exists(DevicesEdit edit);
    /// <summary>右の欄に出す（まだある物だけ）</summary>
    internal abstract void Show(DevicesPanel panel);
    /// <summary>削除する（ベントは、置いた画面で削除する）</summary>
    public virtual bool Remove(DevicesEdit edit) => false;
    /// <summary>強調するコンソールの、タスクの種類</summary>
    public virtual string? ConsoleType(DevicesEdit edit) => null;

    /// <summary>一覧で同じ物か</summary>
    public virtual bool Same(DeviceSelection other) => Equals(other);
    /// <summary>ビューで強調するベントか</summary>
    public virtual bool Marks(PlacedVent vent) => false;
    /// <summary>ビューで強調するつながりか</summary>
    public virtual bool Marks(VentLink link) => false;

    public sealed record Vent(ObjectRef Ref) : DeviceSelection
    {
        public override bool Exists(DevicesEdit edit) => edit.Vents.Any(Marks);
        internal override void Show(DevicesPanel panel) => panel.ShowVent(Ref);
        public override bool Same(DeviceSelection other) => other.IsVent(Ref);
        protected override bool IsVent(ObjectRef r) => Ref.Is(r);
        public override bool Marks(PlacedVent vent) => vent.Ref.Is(Ref);
        public override bool Marks(VentLink link) => link.From.Is(Ref) || link.To.Is(Ref);
    }

    /// <summary>つながり（順番は問わない）</summary>
    public sealed record Link(ObjectRef From, ObjectRef To) : DeviceSelection
    {
        public override bool Exists(DevicesEdit edit) => edit.Links.Any(Marks);
        internal override void Show(DevicesPanel panel) => panel.ShowLink(this);
        public override bool Remove(DevicesEdit edit) => edit.Unlink(From, To);
        public override bool Marks(VentLink link) => link.Joins(From, To);
    }

    public sealed record Sabotage(string Kind) : DeviceSelection
    {
        public override bool Exists(DevicesEdit edit) => edit.Sabotage(Kind) != null;
        internal override void Show(DevicesPanel panel) => panel.ShowSabotage(Kind);
        public override bool Remove(DevicesEdit edit) => edit.RemoveSabotage(Kind);
        public override string? ConsoleType(DevicesEdit edit) => SabotageKind.Of(Kind)?.TaskType;
    }

    /// <summary>タスクの表（common・long・short）と、その中の番号</summary>
    public sealed record Task(string List, int Index) : DeviceSelection
    {
        public override bool Exists(DevicesEdit edit) => Index < edit.Tasks(List).Count;
        internal override void Show(DevicesPanel panel) => panel.ShowTask(this);
        public override bool Remove(DevicesEdit edit) => edit.SetTasks("task.remove", List, edit.Tasks(List).Where((_, i) => i != Index));
        public override string? ConsoleType(DevicesEdit edit) => edit.TypeOf(edit.Tasks(List)[Index]);
    }

    protected virtual bool IsVent(ObjectRef r) => false;
}
