using System.Net;
using System.Net.Sockets;
using NModbus;
using NModbus.Data;

namespace Uaether.IntegrationTests;

/// <summary>
/// NModbus TCP スレーブ（→ tests/Uaether.Drivers.Tests のパターンを移植、D7 / Issue #47）。
/// ドライバはスレーブではなく<b>ループバック TCP プロキシ</b>へ接続する。
///
/// 切断は「リッスンの停止」では行わない。Linux では accept 済みのコネクションがリッスンの
/// 停止に残ってスレーブが返答を続け、ドライバー側の読み取り失敗が発生しない
/// （→ ubuntu ランナーで <c>DeviceDisconnect_MonitoredItemReceivesBadQuality</c> が flaky に）。
/// プロキシが保持する両端ソケットを SO_LINGER=0 で閉じて RST を送るため、Windows / Linux で
/// 同じタイミング読み取り失敗 → Bad 品質になる。
/// </summary>
internal sealed class ModbusSlaveFixture : IAsyncLifetime, IDisposable
{
    private const byte UnitId = 1;
    private readonly TcpListener _slaveListener;
    private readonly TcpListener _proxyListener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Socket> _relaySockets = [];
    private readonly object _relayGate = new();
    private IModbusSlaveNetwork? _network;
    private int _relayPort;

    /// <summary>スレーブのデータストア（レジスタ値の読み書きに使う）。</summary>
    internal DefaultSlaveDataStore Store { get; } = new();

    /// <summary>ドライバが接続する待ち受けポート（プロキシの手前側）。</summary>
    internal int Port => _relayPort;

    /// <summary>スレーブ自身のポート（プロキシの向こう側。テストからは通常触らない）。</summary>
    internal int SlavePort { get; private set; }

    internal ModbusSlaveFixture()
    {
        _slaveListener = new TcpListener(IPAddress.Loopback, 0);
        _proxyListener = new TcpListener(IPAddress.Loopback, 0);
    }

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _slaveListener.Start();
        SlavePort = ((IPEndPoint)_slaveListener.LocalEndpoint).Port;
        var factory = new ModbusFactory();
        _network = factory.CreateSlaveNetwork(_slaveListener);
        _network.AddSlave(factory.CreateSlave(UnitId, Store));
        // ListenAsync は停止するまで完了しないため待機しない
        _ = _network.ListenAsync(_cts.Token);

        _proxyListener.Start();
        _relayPort = ((IPEndPoint)_proxyListener.LocalEndpoint).Port;
        _ = AcceptRelayAsync();

        await Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        await StopAsync();
        _slaveListener.Stop();
        await Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => _cts.Dispose();

    /// <summary>スレーブを停止する（デバイス切断シナリオ用、→ Issue #52）。</summary>
    internal async Task StopAsync()
    {
        _cts.Cancel();
        _network?.Dispose();

        Socket[] relayed;
        lock (_relayGate)
        {
            relayed = _relaySockets.ToArray();
            _relaySockets.Clear();
        }

        foreach (var socket in relayed)
        {
            // SO_LINGER=0 で閉じると FIN ではなく RST が出る。中継の両端（ドライバ側と
            // スレーブ側）で同じ操作を行うので、プラットフォーム差異なく即座に読み取り失敗になる。
            ResetAndClose(socket);
        }

        _proxyListener.Stop();
    }

    /// <summary>ドライバ側の接続を受け付け、スレーブと双方向に中継する。</summary>
    private async Task AcceptRelayAsync()
    {
        var slaveEndPoint = new IPEndPoint(IPAddress.Loopback, SlavePort);
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _proxyListener.AcceptSocketAsync(_cts.Token).ConfigureAwait(false);
                var upstream = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await upstream.ConnectAsync(slaveEndPoint, _cts.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                {
                    client.Dispose();
                    upstream.Dispose();
                    return;
                }

                lock (_relayGate)
                {
                    _relaySockets.Add(client);
                    _relaySockets.Add(upstream);
                }

                // 双方向。片方が失敗したら StopAsync（または PumpAsync 内）で両端を閉じる
                _ = PumpAsync(client, upstream);
                _ = PumpAsync(upstream, client);
            }
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 停止時（AcceptSocketAsync が投げた側）はここ。中継中の接続は StopAsync で閉じる
        }
    }

    /// <summary>1 方向の中継。終了したら両端を閉じる（切断伝搬）。</summary>
    private static async Task PumpAsync(Socket source, Socket target)
    {
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                var read = await source.ReceiveAsync(buffer, SocketFlags.None).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                await target.SendAsync(buffer.AsMemory(0, read), SocketFlags.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException)
        {
            // 中継のどちらかが切れた。対端にも閉じる合図を送るため両端を落とす
        }

        ResetAndClose(source);
        ResetAndClose(target);
    }

    /// <summary>
    /// SO_LINGER=0 で RST を送りながらソケットを閉じる。中継のどちらかが先に閉じていて
    /// ObjectDisposedException になることがあるため握りつぶす。
    /// </summary>
    private static void ResetAndClose(Socket socket)
    {
        try
        {
            socket.LingerState = new LingerOption(true, 0);
            socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // 対端・自端すでにクローズ済み。Dispose まで進める
        }

        try
        {
            socket.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 二重 Dispose は無視
        }
    }

    /// <summary>保持レジスタ（1 始まり伝統記法）に値を書く。</summary>
    internal void SetHoldingRegister(ushort addressOneBased, ushort value) =>
        Store.HoldingRegisters.WritePoints((ushort)(addressOneBased - 1), [value]);

    /// <summary>保持レジスタ（1 始まり伝統記法）を読む。</summary>
    internal ushort GetHoldingRegister(ushort addressOneBased) =>
        Store.HoldingRegisters.ReadPoints((ushort)(addressOneBased - 1), 1)[0];
}
