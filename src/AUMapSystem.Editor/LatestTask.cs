using AUMapSystem.Core;
using Avalonia.Threading;

namespace AUMapSystem.Editor;

/// <summary>編集に合わせて別のプロセスを動かす。頼まれてから少し待って動かし、動いている間に頼まれたら、終わってからもう 1 度だけ動かす</summary>
public sealed class LatestTask : IDisposable
{
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);

    readonly Func<Task> run;
    readonly DispatcherTimer wait;
    bool again;

    /// <summary>動いているか、これから動く</summary>
    public bool Busy => Running || wait.IsEnabled;
    public bool Running { get; private set; }
    public bool Disposed { get; private set; }

    public event Action? Started;
    /// <summary>動かせなかった（理由）</summary>
    public event Action<string>? Failed;

    public LatestTask(Func<Task> run)
    {
        this.run = run;
        wait = new DispatcherTimer(Settle, DispatcherPriority.Background, (_, _) => { wait!.Stop(); Run(); });
        wait.Stop();
    }

    public void Dispose() { Disposed = true; wait.Stop(); }

    /// <summary>少し待ってから動かす（続けて呼ばれたら、最後から数える）</summary>
    public void Request() { wait.Stop(); wait.Start(); }

    async void Run()
    {
        if (Running) { again = true; return; }
        Running = true;
        Started?.Invoke();
        try
        {
            do
            {
                again = false;
                await run();
            } while (again && !Disposed);
        }
        catch (Exception e) when (Faults.IsProcess(e)) { if (!Disposed) Failed?.Invoke(e.Message); }
        finally { Running = false; }
    }
}
