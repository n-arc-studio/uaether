namespace Uaether.Security;

/// <summary>
/// 権限の型（→ DESIGN.md §9.2）。粒度は「型」で管理し、個々の権限 ID は
/// <see cref="Permission.Id"/> で表現するが、認可判定は主にこの型で行う。
/// </summary>
public enum PermissionType
{
    /// <summary>ノード値の読み取り。</summary>
    Read,

    /// <summary>ノード値の書き込み（→ §9.1 で既定無効）。</summary>
    Write,

    /// <summary>メソッド呼び出し（<c>Executable</c> / <c>UserExecutable</c> に反映）。</summary>
    Call,

    /// <summary>スクリプトの新規作成・変更・削除・適用（→ §8.4.12）。<see cref="Call"/> とは別。</summary>
    ScriptEdit,

    /// <summary>スクリプトドライバの登録・更新・削除・設定変更（→ §6.6）。<see cref="ScriptEdit"/> より高権限。</summary>
    DriverEdit,

    /// <summary>外部システム連携設定の作成・変更・削除（→ §8.5）。<see cref="Admin"/> に準ずる。</summary>
    NorthboundEdit,

    /// <summary>そのゲートウェイのアドレス空間編集（→ §5.6.3）。<see cref="Admin"/> とは別で現場技術者に付与可能。</summary>
    AddressSpaceEdit,

    /// <summary>FileNode 読み取り（→ §8.4.8）。</summary>
    FileRead,

    /// <summary>FileNode 書き込み（→ §8.4.8）。</summary>
    FileWrite,

    /// <summary>OTA 適用（→ §8.4.9）。</summary>
    Update,

    /// <summary>複数ゲートウェイの登録・更新指示・一括設定配布・死活抑制（→ §5.6.9）。単台の <see cref="Admin"/> より高権限。</summary>
    FleetAdmin,

    /// <summary>ユーザー・権限・設定の管理。全権限を含む。</summary>
    Admin,
}
