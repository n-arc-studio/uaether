using System.Collections.Frozen;

namespace Uaether.Core;

/// <summary>
/// 既知の OPC UA ステータスコード名の台帳。
/// <see cref="StatusCode.ToString"/> と <see cref="StatusCode.TryParse(string, out StatusCode)"/> が使う。
/// 値は OPC Foundation 公開の Status Codes.csv の code 番号から算出する（→ §4.1「拡張しない」）。
/// </summary>
internal static class WellKnownNames
{
    private static readonly FrozenDictionary<string, int> ByName = Build();
    private static readonly FrozenDictionary<int, string> ByCode =
        ByName.ToFrozenDictionary(static kv => kv.Value, static kv => kv.Key);

    internal static string? Find(int rawValue) =>
        ByCode.TryGetValue(rawValue, out var name) ? name : null;

    internal static bool TryGetCode(string name, out int rawValue) =>
        ByName.TryGetValue(name, out rawValue);

    private static FrozenDictionary<string, int> Build()
    {
        var dict = new Dictionary<string, int>(StringComparer.Ordinal);

        void Add(string name, StatusCodeSeverity severity, int code) =>
            dict.Add(name, ((int)severity << 30) | (code << 16));

        dict[nameof(StatusCode.Good)] = 0;

        Add(nameof(StatusCode.BadInternalError), StatusCodeSeverity.Bad, 2);
        Add(nameof(StatusCode.BadCommunicationError), StatusCodeSeverity.Bad, 5);
        Add(nameof(StatusCode.BadDecodingError), StatusCodeSeverity.Bad, 7);
        Add(nameof(StatusCode.BadTimeout), StatusCodeSeverity.Bad, 10);
        Add(nameof(StatusCode.BadServerNotConnected), StatusCodeSeverity.Bad, 13);
        Add(nameof(StatusCode.BadTooManyOperations), StatusCodeSeverity.Bad, 16);
        Add(nameof(StatusCode.BadUserAccessDenied), StatusCodeSeverity.Bad, 31);
        Add(nameof(StatusCode.BadNoCommunication), StatusCodeSeverity.Bad, 49);
        Add(nameof(StatusCode.BadWaitingForInitialData), StatusCodeSeverity.Bad, 50);
        Add(nameof(StatusCode.BadNodeIdUnknown), StatusCodeSeverity.Bad, 52);
        Add(nameof(StatusCode.BadNotReadable), StatusCodeSeverity.Bad, 58);
        Add(nameof(StatusCode.BadNotWritable), StatusCodeSeverity.Bad, 59);
        Add(nameof(StatusCode.BadOutOfRange), StatusCodeSeverity.Bad, 60);
        Add(nameof(StatusCode.BadNotSupported), StatusCodeSeverity.Bad, 61);
        Add(nameof(StatusCode.BadNotFound), StatusCodeSeverity.Bad, 62);
        Add(nameof(StatusCode.BadNotConnected), StatusCodeSeverity.Bad, 138);
        Add(nameof(StatusCode.BadWriteNotSupported), StatusCodeSeverity.Bad, 115);
        Add(nameof(StatusCode.BadTypeMismatch), StatusCodeSeverity.Bad, 116);
        Add(nameof(StatusCode.BadNoData), StatusCodeSeverity.Bad, 155);
        Add(nameof(StatusCode.BadDataUnavailable), StatusCodeSeverity.Bad, 158);
        Add(nameof(StatusCode.BadInvalidArgument), StatusCodeSeverity.Bad, 171);
        Add(nameof(StatusCode.BadNoDataAvailable), StatusCodeSeverity.Bad, 177);

        Add(nameof(StatusCode.UncertainNoCommunicationLastUsableValue), StatusCodeSeverity.Uncertain, 143);
        Add(nameof(StatusCode.UncertainLastUsableValue), StatusCodeSeverity.Uncertain, 144);
        Add(nameof(StatusCode.UncertainSubstituteValue), StatusCodeSeverity.Uncertain, 145);
        Add(nameof(StatusCode.UncertainInitialValue), StatusCodeSeverity.Uncertain, 146);
        Add(nameof(StatusCode.UncertainSensorNotAccurate), StatusCodeSeverity.Uncertain, 147);
        Add(nameof(StatusCode.UncertainOverRange), StatusCodeSeverity.Uncertain, 242);
        Add(nameof(StatusCode.UncertainUnderRange), StatusCodeSeverity.Uncertain, 243);

        return dict.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
