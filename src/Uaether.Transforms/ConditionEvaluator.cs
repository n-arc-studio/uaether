using System.Globalization;
using Uaether.Core;

namespace Uaether.Transforms;

/// <summary>
/// 条件式評価器（→ DESIGN.md §4.6.3 <c>QualityOverride/@When</c>、<c>Filter/@When</c>、<c>Hold/@When</c>）。
/// Phase 1 では <c>value</c> と <c>quality</c> を参照する単純な比較式のみサポートする。
/// 例: <c>value == 0</c>、<c>value &gt; 100</c>、<c>quality == Good</c>、<c>quality != Bad</c>。
/// 高度な式はスクリプトステージ（→ §4.6.5）で表現する。
/// </summary>
public static class ConditionEvaluator
{
    /// <summary>
    /// 条件式を評価する。
    /// </summary>
    /// <param name="condition">条件式。</param>
    /// <param name="value">現在の値。</param>
    /// <param name="quality">現在の品質。</param>
    /// <returns>条件が真なら true。</returns>
    public static bool Evaluate(string condition, object? value, StatusCode quality)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(condition);
        var parts = SplitCondition(condition);
        if (parts is null)
        {
            return false;
        }

        var (left, op, right) = parts.Value;
        var leftValue = Resolve(left, value, quality);
        var rightValue = Resolve(right, value, quality);

        if (leftValue is null || rightValue is null)
        {
            return op == "==" ? leftValue is null && rightValue is null
                 : op == "!=" ? !(leftValue is null && rightValue is null)
                 : false;
        }

        // 数値比較
        if (TryToDouble(leftValue, out var l) && TryToDouble(rightValue, out var r))
        {
            return op switch
            {
                "==" => l.Equals(r),
                "!=" => !l.Equals(r),
                ">" => l > r,
                ">=" => l >= r,
                "<" => l < r,
                "<=" => l <= r,
                _ => false,
            };
        }

        // 文字列比較
        var ls = Convert.ToString(leftValue, CultureInfo.InvariantCulture);
        var rs = Convert.ToString(rightValue, CultureInfo.InvariantCulture);
        return op switch
        {
            "==" => string.Equals(ls, rs, StringComparison.OrdinalIgnoreCase),
            "!=" => !string.Equals(ls, rs, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static (string Left, string Op, string Right)? SplitCondition(string condition)
    {
        string[] operators = ["==", "!=", ">=", "<=", ">", "<"];
        foreach (var op in operators)
        {
            var idx = condition.IndexOf(op, StringComparison.Ordinal);
            if (idx > 0)
            {
                var left = condition[..idx].Trim();
                var right = condition[(idx + op.Length)..].Trim();
                if (left.Length > 0 && right.Length > 0)
                {
                    return (left, op, right);
                }
            }
        }

        return null;
    }

    private static object? Resolve(string token, object? value, StatusCode quality)
    {
        var lower = token.Trim().ToLowerInvariant();
        return lower switch
        {
            "value" => value,
            "quality" => quality,
            "true" => true,
            "false" => false,
            "null" => null,
            _ => token.Trim('"', '\''),
        };
    }

    private static bool TryToDouble(object? obj, out double result)
    {
        switch (obj)
        {
            case double d:
                result = d;
                return true;
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case StatusCode sc:
                result = sc.ToRawValue();
                return true;
            case string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                result = parsed;
                return true;
            default:
                result = 0;
                return false;
        }
    }
}
