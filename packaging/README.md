# 配り方

エディタとコマンドを、NuGet の .NET ツールとして配る。使う人には .NET 10 SDK が要る。

1. `Directory.Build.props` の `Version` と、`runtime/AUMapRuntime/Plugin.cs` のバージョンを上げて、コミットする。
2. パッケージを作る。中にコミットの番号が入るので、コミットした後に作る。

   ```
   dotnet pack AUMapSystem.slnx -c Release -o artifacts
   ```

3. `artifacts/` の `aumap-*.nupkg` を、nuget.org に投稿する。1 度出した版は、差し替えも完全な削除もできない。

パッケージのページの説明は [NuGet.md](NuGet.md)。すべてのパッケージで同じ物を使う。
