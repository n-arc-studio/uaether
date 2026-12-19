using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Uaether.Core;

namespace Uaether.Transforms;

/// <summary>
/// 宣言をコンパイル済みパイプラインへ変換する（→ DESIGN.md §4.6.6）。
/// 実行時は XML を読まずデリゲートチェーンのみを走らせる。
/// </summary>
public static class TransformPipelineCompiler
{
    /// <summary>
    /// パイプライン宣言をコンパイルする。
    /// </summary>
    /// <param name="declaration">パイプライン宣言。</param>
    /// <returns>コンパイル済みパイプライン。</returns>
    /// <exception cref="TransformCompileException">宣言が実行可能でない。</exception>
    public static CompiledTransformPipeline Compile(TransformPipelineDeclaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        var stages = new List<CompiledTransformPipeline.CompiledStage>(declaration.Stages.Count);
        var index = 0;
        foreach (var stage in declaration.Stages)
        {
            if (!stage.Enabled)
            {
                continue;
            }

            stages.Add(new CompiledTransformPipeline.CompiledStage(index, stage.Kind, CompileStage(index, stage)));
            index++;
        }

        return new CompiledTransformPipeline(declaration.Direction, stages.ToArray());
    }

    private static CompiledTransformPipeline.StageDelegate CompileStage(int index, TransformStageDeclaration stage) => stage switch
    {
        ScaleStageDeclaration s => ctx => ctx.Value = ToDouble(ctx.Value, index) * s.Factor,
        OffsetStageDeclaration s => ctx => ctx.Value = ToDouble(ctx.Value, index) + s.Value,
        LinearStageDeclaration s => ctx =>
        {
            var v = ToDouble(ctx.Value, index);
            var span = s.InHigh - s.InLow;
            if (span == 0)
            {
                throw new TransformStageException(index, StatusCode.BadInvalidArgument, "Linear: InLow と InHigh が等しい");
            }

            ctx.Value = s.OutLow + ((v - s.InLow) / span * (s.OutHigh - s.OutLow));
        },
        RoundStageDeclaration s => ctx => ctx.Value = Round(ToDouble(ctx.Value, index), (int)s.Decimals, s.Mode),
        ClampStageDeclaration s => ctx =>
        {
            var v = ToDouble(ctx.Value, index);
            var low = s.Low ?? double.NegativeInfinity;
            var high = s.High ?? double.PositiveInfinity;
            if (v < low || v > high)
            {
                switch (s.OnViolation)
                {
                    case ClampViolationMode.Clamp:
                        ctx.Value = Math.Clamp(v, low, high);
                        break;
                    case ClampViolationMode.Quality:
                        ctx.DegradeTo(StatusCode.BadOutOfRange);
                        break;
                    case ClampViolationMode.Reject:
                        throw new TransformStageException(index, StatusCode.BadOutOfRange, "Clamp: 範囲外");
                }
            }
        },
        BitUnpackStageDeclaration s => ctx =>
        {
            var v = ToDouble(ctx.Value, index);
            var bits = (ulong)Convert.ToInt64(v, CultureInfo.InvariantCulture);
            if (s.Bit is uint bit)
            {
                ctx.Value = (bits >> (int)bit) & 1UL;
            }
            else if (s.Mask is ulong mask)
            {
                ctx.Value = (bits >> (int)s.Shift) & mask;
            }
            else
            {
                throw new TransformStageException(index, StatusCode.BadInvalidArgument, "BitUnpack: Bit か Mask が必要");
            }
        },
        BcdDecodeStageDeclaration s => ctx =>
        {
            var v = (long)ToDouble(ctx.Value, index);
            var result = 0L;
            var place = 1L;
            for (var i = 0; i < s.Digits; i++)
            {
                var digit = (v >> (4 * i)) & 0xF;
                if (digit > 9)
                {
                    throw new TransformStageException(index, StatusCode.BadDataUnavailable, "BcdDecode: 不正な BCD ニブル");
                }

                result += digit * place;
                place *= 10;
            }

            ctx.Value = result;
        },
        BcdEncodeStageDeclaration s => ctx =>
        {
            var v = (long)ToDouble(ctx.Value, index);
            var result = 0L;
            for (var i = 0; i < s.Digits; i++)
            {
                var digit = v % 10;
                if (digit < 0)
                {
                    throw new TransformStageException(index, StatusCode.BadOutOfRange, "BcdEncode: 負値は符号なし BCD では扱えない");
                }

                result |= digit << (4 * i);
                v /= 10;
            }

            ctx.Value = result;
        },
        AbsStageDeclaration => ctx => ctx.Value = Math.Abs(ToDouble(ctx.Value, index)),
        NegateStageDeclaration => ctx => ctx.Value = -ToDouble(ctx.Value, index),
        SqrtStageDeclaration => ctx =>
        {
            var v = ToDouble(ctx.Value, index);
            if (v < 0)
            {
                throw new TransformStageException(index, StatusCode.BadOutOfRange, "Sqrt: 負値");
            }

            ctx.Value = Math.Sqrt(v);
        },
        LogStageDeclaration => ctx =>
        {
            var v = ToDouble(ctx.Value, index);
            if (v <= 0)
            {
                throw new TransformStageException(index, StatusCode.BadOutOfRange, "Log: 正の値が必要");
            }

            ctx.Value = Math.Log(v);
        },
        UnitConvertStageDeclaration s => ctx => ctx.Value = UnitConverter.Convert(ToDouble(ctx.Value, index), s.From, s.To, index),
        EnumMapStageDeclaration s => ctx => ctx.Value = ApplyMap(ctx.Value, s.Entries, s.Default, s.IgnoreCase, index),
        SwapStageDeclaration s => ctx => ctx.Value = SwapBytes(ToDouble(ctx.Value, index), s.Words, s.Bytes, s.Nibbles),
        TrimStageDeclaration s => ctx => ctx.Value = (GetString(ctx.Value, index) ?? string.Empty).Trim(s.Chars?.ToCharArray() ?? [' ']),
        ReplaceStageDeclaration s => ctx => ctx.Value = ApplyReplace(ctx.Value, s, index),
        RegexExtractStageDeclaration s => ctx =>
        {
            var input = GetString(ctx.Value, index) ?? string.Empty;
            try
            {
                var regex = RegexCache.Get(s.Pattern, RegexOptions.CultureInvariant);
                var match = regex.Match(input);
                if (!match.Success || s.Group < 0 || s.Group > match.Groups.Count - 1)
                {
                    switch (s.OnNoMatch)
                    {
                        case RegexNoMatchMode.Keep:
                            break;
                        case RegexNoMatchMode.Empty:
                            ctx.Value = string.Empty;
                            break;
                        case RegexNoMatchMode.Quality:
                            ctx.DegradeTo(StatusCode.BadNoData);
                            break;
                        case RegexNoMatchMode.Reject:
                            throw new TransformStageException(index, StatusCode.BadNoData, "RegexExtract: 不一致");
                    }

                    return;
                }

                ctx.Value = match.Groups[s.Group].Value;
            }
            catch (TransformStageException)
            {
                throw;
            }
            catch (Exception ex) when (ex is ArgumentException or RegexParseException)
            {
                throw new TransformStageException(index, StatusCode.BadInvalidArgument, $"RegexExtract: 不正なパターン {s.Pattern}", ex);
            }
        },
        CaseStageDeclaration s => ctx => ctx.Value = ApplyCase(GetString(ctx.Value, index) ?? string.Empty, s.Mode),
        PadStageDeclaration s => ctx => ctx.Value = ApplyPad(GetString(ctx.Value, index) ?? string.Empty, s),
        SubstringStageDeclaration s => ctx => ctx.Value = ApplySubstring(GetString(ctx.Value, index) ?? string.Empty, s, index),
        SplitStageDeclaration s => ctx => ctx.Value = ApplySplit(GetString(ctx.Value, index) ?? string.Empty, s, index),
        JoinStageDeclaration s => ctx => ctx.Value = ApplyJoin(ctx.Value, s),
        MapStageDeclaration s => ctx => ctx.Value = ApplyMap(ctx.Value, s.Entries, s.Default, s.IgnoreCase, index),
        NormalizeStageDeclaration s => ctx => ctx.Value = ApplyNormalize(GetString(ctx.Value, index) ?? string.Empty, s.Form),
        UnescapeStageDeclaration s => ctx => ctx.Value = ApplyUnescape(GetString(ctx.Value, index) ?? string.Empty, s.Format, index),
        TruncateStageDeclaration s => ctx => ctx.Value = ApplyTruncate(GetString(ctx.Value, index) ?? string.Empty, s),
        CastStageDeclaration s => ctx => ctx.Value = ApplyCast(ctx.Value, s, index),
        QualityOverrideStageDeclaration s => ctx =>
        {
            if (ConditionEvaluator.Evaluate(s.When, ctx.Value, ctx.StatusCode))
            {
                ctx.DegradeTo(ParseQuality(s.Quality));
            }
        },
        TimestampShiftStageDeclaration s => ctx => ctx.SourceTimestamp = ctx.SourceTimestamp.AddMilliseconds(s.OffsetMs),
        DeadbandStageDeclaration s => CompileStateful(index, s),
        FilterStageDeclaration s => CompileStateful(index, s),
        HoldStageDeclaration s => CompileStateful(index, s),
        AggregateStageDeclaration s => CompileStateful(index, s),
        ScriptStageDeclaration s => CompileScript(index, s),
        _ => throw new TransformCompileException(index, $"ステージ {stage.Kind} はコンパイル対象外"),
    };

    // ===== 状態を持つステージ（パイプラインインスタンスごとに状態を保持） =====

    private static CompiledTransformPipeline.StageDelegate CompileStateful(int index, DeadbandStageDeclaration s)
    {
        var last = double.NaN;
        return ctx =>
        {
            var v = ToDouble(ctx.Value, index);
            if (!double.IsNaN(last))
            {
                var threshold = s.Abs ?? (s.Percent.HasValue ? Math.Abs(last) * s.Percent.Value / 100.0 : 0.0);
                if (Math.Abs(v - last) < threshold)
                {
                    ctx.Value = last;
                    return;
                }
            }

            last = v;
        };
    }

    private static CompiledTransformPipeline.StageDelegate CompileStateful(int index, FilterStageDeclaration s)
    {
        return ctx =>
        {
            if (ConditionEvaluator.Evaluate(s.When, ctx.Value, ctx.StatusCode))
            {
                throw new TransformStageException(index, StatusCode.BadNoData, "Filter: 更新を破棄");
            }
        };
    }

    private static CompiledTransformPipeline.StageDelegate CompileStateful(int index, HoldStageDeclaration s)
    {
        var held = (object?)null;
        return ctx =>
        {
            if (ConditionEvaluator.Evaluate(s.When, ctx.Value, ctx.StatusCode))
            {
                ctx.Value = held;
                return;
            }

            held = ctx.Value;
        };
    }

    private static CompiledTransformPipeline.StageDelegate CompileStateful(int index, AggregateStageDeclaration s)
    {
        var window = new Queue<(DateTimeOffset Time, double Value)>();
        return ctx =>
        {
            var now = DateTimeOffset.UtcNow;
            var v = ToDouble(ctx.Value, index);
            window.Enqueue((now, v));
            while (window.Count > 0 && (now - window.Peek().Time).TotalMilliseconds > s.WindowMs)
            {
                window.Dequeue();
            }

            if (window.Count == 0)
            {
                throw new TransformStageException(index, StatusCode.BadNoData, "Aggregate: 窓が空");
            }

            ctx.Value = s.Function switch
            {
                AggregateFunction.Average => window.Sum(e => e.Value) / window.Count,
                AggregateFunction.Max => window.Max(e => e.Value),
                AggregateFunction.Min => window.Min(e => e.Value),
                AggregateFunction.Count => window.Count,
                AggregateFunction.StdDev => StdDev(window.Select(e => e.Value)),
                _ => throw new TransformStageException(index, StatusCode.BadInvalidArgument, "Aggregate: 未知の関数"),
            };
        };
    }

    private static double StdDev(IEnumerable<double> values)
    {
        var list = values.ToList();
        if (list.Count < 2)
        {
            return 0;
        }

        var mean = list.Average();
        return Math.Sqrt(list.Sum(v => (v - mean) * (v - mean)) / (list.Count - 1));
    }

    private static CompiledTransformPipeline.StageDelegate CompileScript(int index, ScriptStageDeclaration s)
    {
        // スクリプトエンジン（Uaether.Scripting）への依存は後続フェーズで接続する。
        // 宣言のみで実行を要求された場合は明示的に拒否し、暗黙に成功させない。
        return _ => throw new TransformStageException(index, StatusCode.BadNotSupported, "Script ステージはスクリプトエンジン未接続のため実行できない");
    }

    // ===== ヘルパー =====

    private static double ToDouble(object? value, int index)
    {
        if (value is null)
        {
            throw new TransformStageException(index, StatusCode.BadNoData, "数値変換に null は使えない");
        }

        try
        {
            return value switch
            {
                double d => d,
                float f => f,
                int i => i,
                long l => l,
                uint u => u,
                ulong ul => ul,
                short sh => sh,
                ushort ush => ush,
                byte b => b,
                sbyte sb => sb,
                decimal dec => (double)dec,
                bool bl => bl ? 1 : 0,
                string str => double.Parse(str, CultureInfo.InvariantCulture),
                _ => Convert.ToDouble(value, CultureInfo.InvariantCulture),
            };
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            throw new TransformStageException(index, StatusCode.BadTypeMismatch, $"数値へ変換できない: {value}", ex);
        }
    }

    private static string? GetString(object? value, int index)
    {
        if (value is null)
        {
            return null;
        }

        if (value is string str)
        {
            return str;
        }

        _ = index;
        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static double Round(double value, int decimals, RoundMode mode)
    {
        var mid = Math.Pow(10, decimals);
        var scaled = value * mid;
        var rounded = mode switch
        {
            RoundMode.HalfUp => Math.Round(scaled, MidpointRounding.AwayFromZero),
            RoundMode.HalfDown => RoundHalfDown(scaled),
            RoundMode.HalfToEven => Math.Round(scaled, MidpointRounding.ToEven),
            RoundMode.Truncate => Math.Truncate(scaled),
            RoundMode.Ceiling => Math.Ceiling(scaled),
            RoundMode.Floor => Math.Floor(scaled),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
        return rounded / mid;
    }

    /// <summary>0.5 を絶対値小側へ丸める（五捨六入）。</summary>
    private static double RoundHalfDown(double scaled)
    {
        var floor = Math.Floor(scaled);
        var diff = scaled - floor;
        if (scaled >= 0)
        {
            return diff > 0.5 ? floor + 1 : floor;
        }

        return diff > 0.5 ? floor : floor + 1;
    }

    private static object? ApplyMap(object? value, IReadOnlyList<MapEntry> entries, string? defaultValue, bool ignoreCase, int index)
    {
        var key = GetString(value, index) ?? string.Empty;
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var entry in entries)
        {
            if (string.Equals(entry.From, key, comparison))
            {
                return entry.To;
            }
        }

        return defaultValue ?? value;
    }

    private static string? ApplyReplace(object? value, ReplaceStageDeclaration s, int index)
    {
        var input = GetString(value, index) ?? string.Empty;
        try
        {
            if (s.Regex)
            {
                var options = s.IgnoreCase ? RegexOptions.IgnoreCase | RegexOptions.CultureInvariant : RegexOptions.CultureInvariant;
                var regex = RegexCache.Get(s.Pattern, options);
                return s.Count < 0
                    ? regex.Replace(input, s.With)
                    : regex.Replace(input, s.With, s.Count);
            }

            return input.Replace(s.Pattern, s.With, s.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexParseException)
        {
            throw new TransformStageException(index, StatusCode.BadInvalidArgument, $"Replace: 不正なパターン {s.Pattern}", ex);
        }
    }

    private static string ApplyCase(string input, CaseMode mode) => mode switch
    {
        CaseMode.Upper => input.ToUpper(CultureInfo.InvariantCulture),
        CaseMode.Lower => input.ToLower(CultureInfo.InvariantCulture),
        CaseMode.Title => ApplyTitleCase(input),
        _ => input,
    };

    private static string ApplyTitleCase(string input)
    {
        var buffer = new StringBuilder(input.Length);
        var atWordStart = true;
        foreach (var ch in input)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch))
            {
                buffer.Append(ch);
                atWordStart = true;
            }
            else if (atWordStart)
            {
                buffer.Append(char.ToUpper(ch, CultureInfo.InvariantCulture));
                atWordStart = false;
            }
            else
            {
                buffer.Append(char.ToLower(ch, CultureInfo.InvariantCulture));
            }
        }

        return buffer.ToString();
    }

    private static string ApplyPad(string input, PadStageDeclaration s)
    {
        var padChar = string.IsNullOrEmpty(s.Char) ? ' ' : s.Char[0];
        return s.Side == PadSide.Left ? input.PadLeft((int)s.Length, padChar) : input.PadRight((int)s.Length, padChar);
    }

    private static string ApplySubstring(string input, SubstringStageDeclaration s, int index)
    {
        if (s.Start < 0 || s.Start > input.Length)
        {
            throw new TransformStageException(index, StatusCode.BadOutOfRange, "Substring: Start が範囲外");
        }

        var length = s.Length < 0 ? input.Length - s.Start : Math.Min(s.Length, input.Length - s.Start);
        return input.Substring(s.Start, length);
    }

    private static object ApplySplit(string input, SplitStageDeclaration s, int index)
    {
        var parts = input.Split([s.Separator], StringSplitOptions.None);
        if (s.Index >= 0)
        {
            if (s.Index >= parts.Length)
            {
                throw new TransformStageException(index, StatusCode.BadOutOfRange, "Split: Index が範囲外");
            }

            return parts[s.Index];
        }

        return parts;
    }

    private static object? ApplyJoin(object? value, JoinStageDeclaration s)
    {
        if (value is string[] array)
        {
            return string.Join(s.Separator, array);
        }

        if (value is System.Collections.IEnumerable enumerable && value is not string)
        {
            return string.Join(s.Separator, enumerable.Cast<object?>().Select(e => Convert.ToString(e, CultureInfo.InvariantCulture)));
        }

        return value;
    }

    private static string ApplyNormalize(string input, NormalizeForm form)
    {
        if (form == NormalizeForm.FullWidthToHalf)
        {
            return FullWidthToHalf(input);
        }

        var normalizationForm = form switch
        {
            NormalizeForm.NFC => NormalizationForm.FormC,
            NormalizeForm.NFD => NormalizationForm.FormD,
            NormalizeForm.NFKC => NormalizationForm.FormKC,
            NormalizeForm.NFKD => NormalizationForm.FormKD,
            _ => NormalizationForm.FormC,
        };

        return input.Normalize(normalizationForm);
    }

    private static string FullWidthToHalf(string input)
    {
        var buffer = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            // 全角英数字・記号（U+FF01〜U+FF5E）を半角へ。
            if (ch >= '\uFF01' && ch <= '\uFF5E')
            {
                buffer.Append((char)(ch - 0xFEE0));
            }
            else if (ch == '\u3000')
            {
                buffer.Append(' ');
            }
            else
            {
                buffer.Append(ch);
            }
        }

        return buffer.ToString();
    }

    private static string? ApplyUnescape(string input, UnescapeFormat format, int index)
    {
        try
        {
            switch (format)
            {
                case UnescapeFormat.Base64:
                    return Encoding.UTF8.GetString(Convert.FromBase64String(input));
                case UnescapeFormat.Hex:
                    return HexDecode(input, index);
                default:
                    return input;
            }
        }
        catch (FormatException ex)
        {
            throw new TransformStageException(index, StatusCode.BadInvalidArgument, $"{format}: デコード失敗", ex);
        }
    }

    private static string HexDecode(string input, int index)
    {
        var hex = input.Replace(" ", string.Empty).Replace("-", string.Empty);
        if (hex.Length % 2 != 0)
        {
            throw new TransformStageException(index, StatusCode.BadInvalidArgument, "Hex: 桁数が不正");
        }

        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static string ApplyTruncate(string input, TruncateStageDeclaration s)
    {
        if (input.Length <= s.MaxLength)
        {
            return input;
        }

        var ellipsis = s.Ellipsis ?? string.Empty;
        var keep = Math.Max(0, (int)s.MaxLength - ellipsis.Length);
        return string.Concat(input.AsSpan(0, keep), ellipsis);
    }

    private static object? ApplyCast(object? value, CastStageDeclaration s, int index)
    {
        var type = s.To.ToLowerInvariant() switch
        {
            "double" => typeof(double),
            "float" => typeof(float),
            "int16" => typeof(short),
            "uint16" => typeof(ushort),
            "int32" => typeof(int),
            "uint32" => typeof(uint),
            "int64" => typeof(long),
            "uint64" => typeof(ulong),
            "byte" => typeof(byte),
            "sbyte" => typeof(sbyte),
            "bool" => typeof(bool),
            "string" => typeof(string),
            _ => throw new TransformStageException(index, StatusCode.BadInvalidArgument, $"Cast: 未知の型 {s.To}"),
        };

        if (type == typeof(string))
        {
            return GetString(value, index);
        }

        if (type == typeof(bool))
        {
            return ToDouble(value, index) != 0;
        }

        var d = ToDouble(value, index);
        var rounded = s.Rounding switch
        {
            CastRounding.HalfUp => Math.Round(d, MidpointRounding.AwayFromZero),
            CastRounding.HalfToEven => Math.Round(d, MidpointRounding.ToEven),
            CastRounding.Truncate => Math.Truncate(d),
            _ => d,
        };

        try
        {
            return Convert.ChangeType(rounded, type, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidCastException or OverflowException or FormatException)
        {
            throw new TransformStageException(index, StatusCode.BadTypeMismatch, $"Cast: {value} を {s.To} に変換できない", ex);
        }
    }

    private static StatusCode ParseQuality(string quality) =>
        StatusCode.TryParse(quality, out var code) ? code : StatusCode.BadInvalidArgument;

    private static double SwapBytes(double value, bool words, bool bytes, bool nibbles)
    {
        var raw = BitConverter.DoubleToInt64Bits(value);
        if (nibbles)
        {
            raw = SwapNibbles(raw);
        }

        if (bytes)
        {
            raw = SwapBytesInWord(raw);
        }

        if (words)
        {
            raw = SwapWords(raw);
        }

        return BitConverter.Int64BitsToDouble(raw);
    }

    private static long SwapNibbles(long v)
    {
        var result = 0L;
        for (var i = 0; i < 8; i++)
        {
            var nibble = (v >> (i * 4)) & 0xF;
            result |= nibble << ((7 - i) * 4);
        }

        return result;
    }

    private static long SwapBytesInWord(long v)
    {
        var result = 0L;
        for (var i = 0; i < 8; i++)
        {
            var b = (v >> (i * 8)) & 0xFF;
            result |= b << ((7 - i) * 8);
        }

        return result;
    }

    private static long SwapWords(long v)
    {
        var lower = v & 0xFFFFFFFFL;
        var upper = (v >> 32) & 0xFFFFFFFFL;
        return (lower << 32) | upper;
    }

    private static class RegexCache
    {
        private static readonly ReaderWriterLockSlim Gate = new();
        private static readonly Dictionary<string, Regex> Cache = new(StringComparer.Ordinal);
        private const int MaxEntries = 128;

        public static Regex Get(string pattern, RegexOptions options)
        {
            var key = pattern + "|" + (int)options;
            Gate.EnterReadLock();
            try
            {
                if (Cache.TryGetValue(key, out var cached))
                {
                    return cached;
                }
            }
            finally
            {
                Gate.ExitReadLock();
            }

            Gate.EnterWriteLock();
            try
            {
                if (Cache.TryGetValue(key, out var cached))
                {
                    return cached;
                }

                if (Cache.Count >= MaxEntries)
                {
                    Cache.Clear();
                }

                var regex = new Regex(pattern, options, TimeSpan.FromSeconds(1));
                Cache[key] = regex;
                return regex;
            }
            finally
            {
                Gate.ExitWriteLock();
            }
        }
    }
}
