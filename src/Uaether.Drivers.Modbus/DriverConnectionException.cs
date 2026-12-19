namespace Uaether.Drivers.Modbus;

/// <summary>
/// Modbus 接続確立の失敗（→ DESIGN.md §6.4 自動再接続の対象）。
/// </summary>
public class DriverConnectionException : Exception
{
    /// <summary>インスタンスを作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    /// <param name="innerException">内部例外。</param>
    public DriverConnectionException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
