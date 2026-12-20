using Uaether.Core;

namespace Uaether.AddressSpace;

/// <summary>
/// ドライバ割当宣言（→ DESIGN.md §4.1.1 / uaether-sugar.xsd <c>DriverMappingType</c>）。
/// Scale / Offset は糖衣で、正規化時にパイプライン先頭の Scale/Offset ステージへ変換される（→ §4.6.8）。
/// </summary>
public sealed record DriverMappingDeclaration
{
    /// <summary>デバイス ID。</summary>
    public required string DeviceId { get; init; }

    /// <summary>レジスタ種別（Modbus: Coil / Holding など）。</summary>
    public string? RegisterType { get; init; }

    /// <summary>アドレス。</summary>
    public string? Address { get; init; }

    /// <summary>設備側のデータ型。</summary>
    public string? DataType { get; init; }

    /// <summary>スケール（糖衣、→ §4.6.8）。</summary>
    public double Scale { get; init; } = 1.0;

    /// <summary>オフセット（糖衣、→ §4.6.8）。</summary>
    public double Offset { get; init; }

    /// <summary>単位。</summary>
    public string? Unit { get; init; }

    /// <summary>デッドバンド。</summary>
    public double? Deadband { get; init; }

    /// <summary>レイアウト。</summary>
    public string? Layout { get; init; }

    /// <summary>デコード式。</summary>
    public string? Decode { get; init; }

    /// <summary>バイトオーダー。</summary>
    public string? ByteOrder { get; init; }

    /// <summary>パッキング。</summary>
    public string? Packing { get; init; }

    /// <summary>要素ストライド。</summary>
    public uint? ElementStride { get; init; }

    /// <summary>個数アドレス。</summary>
    public string? CountAddress { get; init; }

    /// <summary>書き込み先。</summary>
    public string? WriteTarget { get; init; }

    /// <summary>書き込み値。</summary>
    public string? WriteValue { get; init; }

    /// <summary>Scale/Offset 糖衣が実質的な変換を含むか（1.0 / 0.0 以外）。</summary>
    public bool HasScaleOrOffset => Scale != 1.0 || Offset != 0.0;
}

/// <summary>単位宣言（→ uaether-sugar.xsd <c>EngineeringUnitsType</c>）。</summary>
/// <param name="Symbol">単位シンボル。</param>
/// <param name="NamespaceIndex">単位辞書の名前空間インデックス。</param>
/// <param name="UnitId">単位 ID。</param>
public sealed record EngineeringUnitsDeclaration(string Symbol, uint NamespaceIndex = 0, int? UnitId = null);

/// <summary>範囲宣言（→ uaether-sugar.xsd <c>RangeType</c>）。</summary>
/// <param name="Low">下限。</param>
/// <param name="High">上限。</param>
public sealed record RangeDeclaration(double Low, double High);

/// <summary>アラーム限界宣言（→ uaether-sugar.xsd <c>AlarmLimitsType</c>）。</summary>
public sealed record AlarmLimitsDeclaration(double? Low = null, double? High = null, double? CriticalLow = null, double? CriticalHigh = null);

/// <summary>状態機械宣言（→ uaether-sugar.xsd <c>StateMachineType</c>）。</summary>
/// <param name="States">状態列。</param>
public sealed record StateMachineDeclaration(IReadOnlyList<StateMachineState> States);

/// <summary>状態機械の 1 状態。</summary>
/// <param name="Id">状態 ID。</param>
/// <param name="Name">状態名。</param>
/// <param name="Transition">遷移名。</param>
public sealed record StateMachineState(uint Id, string Name, string? Transition = null);

/// <summary>3D シーンオブジェクト宣言（→ uaether-sugar.xsd <c>SceneObjectType</c>）。</summary>
public sealed record SceneObjectDeclaration(
    string Model,
    string? NodeName = null,
    string Position = "0,0,0",
    string Rotation = "0,0,0",
    string Scale = "1,1,1");

/// <summary>状態マッピング宣言（→ uaether-sugar.xsd <c>StateMappingType</c>）。</summary>
/// <param name="Variable">参照する Variable の NodeId。</param>
/// <param name="States">状態エントリ列。</param>
public sealed record StateMappingDeclaration(NodeId Variable, IReadOnlyList<StateMappingEntry> States);

/// <summary>状態マッピングの 1 エントリ。</summary>
public sealed record StateMappingEntry(
    string Value,
    string? Label = null,
    string? Color = null,
    string? Animation = null);

/// <summary>操作ポリシー宣言（→ uaether-sugar.xsd <c>OperationType</c>）。</summary>
public sealed record OperationDeclaration(
    bool RequiresConfirmation = false,
    string? Permission = null,
    bool RequiresSecondApproval = false);

/// <summary>
/// メソッド引数宣言（→ DESIGN.md §8.4.11.1 / uaether-sugar.xsd <c>ArgumentsType</c>）。
/// </summary>
/// <param name="Name">引数名。</param>
/// <param name="DataType">データ型名。</param>
/// <param name="Direction">Input / Output。</param>
/// <param name="ValueRank">ValueRank。</param>
/// <param name="Description">説明。</param>
public sealed record ArgumentDeclaration(
    string Name,
    string DataType,
    ArgumentDirection Direction,
    int ValueRank = 0,
    string? Description = null);

/// <summary>メソッド引数の方向（→ §8.4.11.1）。</summary>
public enum ArgumentDirection
{
    /// <summary>入力。</summary>
    Input,

    /// <summary>出力。</summary>
    Output,
}

/// <summary>外部配信宣言（→ DESIGN.md §8.5.4 / uaether-sugar.xsd <c>PublishType</c>）。</summary>
public sealed record PublishDeclaration
{
    /// <summary>コネクタ ID。</summary>
    public required string Connector { get; init; }

    /// <summary>トピック。</summary>
    public string? Topic { get; init; }

    /// <summary>フォーマット。</summary>
    public string Format { get; init; } = "Json";

    /// <summary>配信内容。</summary>
    public string Content { get; init; } = "ValueQuality";

    /// <summary>トリガ。</summary>
    public string Trigger { get; init; } = "OnChange";

    /// <summary>周期（ms）。</summary>
    public uint? IntervalMs { get; init; }

    /// <summary>バッチ配信するか。</summary>
    public bool Batch { get; init; }

    /// <summary>バッチ最大個数。</summary>
    public uint BatchMaxCount { get; init; } = 100;

    /// <summary>バッチ最大時間（ms）。</summary>
    public uint BatchMaxMs { get; init; } = 1000;

    /// <summary>有効化フラグ。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>ペイロードフィールド宣言（未宣言時は Content の既定形）。</summary>
    public IReadOnlyList<PublishFieldDeclaration> Fields { get; init; } = [];
}

/// <summary>配信ペイロードの 1 フィールド（→ uaether-sugar.xsd <c>PublishFieldType</c>）。</summary>
public sealed record PublishFieldDeclaration(
    string Source,
    string? Name = null,
    string? Value = null,
    string? Format = null);
