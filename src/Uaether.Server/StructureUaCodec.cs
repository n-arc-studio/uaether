using System.Globalization;
using Opc.Ua;
using Uaether.AddressSpace;
using Uaether.Core;

namespace Uaether.Server;

/// <summary>
/// <see cref="StructureValue"/> ⇄ OPC UA バイナリエンコーディング（ExtensionObject Body）変換（→ Issue #4）。
/// フィールドは宣言順に UA 標準バイナリ形式（配列は Int32 個数 + 要素列）で往復する。
/// ドライバ側のデバイスレイアウト（<see cref="StructureValueCodec"/>）とは独立で、
/// ExtensionObject の TypeId は型ノードの既定バイナリエンコーディング NodeId を指す。
/// </summary>
public static class StructureUaCodec
{
    /// <summary>構造体値を ExtensionObject（Binary）へ変換する。</summary>
    /// <param name="model">型宣言を含むアドレス空間。</param>
    /// <param name="typeName">構造体型名。</param>
    /// <param name="value">構造体値。</param>
    /// <param name="context">メッセージコンテキスト。</param>
    /// <param name="namespaceIndex">型ノードのサーバー側名前空間インデックス。</param>
    /// <returns>Binary Body を持つ ExtensionObject。</returns>
    public static ExtensionObject ToExtensionObject(
        AddressSpaceModel model,
        string typeName,
        StructureValue value,
        IServiceMessageContext context,
        ushort namespaceIndex)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(context);

        var encoder = new BinaryEncoder(context);
        WriteStructureFields(encoder, model, typeName, value, namespaceIndex, context);
        var body = encoder.CloseAndReturnBuffer();
        var encodingId = new ExpandedNodeId(
            UaetherTypeNodeIds.EncodingIdString(typeName, UaetherTypeNodeIds.DefaultBinaryBrowseName),
            namespaceIndex);
        // Encoding が読み取り専用なので ctor で Binary Body を設定する（→ SDK 1.5.378.210）
        return new ExtensionObject(encodingId, body);
    }

    /// <summary>ExtensionObject の Binary Body を構造体値へ変換する。</summary>
    /// <param name="model">型宣言を含むアドレス空間。</param>
    /// <param name="typeName">構造体型名。</param>
    /// <param name="body">Binary Body バイト列。</param>
    /// <param name="context">メッセージコンテキスト。</param>
    /// <returns>デコードされた構造体値。</returns>
    public static StructureValue Decode(
        AddressSpaceModel model,
        string typeName,
        byte[] body,
        IServiceMessageContext context)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(context);

        var decoder = new BinaryDecoder(body, context);
        return ReadStructureFields(decoder, model, typeName, context);
    }

    private static void WriteStructureFields(
        BinaryEncoder encoder,
        AddressSpaceModel model,
        string typeName,
        StructureValue value,
        ushort namespaceIndex,
        IServiceMessageContext context)
    {
        var structure = RequireStructure(model, typeName);
        foreach (var field in structure.Fields)
        {
            WriteField(encoder, model, field, value[field.Name], namespaceIndex, context);
        }
    }

    private static void WriteField(
        BinaryEncoder encoder,
        AddressSpaceModel model,
        StructureFieldDeclaration field,
        object? value,
        ushort namespaceIndex,
        IServiceMessageContext context)
    {
        if (value is IList<object?> list)
        {
            encoder.WriteInt32(null, list.Count);
            foreach (var element in list)
            {
                WriteScalar(encoder, model, field.DataType, element, namespaceIndex, context);
            }

            return;
        }

        if (field.ValueRank != 0)
        {
            // 配列宣言で配列でない値は「要素 1 個」として扱う
            encoder.WriteInt32(null, 1);
            WriteScalar(encoder, model, field.DataType, value, namespaceIndex, context);
            return;
        }

        WriteScalar(encoder, model, field.DataType, value, namespaceIndex, context);
    }

    private static void WriteScalar(
        BinaryEncoder encoder,
        AddressSpaceModel model,
        string dataType,
        object? value,
        ushort namespaceIndex,
        IServiceMessageContext context)
    {
        var type = StripNamespace(dataType);
        switch (type)
        {
            case "Boolean":
                encoder.WriteBoolean(null, value is not null && Convert.ToBoolean(value, CultureInfo.InvariantCulture));
                break;
            case "SByte":
                encoder.WriteSByte(null, value is null ? (sbyte)0 : Convert.ToSByte(value, CultureInfo.InvariantCulture));
                break;
            case "Byte":
                encoder.WriteByte(null, value is null ? (byte)0 : Convert.ToByte(value, CultureInfo.InvariantCulture));
                break;
            case "Int16" or "Short":
                encoder.WriteInt16(null, value is null ? (short)0 : Convert.ToInt16(value, CultureInfo.InvariantCulture));
                break;
            case "UInt16" or "TwoByte":
                encoder.WriteUInt16(null, value is null ? (ushort)0 : Convert.ToUInt16(value, CultureInfo.InvariantCulture));
                break;
            case "Int32":
                encoder.WriteInt32(null, value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture));
                break;
            case "UInt32" or "FourByte":
                encoder.WriteUInt32(null, value is null ? 0u : Convert.ToUInt32(value, CultureInfo.InvariantCulture));
                break;
            case "Int64" or "Long":
                encoder.WriteInt64(null, value is null ? 0L : Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case "UInt64" or "EightByte":
                encoder.WriteUInt64(null, value is null ? 0UL : Convert.ToUInt64(value, CultureInfo.InvariantCulture));
                break;
            case "Float":
                encoder.WriteFloat(null, value is null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture));
                break;
            case "Double":
                encoder.WriteDouble(null, value is null ? 0d : Convert.ToDouble(value, CultureInfo.InvariantCulture));
                break;
            case "String":
                encoder.WriteString(null, value as string ?? value?.ToString());
                break;
            case "DateTime" or "UtcTime":
                encoder.WriteDateTime(null, value is null ? DateTime.MinValue : Convert.ToDateTime(value, CultureInfo.InvariantCulture));
                break;
            case "Guid":
                encoder.WriteGuid(null, value is null ? Guid.Empty : Guid.Parse(value.ToString()!));
                break;
            case "ByteString":
                encoder.WriteByteString(null, value as byte[] ?? []);
                break;
            default:
                if (model.FindStructureType(type) is not null)
                {
                    var nested = value as StructureValue
                        ?? throw new ArgumentException($"フィールドの構造体値が不正です: {type}", nameof(value));
                    encoder.WriteExtensionObject(null, ToExtensionObject(model, type, nested, context, namespaceIndex));
                    break;
                }

                if (model.FindEnumType(type) is not null)
                {
                    encoder.WriteInt32(null, value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture));
                    break;
                }

                throw new ArgumentException($"UA バイナリエンコーディング未対応のフィールド型です: {dataType}", nameof(dataType));
        }
    }

    private static StructureValue ReadStructureFields(
        BinaryDecoder decoder,
        AddressSpaceModel model,
        string typeName,
        IServiceMessageContext context)
    {
        var structure = RequireStructure(model, typeName);
        var value = new StructureValue([.. structure.Fields.Select(f => f.Name)]);
        foreach (var field in structure.Fields)
        {
            value[field.Name] = ReadField(decoder, model, field, context);
        }

        return value;
    }

    private static object? ReadField(
        BinaryDecoder decoder,
        AddressSpaceModel model,
        StructureFieldDeclaration field,
        IServiceMessageContext context)
    {
        if (field.ValueRank != 0)
        {
            var count = decoder.ReadInt32(null);
            if (count < 0)
            {
                return null;
            }

            var elements = new object?[count];
            for (var i = 0; i < count; i++)
            {
                elements[i] = ReadScalar(decoder, model, field.DataType, context);
            }

            return elements;
        }

        return ReadScalar(decoder, model, field.DataType, context);
    }

    private static object? ReadScalar(
        BinaryDecoder decoder,
        AddressSpaceModel model,
        string dataType,
        IServiceMessageContext context)
    {
        var type = StripNamespace(dataType);
        switch (type)
        {
            case "Boolean":
                return decoder.ReadBoolean(null);
            case "SByte":
                return decoder.ReadSByte(null);
            case "Byte":
                return decoder.ReadByte(null);
            case "Int16" or "Short":
                return decoder.ReadInt16(null);
            case "UInt16" or "TwoByte":
                return decoder.ReadUInt16(null);
            case "Int32":
                return decoder.ReadInt32(null);
            case "UInt32" or "FourByte":
                return decoder.ReadUInt32(null);
            case "Int64" or "Long":
                return decoder.ReadInt64(null);
            case "UInt64" or "EightByte":
                return decoder.ReadUInt64(null);
            case "Float":
                return decoder.ReadFloat(null);
            case "Double":
                return decoder.ReadDouble(null);
            case "String":
                return decoder.ReadString(null);
            case "DateTime" or "UtcTime":
                return decoder.ReadDateTime(null);
            case "Guid":
                return decoder.ReadGuid(null);
            case "ByteString":
                return decoder.ReadByteString(null);
            default:
                if (model.FindStructureType(type) is not null)
                {
                    var extension = decoder.ReadExtensionObject(null);
                    var body = extension.Body as byte[]
                        ?? throw new ArgumentException($"入れ子構造体 {type} の Body が Binary でありません", nameof(dataType));
                    return Decode(model, type, body, context);
                }

                if (model.FindEnumType(type) is not null)
                {
                    return decoder.ReadInt32(null);
                }

                throw new ArgumentException($"UA バイナリデコーディング未対応のフィールド型です: {dataType}", nameof(dataType));
        }
    }

    private static StructureTypeDeclaration RequireStructure(AddressSpaceModel model, string typeName) =>
        model.FindStructureType(typeName)
            ?? throw new ArgumentException($"構造体型が宣言されていません: {typeName}", nameof(typeName));

    private static string StripNamespace(string typeName)
    {
        var colon = typeName.LastIndexOf(':');
        return colon >= 0 ? typeName[(colon + 1)..] : typeName;
    }
}
