using Microsoft.AspNetCore.SignalR;
using Uaether.Core;

namespace Uaether.Host.Web;

/// <summary>
/// ライブ値・アドレス空間変更・デバイス状態をプッシュする SignalR Hub（→ Issue #54 / UIUX.md B1, V2）。
/// セッション Cookie で保護する方針は Issue #55（AU3）で実装するため、ここでは認証要件を持たせない。
/// </summary>
public sealed class UaetherHub : Hub
{
    /// <summary>ライブ値のプッシュ先グループ。</summary>
    public const string ValuesGroup = "uaether:values";

    /// <summary>アドレス空間変更のプッシュ先グループ。</summary>
    public const string AddressSpaceGroup = "uaether:address-space";

    /// <summary>デバイス状態のプッシュ先グループ。</summary>
    public const string DevicesGroup = "uaether:devices";

    private readonly UaetherBackend _backend;

    /// <summary>Hub を作る。</summary>
    /// <param name="backend">バックエンド。</param>
    public UaetherHub(UaetherBackend backend)
    {
        _backend = backend;
    }

    /// <summary>接続直後の状態（初期表示用の 1 往復、→ UIUX.md G3 のスケルトン埋め）。</summary>
    /// <returns>診断・デバイス・リビジョン。</returns>
    public ApiContracts.DiagnosticsDto GetInitialState() => _backend.GetDiagnostics().ToDto(_backend.IsReady);

    /// <inheritdoc />
    public override Task OnConnectedAsync() => Groups.AddToGroupAsync(Context.ConnectionId, ValuesGroup);

    /// <summary>ライブ値のプッシュを受け取る。</summary>
    /// <returns>完了タスク。</returns>
    public Task SubscribeValues() => Groups.AddToGroupAsync(Context.ConnectionId, ValuesGroup);

    /// <summary>ライブ値のプッシュを止める。</summary>
    /// <returns>完了タスク。</returns>
    public Task UnsubscribeValues() => Groups.RemoveFromGroupAsync(Context.ConnectionId, ValuesGroup);

    /// <summary>アドレス空間変更のプッシュを受け取る。</summary>
    /// <returns>完了タスク。</returns>
    public Task SubscribeAddressSpace() => Groups.AddToGroupAsync(Context.ConnectionId, AddressSpaceGroup);

    /// <summary>デバイス状態のプッシュを受け取る。</summary>
    /// <returns>完了タスク。</returns>
    public Task SubscribeDevices() => Groups.AddToGroupAsync(Context.ConnectionId, DevicesGroup);
}

/// <summary>
/// バックエンドのイベントを SignalR へ中継する（→ Issue #54）。
/// イベントは UI スレッドではなくドライバのスレッドから届くため、ここでの例外はログに留めて
/// ドライバ側のサンプリングを止めない。
/// </summary>
public sealed class BackendPushBridge : IDisposable
{
    private readonly UaetherBackend _backend;
    private readonly IHubContext<UaetherHub> _hubContext;
    private readonly ILogger<BackendPushBridge> _logger;
    private readonly IDisposable _values;
    private readonly IDisposable _addressSpace;

    private static readonly Action<ILogger, string, Exception?> LogPushFailed =
        LoggerMessage.Define<string>(LogLevel.Warning, new EventId(20, "SignalRPushFailed"),
            "SignalR プッシュに失敗しました（{Method}）。");

    /// <summary>バックエンド → SignalR の中継を作る（購読はこの ctor で開始される）。</summary>
    /// <param name="backend">バックエンド。</param>
    /// <param name="hubContext">SignalR ハブコンテキスト。</param>
    /// <param name="logger">ロガー。</param>
    public BackendPushBridge(
        UaetherBackend backend,
        IHubContext<UaetherHub> hubContext,
        ILogger<BackendPushBridge> logger)
    {
        _backend = backend;
        _hubContext = hubContext;
        _logger = logger;
        _values = backend.SubscribeValues(OnValuesChanged);
        _addressSpace = backend.SubscribeAddressSpace(OnAddressSpaceChanged);
    }

    /// <summary>ライブ値更新 → <c>ValuesChanged</c>。</summary>
    public event EventHandler<LiveValueEventArgs>? ValuesForwarded;

    private void OnValuesChanged(object? sender, LiveValueEventArgs args)
    {
        // UI 側のテスト・計測フック（→ Issue #54 の完了条件「SignalR プッシュの統合テスト」）
        ValuesForwarded?.Invoke(this, args);

        var payload = new ApiContracts.ValuesChangedEvent(
            args.Updates.Select(u => u.NodeId.ToDto(u.Value)).ToArray());

        _ = SendAsync("ValuesChanged", payload);
    }

    private void OnAddressSpaceChanged(object? sender, int revision)
    {
        var payload = new ApiContracts.AddressSpaceChangedEvent(revision);
        _ = SendAsync("AddressSpaceChanged", payload, UaetherHub.AddressSpaceGroup);

        // リロードでデバイスも作り直されるため、あわせて状態を流す（→ UIUX.md V2）
        _ = SendAsync("DevicesChanged", new ApiContracts.DevicesChangedEvent(
            _backend.GetDevices().Select(d => d.ToDto()).ToArray()), UaetherHub.DevicesGroup);
    }

    private async Task SendAsync(string method, object payload, string? group = null)
    {
        try
        {
            var target = group is null ? _hubContext.Clients.All : _hubContext.Clients.Group(group);
            await target.SendAsync(method, payload).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // プッシュ失敗でサンプリングを止めない（クライアント切断直後などに発生する）
            LogPushFailed(_logger, method, ex);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _values.Dispose();
        _addressSpace.Dispose();
    }
}
