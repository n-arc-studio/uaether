namespace Uaether.AddressSpace;

/// <summary>
/// UA 標準データ型名の一覧（→ UA Part 3 8.2 / §4.1「UA にない型を発明しない」）。
/// 型名の妥当性検証に使う。
/// </summary>
public static class UaDataTypeNames
{
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        // 基本型
        "Boolean", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32",
        "Int64", "UInt64", "Float", "Double", "Decimal", "String",
        "DateTime", "Guid", "NodeId", "ExpandedNodeId", "StatusCode",
        "QualifiedName", "LocalizedText", "XmlElement", "ByteString",
        "Duration", "Duration2", "UtcTime", "TwoByte", "FourByte",
        "EightByte", "Long", "Short", "Integer", "UInteger", "Number",

        // 抽象・複合
        "BaseDataType", "Structure", "Enumeration", "Variant", "DataValue",
        "DiagnosticInfo", "Argument", "StatusResult", "EnumValue",
        "Image", "Annotation",
    };

    /// <summary>
    /// UA 標準データ型名か。
    /// </summary>
    /// <param name="typeName">型名。</param>
    /// <returns>既知の UA 標準型名なら true。</returns>
    public static bool IsKnown(string typeName) => Names.Contains(typeName);
}
