using AUMapSystem.Core;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace AUMapSystem.Editor;

/// <summary>Among Us から画像と音を抽出し（aumap-game import）、経過を出す欄。場所を決めるウィンドウと、初回のセットアップで使う</summary>
public sealed class GameImportProgress : TextBox
{
    /// <summary>取り込む処理（ゲームのディレクトリ、経過、止める合図）</summary>
    public delegate Task<ToolResult> Import(string folder, Action<string> progress, CancellationToken cancel);

    protected override Type StyleKeyOverride => typeof(TextBox);

    readonly Import import;
    CancellationTokenSource? cancel;

    /// <summary>import は、画面のテストで差し替える</summary>
    public GameImportProgress(Import? import)
    {
        this.import = import ?? ((folder, progress, cancel) => Tools.Game(progress, cancel, folder == "" ? ["import"] : ["import", folder]));
        IsReadOnly = true; AcceptsReturn = true; TextWrapping = TextWrapping.Wrap;
    }

    void Log(string line) => Dispatcher.UIThread.Post(() =>
    {
        Text += (Text?.Length > 0 ? "\n" : "") + line;
        CaretIndex = Text!.Length;
    });

    /// <summary>取り込む（folder が空なら、ゲームを探す）。できなければ、理由を欄に出して false</summary>
    public async Task<bool> Run(string folder)
    {
        Text = "";
        cancel = new CancellationTokenSource();
        try
        {
            var result = await import(folder, Log, cancel.Token);
            if (result.ExitCode != ExitCodes.Ok) { Log(UiText.T("gameImport.failed", new { error = result.ErrorMessage })); return false; }
            AppWindows.GameDataChanged();
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception e) when (Faults.IsProcess(e)) { Log(UiText.T("gameImport.failed", new { error = e.Message })); return false; }
    }

    /// <summary>取り込みを止める（ウィンドウを閉じたとき）</summary>
    public void Cancel() => cancel?.Cancel();
}
