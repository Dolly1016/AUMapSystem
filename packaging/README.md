# 配り方

| 配る物 | 公開先 | 入れ方 |
|---|---|---|
| `aumap-cli`・`aumap-render`・`aumap-game`・`aumap-draw` | NuGet | `dotnet tool install -g aumap-cli` など（.NET 10 SDK が要る） |
| エディタ | GitHub Releases と winget | `winget install Dolly.AUMapEditor`（ほかに要る物は無い） |

## 作る

1. `Directory.Build.props` の `Version` と、`runtime/AUMapRuntime/Plugin.cs` のバージョンを上げて、コミットする。
2. 作る。公開はしない。

   ```
   powershell -ExecutionPolicy Bypass -File packaging/build.ps1
   ```

`artifacts/release/<バージョン>/` に、パッケージ 4 つ、エディタのインストーラー、winget のマニフェストができる。インストーラーを作り直すとハッシュが変わるので、公開するのは、マニフェストと同じ回に作った物にする。

## 公開する

順番を変えない。NuGet の版とコミットの印は、出した後に差し替えられない。

1. リポジトリを public にする（初回だけ。winget は、誰でもダウンロードできる URL が要る）。
2. GitHub Releases に、`v<バージョン>` のタグでインストーラーを出す。

   ```
   gh release create v0.1.0 artifacts/release/0.1.0/AUMapEditor-0.1.0-setup.exe --title 0.1.0 --notes-file <変更点>
   ```

3. NuGet に出す。API キーは nuget.org で作り、ファイルやコミットに書かない。

   ```
   dotnet nuget push "artifacts/release/0.1.0/*.nupkg" --source https://api.nuget.org/v3/index.json --api-key <キー>
   ```

4. winget に出す。`artifacts/release/<バージョン>/winget/manifests` の中身を、`microsoft/winget-pkgs` のフォークに足して、プルリクエストを送る。

## 変えない物

- `Editor.iss` の `AppId` と、winget の `ProductCode`。変えると、前の版を更新できない。
- パッケージの名前（`aumap-cli` など）と `Dolly.AUMapEditor`。
