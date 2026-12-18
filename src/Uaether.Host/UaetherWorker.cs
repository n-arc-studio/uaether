namespace Uaether.Host;

/// <summary>
/// uaether バックエンドのホストサービス（Phase 1 で実装）。
/// ドライバ起動、アドレス空間構築、gRPC / Web / 診断エンドポイントをここで開始する。
/// </summary>
public sealed class UaetherWorker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.CompletedTask;
}
