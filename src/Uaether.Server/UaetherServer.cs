using Opc.Ua.Server;

namespace Uaether.Server;

/// <summary>uaether OPC UA サーバー。</summary>
/// <remarks>
/// 監査（→ Issue #3 / §8.4.7）は <see cref="UaetherNodeManager"/> が
/// <c>AuditEvents.ReportAuditUpdateMethodEvent</c> で OPC UA 標準監査イベントを発行し、
/// 同時に <c>Uaether.Audit</c> の監査ログへ記録する。
/// SDK 1.5.378 では <c>ServerConfiguration.AuditingEnabled</c> が true のとき
/// 標準監査イベントがアドレス空間へ公開される（→ <see cref="UaetherServerHost"/>）。
/// </remarks>
public sealed class UaetherServer : StandardServer
{
}
