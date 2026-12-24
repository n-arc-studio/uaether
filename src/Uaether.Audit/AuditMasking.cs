using System.Text.Json;
using System.Text.Json.Nodes;

namespace Uaether.Audit;

/// <summary>
/// 監査ログの秘匿値マスキング（→ DESIGN.md §8.4.7「秘匿値はマスキング（****）」）。
/// </summary>
public static class AuditMasking
{
    /// <summary>マスキング済みを示す値。</summary>
    public const string Masked = "****";

    private static readonly string[] SensitiveKeywords =
    [
        "password", "passwd", "secret", "token", "passphrase", "credential",
        "apikey", "api_key", "privatekey", "private_key", "accesskey", "access_key",
    ];

    /// <summary>テキストに秘匿扱いすべきキーワードが含まれるか（大文字小文字を区別しない）。</summary>
    /// <param name="text">対象テキスト。</param>
    /// <returns>秘匿対象なら true。</returns>
    public static bool IsSensitive(string? text) =>
        text is not null && SensitiveKeywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    /// <summary>値をマスキングする（null はそのまま）。</summary>
    /// <param name="value">対象値。</param>
    /// <returns><see cref="Masked"/> または null。</returns>
    public static string? Mask(string? value) => value is null ? null : Masked;

    /// <summary>
    /// JSON 文字列内の秘匿キー（password / secret / token 等）の値をマスキングする。
    /// JSON として解析できない場合はそのまま返す。
    /// </summary>
    /// <param name="json">JSON 文字列。</param>
    /// <returns>マスキング後の JSON（解析不能時は元の値）。</returns>
    public static string? MaskJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        try
        {
            if (JsonNode.Parse(json) is not JsonObject root)
            {
                return json;
            }

            MaskObject(root);
            return root.ToJsonString();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static void MaskObject(JsonObject obj)
    {
        foreach (var property in obj.ToList())
        {
            if (property.Value is JsonObject child)
            {
                MaskObject(child);
                continue;
            }

            if (property.Value is JsonArray array)
            {
                foreach (var item in array.OfType<JsonObject>())
                {
                    MaskObject(item);
                }
            }

            if (IsSensitive(property.Key))
            {
                obj[property.Key] = Masked;
            }
        }
    }
}
