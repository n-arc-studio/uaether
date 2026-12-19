using Uaether.Core;

namespace Uaether.Drivers.Abstractions;

/// <summary>
/// ドライバの基本インターフェース（→ DESIGN.md §6.1）。
/// </summary>
public interface IDriver : IAsyncDisposable
{
    /// <summary>ドライバ識別子。</summary>
    string DriverId { get; }

    /// <summary>プロトコル名。</summary>
    string ProtocolName { get; }

    /// <summary>機能宣言。</summary>
    DriverCapabilities Capabilities { get; }

    /// <summary>現在の接続状態。</summary>
    DriverConnectionState State { get; }

    /// <summary>接続する。</summary>
    /// <param name="ct">キャンセルトークン。</param>
    Task ConnectAsync(CancellationToken ct);

    /// <summary>切断する。</summary>
    /// <param name="ct">キャンセルトークン。</param>
    Task DisconnectAsync(CancellationToken ct);

    /// <summary>再接続する。</summary>
    /// <param name="ct">キャンセルトークン。</param>
    Task ReconnectAsync(CancellationToken ct);
}

/// <summary>
/// 読み取り可能なドライバ（→ DESIGN.md §6.1）。
/// </summary>
public interface IReadableDriver
{
    /// <summary>1 ノードを読む。</summary>
    /// <param name="mapping">ノードマッピング。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>値と品質。失敗時は Bad 品質の DataValue を返す（例外で制御しない）。</returns>
    Task<DataValue> ReadAsync(NodeMapping mapping, CancellationToken ct);

    /// <summary>複数ノードを読む。</summary>
    /// <param name="mappings">ノードマッピング列。</param>
    /// <param name="ct">キャンセルトークン。</param>
    Task<IReadOnlyList<DataValue>> ReadBatchAsync(
        IReadOnlyList<NodeMapping> mappings,
        CancellationToken ct);

    /// <summary>ドライバ側の自発通知を購読する。</summary>
    /// <param name="mappings">購読するマッピング列。</param>
    /// <param name="samplingInterval">サンプリング間隔。</param>
    /// <param name="callback">値変化コールバック。</param>
    /// <returns>購読解除用ハンドル。</returns>
    IDisposable Subscribe(
        IReadOnlyList<NodeMapping> mappings,
        TimeSpan samplingInterval,
        Action<DataValue> callback);
}

/// <summary>
/// 書き込み可能なドライバ（→ DESIGN.md §6.1）。
/// </summary>
public interface IWritableDriver
{
    /// <summary>1 ノードを書く。</summary>
    /// <param name="mapping">ノードマッピング。</param>
    /// <param name="value">値。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>結果ステータス。</returns>
    Task<StatusCode> WriteAsync(NodeMapping mapping, object value, CancellationToken ct);

    /// <summary>複数ノードを書く。</summary>
    /// <param name="items">マッピングと値の組。</param>
    /// <param name="ct">キャンセルトークン。</param>
    Task<IReadOnlyList<StatusCode>> WriteBatchAsync(
        IReadOnlyList<(NodeMapping Mapping, object Value)> items,
        CancellationToken ct);
}

/// <summary>
/// メソッド呼び出し可能なドライバ（→ DESIGN.md §6.1 / §8.4.11）。
/// </summary>
public interface ICallableDriver
{
    /// <summary>メソッドを呼ぶ。</summary>
    /// <param name="mapping">メソッドのマッピング。</param>
    /// <param name="args">引数。</param>
    /// <param name="ct">キャンセルトークン。</param>
    Task<DataValue> CallAsync(NodeMapping mapping, object?[] args, CancellationToken ct);
}
