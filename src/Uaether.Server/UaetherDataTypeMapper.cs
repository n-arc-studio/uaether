using Opc.Ua;
using Uaether.AddressSpace;

namespace Uaether.Server;

/// <summary>uaether データ型名を OPC UA DataType NodeId に対応付ける。</summary>
public static class UaetherDataTypeMapper
{
    /// <summary>uaether ValueRank を OPC UA ValueRank へ変換する。</summary>
    /// <param name="valueRank">uaether ValueRank。</param>
    /// <returns>OPC UA ValueRank。</returns>
    public static int MapValueRank(int valueRank) =>
        valueRank switch
        {
            -1 or -2 => ValueRanks.Any,
            0 => ValueRanks.Scalar,
            _ => valueRank,
        };

    /// <summary>データ型名を OPC UA DataType NodeId に変換する。</summary>
    /// <param name="dataType">uaether のデータ型名。</param>
    /// <param name="model">型宣言を含むアドレス空間。</param>
    /// <returns>OPC UA DataType NodeId。</returns>
    /// <remarks>
    /// カスタム Structure / Enumeration は基底型（Structure / Enumeration）へフォールバックする。
    /// サーバー公開時は <see cref="Map(string, AddressSpaceModel, ushort)"/> で実体 NodeId を使う（→ Issue #4）。
    /// </remarks>
    public static NodeId Map(string dataType, AddressSpaceModel model) =>
        Map(dataType, model, namespaceIndex: 0);

    /// <summary>
    /// データ型名を OPC UA DataType NodeId に変換する。カスタム Structure / Enumeration は
    /// <paramref name="namespaceIndex"/> の名前空間にある実体型ノード（<see cref="UaetherTypeNodeIds"/>）へ対応付ける（→ Issue #4）。
    /// </summary>
    /// <param name="dataType">uaether のデータ型名。</param>
    /// <param name="model">型宣言を含むアドレス空間。</param>
    /// <param name="namespaceIndex">カスタム型ノードのサーバー側名前空間インデックス。0 なら基底型へフォールバック。</param>
    /// <returns>OPC UA DataType NodeId。</returns>
    /// <exception cref="ArgumentException">未対応のデータ型名。</exception>
    public static NodeId Map(string dataType, AddressSpaceModel model, ushort namespaceIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataType);
        ArgumentNullException.ThrowIfNull(model);

        var standard = dataType switch
        {
            "Boolean" => DataTypeIds.Boolean,
            "SByte" => DataTypeIds.SByte,
            "Byte" => DataTypeIds.Byte,
            "Int16" => DataTypeIds.Int16,
            "Short" => DataTypeIds.Int16,
            "UInt16" => DataTypeIds.UInt16,
            "TwoByte" => DataTypeIds.UInt16,
            "Int32" => DataTypeIds.Int32,
            "FourByte" => DataTypeIds.UInt32,
            "UInt32" => DataTypeIds.UInt32,
            "Int64" => DataTypeIds.Int64,
            "Long" => DataTypeIds.Int64,
            "UInt64" => DataTypeIds.UInt64,
            "EightByte" => DataTypeIds.UInt64,
            "Float" => DataTypeIds.Float,
            "Double" => DataTypeIds.Double,
            "Decimal" => DataTypeIds.Decimal,
            "String" => DataTypeIds.String,
            "DateTime" or "UtcTime" => DataTypeIds.DateTime,
            "Guid" => DataTypeIds.Guid,
            "NodeId" => DataTypeIds.NodeId,
            "ExpandedNodeId" => DataTypeIds.ExpandedNodeId,
            "StatusCode" => DataTypeIds.StatusCode,
            "QualifiedName" => DataTypeIds.QualifiedName,
            "LocalizedText" => DataTypeIds.LocalizedText,
            "XmlElement" => DataTypeIds.XmlElement,
            "ByteString" => DataTypeIds.ByteString,
            "Duration" or "Duration2" => DataTypeIds.Duration,
            "DataValue" => DataTypeIds.DataValue,
            "DiagnosticInfo" => DataTypeIds.DiagnosticInfo,
            "Argument" => DataTypeIds.Argument,
            "StatusResult" => DataTypeIds.StatusResult,
            "EnumValue" => DataTypeIds.EnumValueType,
            "Image" => DataTypeIds.Image,
            "Annotation" => DataTypeIds.Annotation,
            "BaseDataType" or "Variant" => DataTypeIds.BaseDataType,
            "Number" => DataTypeIds.Number,
            "Integer" => DataTypeIds.Integer,
            "UInteger" => DataTypeIds.UInteger,
            "Structure" => DataTypeIds.Structure,
            "Enumeration" => DataTypeIds.Enumeration,
            _ => null,
        };

        if (standard is not null)
        {
            return standard;
        }

        if (model.FindStructureType(dataType) is not null)
        {
            return namespaceIndex == 0
                ? DataTypeIds.Structure
                : new NodeId(UaetherTypeNodeIds.TypeIdString(dataType), namespaceIndex);
        }

        if (model.FindEnumType(dataType) is not null)
        {
            return namespaceIndex == 0
                ? DataTypeIds.Enumeration
                : new NodeId(UaetherTypeNodeIds.TypeIdString(dataType), namespaceIndex);
        }

        throw new ArgumentException($"未対応の OPC UA データ型です: {dataType}", nameof(dataType));
    }
}
