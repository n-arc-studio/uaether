using Uaether.AddressSpace;

namespace Uaether.Server;

/// <summary>ドライバ機能と変換宣言に基づいて OPC UA AccessLevel を制限する。</summary>
public static class UaetherAccessLevelMapper
{
    /// <summary>Outbound 変換と書き込み可能ドライバが揃わない場合、現在値の書き込みを無効にする。</summary>
    /// <param name="declaredAccessLevel">アドレス空間に宣言されたアクセスレベル。</param>
    /// <param name="hasOutboundPipeline">有効な Outbound パイプラインがあるか。</param>
    /// <param name="driverWritable">対象ドライバが書き込み可能か。</param>
    /// <returns>OPC UA AccessLevel のビット列。</returns>
    public static byte Map(AccessLevel declaredAccessLevel, bool hasOutboundPipeline, bool driverWritable)
    {
        var effective = declaredAccessLevel & ~AccessLevel.CurrentWrite;
        if (hasOutboundPipeline && driverWritable &&
            (declaredAccessLevel & AccessLevel.CurrentWrite) != 0)
        {
            effective |= AccessLevel.CurrentWrite;
        }

        return (byte)effective;
    }
}
