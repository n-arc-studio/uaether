namespace Uaether.Host;

/// <summary>
/// 設定で相対パスが指定されたデータファイルを、データルート基準の絶対パスに解決する。
/// </summary>
/// <remarks>
/// Windows サービス（MSI 経由）はカレントディレクトリが <c>C:\Windows\System32</c>、AppImage は
/// 起動した任意のディレクトリになるため、カレントディレクトリ基準の解決ではデータが別場所に書かれる
/// （→ docs/RELEASE.md）。絶対パスが指定された場合はそのまま使う。
/// <para>
/// データルートの既定値は <c>{AppContext.BaseDirectory}/data</c>（開発・コンソール起動での従来動作）。
/// Windows サービス実行時は <see cref="Environment.SpecialFolder.CommonApplicationData"/> 配下に
/// 置き換わる。Program Files 配下への書込みはサービスアカウントの権限に依存するため。
/// </para>
/// </remarks>
internal static class DataPaths
{
    private static string? _dataRoot;

    /// <summary>相対パスの解決基準。起動時に一度だけ <see cref="SetDataRoot"/> で上書きする。</summary>
    internal static string DataRoot => _dataRoot ?? Path.Combine(AppContext.BaseDirectory, "data");

    /// <summary>データルートを上書きする。起動前（DI 登録前）にのみ呼び出すこと。</summary>
    internal static void SetDataRoot(string root) => _dataRoot = Path.GetFullPath(root);

    /// <summary>
    /// 設定値を絶対パスに解決する。未設定・空のときは <paramref name="fallbackRelativePath"/> を
    /// <see cref="DataRoot"/> 基準で解決する。
    /// </summary>
    public static string Resolve(string? configuredPath, string fallbackRelativePath)
    {
        var candidate = string.IsNullOrWhiteSpace(configuredPath) ? fallbackRelativePath : configuredPath!.Trim();

        return Path.IsPathRooted(candidate)
            ? candidate
            : Path.GetFullPath(Path.Combine(DataRoot, candidate));
    }
}
