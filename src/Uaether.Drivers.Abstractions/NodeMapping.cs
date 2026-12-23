using Uaether.Core;

namespace Uaether.Drivers.Abstractions;

/// <summary>
/// ノード ⇄ 設備アドレスの対応（→ DESIGN.md §6.1 / §7.4）。
/// <see cref="Address"/> はプロトコル依存の文字列のまま保持し、ドライバ側でパースする。
/// </summary>
public sealed record NodeMapping
{
    /// <summary>対象ノードの NodeId。</summary>
    public required NodeId NodeId { get; init; }

    /// <summary>デバイス ID。</summary>
    public required string DeviceId { get; init; }

    /// <summary>プロトコル依存のアドレス（例 <c>40001</c> / <c>DB100.DBW4</c> / <c>D100</c>）。</summary>
    public required string Address { get; init; }

    /// <summary>レジスタ種別（Modbus: Coil / Holding / Input / Discrete など）。</summary>
    public string? RegisterType { get; init; }

    /// <summary>設備側のデータ型（<c>Int16</c> / <c>Float32</c> など）。</summary>
    public string? DataType { get; init; }

    /// <summary>バイトオーダー（<c>BigEndian</c> / <c>LittleEndian</c> / <c>Mixed</c>、→ §4.5.4）。</summary>
    public string? ByteOrder { get; init; }

    /// <summary>
    /// ドライバ側の構造体レイアウト識別子（S7 の DB 定義、MC のデバイスブロック等、→ §4.5.4）。
    /// 構造体ノードのみ設定する。
    /// </summary>
    public string? Layout { get; init; }

    /// <summary>
    /// デコード先の uaether 構造体型名（<c>uaether:RecipeType</c> 等、→ §4.5.4）。
    /// 構造体ノードのみ設定する。
    /// </summary>
    public string? Decode { get; init; }

    /// <summary>メンバアライメント（<c>None</c> / <c>Natural</c> / <c>Packed</c>、→ §4.5.4）。</summary>
    public string? Packing { get; init; }

    /// <summary>スレーブ（ユニット）番号。</summary>
    public byte UnitId { get; init; } = 1;

    /// <summary>配列 1 要素あたりのサイズ（レジスタ数 / バイト数、→ §4.5.4）。</summary>
    public uint? ElementStride { get; init; }

    /// <summary>配列長の実体アドレス（可変長配列、→ §4.5.4）。</summary>
    public string? CountAddress { get; init; }

    /// <summary>書き込み専用アドレス（読み取りアドレスと異なる場合、→ §4.5.4）。</summary>
    public string? WriteAddress { get; init; }
}
