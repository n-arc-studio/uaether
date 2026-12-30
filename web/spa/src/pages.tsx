import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api, AUDIT_ACTIONS, type AuditFilter, type AuditRecordDto, type DeviceDto } from './api';
import { useLoad } from './useLoad';
import { useToast } from './toast';
import { EmptyState, ErrorState, SeverityBadge, SkeletonRows } from './ui';

// B2: 選択ノード・フィルタ・タブ状態を URL クエリに反映（ディープリンク復元）。

/** ダッシュボード（診断スナップショット）。 */
export function DashboardPage() {
  const { data, loading, error, reload } = useLoad(() => api.diagnostics());

  if (loading) { return <SkeletonRows rows={3} cols={4} />; }
  if (error) { return <ErrorState error={error} onRetry={reload} />; }
  if (!data) { return <EmptyState title="診断情報がありません" />; }

  const cards: Array<[string, string | number | boolean]> = [
    ['稼働時間', formatUptime(data.uptime)],
    ['デバイス', `${data.deviceOnline} / ${data.deviceTotal}`],
    ['ノード数', data.nodeCount],
    ['リビジョン', data.revision],
    ['セッション', data.sessionCount],
    ['監視項目', data.monitoredItemCount],
    ['メモリ (MB)', Math.round(data.workingSetMb)],
    ['状態', data.isReady ? '準備完了' : '準備中'],
  ];
  return (
    <div className="cards">
      {cards.map(([label, value]) => (
        <div className="card" key={label}>
          <span className="card-label">{label}</span>
          <span className="card-value">{String(value)}</span>
        </div>
      ))}
    </div>
  );
}

/** デバイス一覧（接続 / 切断、操作結果はトースト）。 */
export function DevicesPage() {
  const { data, loading, error, reload } = useLoad(() => api.devices());
  const { push } = useToast();
  const [busy, setBusy] = useState<string>();

  if (loading) { return <SkeletonRows rows={4} cols={5} />; }
  if (error) { return <ErrorState error={error} onRetry={reload} />; }
  if (!data || data.length === 0) {
    return <EmptyState title="デバイスがありません" hint="config/devices.json にデバイスを宣言してください。" />;
  }

  const operate = async (d: DeviceDto, kind: 'connect' | 'disconnect') => {
    setBusy(d.deviceId);
    try {
      if (kind === 'connect') { await api.connectDevice(d.deviceId); } else { await api.disconnectDevice(d.deviceId); }
      push('success', `${d.displayName} を${kind === 'connect' ? '接続' : '切断'}しました。`);
      reload();
    } catch (err) {
      push('error', `${d.displayName}: ${(err as Error).message}`);
    } finally {
      setBusy(undefined);
    }
  };

  return (
    <table>
      <thead>
        <tr><th>デバイス</th><th>プロトコル</th><th>状態</th><th>ノード数</th><th></th></tr>
      </thead>
      <tbody>
        {data.map((d) => (
          <tr key={d.deviceId}>
            <td>{d.displayName}<div className="muted mono">{d.deviceId}</div></td>
            <td>{d.protocol}</td>
            <td><span className={`badge badge-device-${d.state}`}>{d.state}</span></td>
            <td>{d.nodeCount}</td>
            <td className="row-actions">
              {d.state === 'connected'
                ? <button disabled={busy === d.deviceId} onClick={() => operate(d, 'disconnect')}>切断</button>
                : <button disabled={busy === d.deviceId} onClick={() => operate(d, 'connect')}>接続</button>}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** ライブ値表（ノード選択 / 品質フィルタ / 検索を URL に保持、→ B2）。 */
export function LivePage() {
  const [params, setParams] = useSearchParams();
  const node = params.get('node') ?? '';
  const quality = params.get('quality') ?? 'all';
  const q = params.get('q') ?? '';
  const nodes = useLoad(() => api.liveNodes());
  const [values, setValues] = useState<Record<string, { value: unknown; severity: string }>>({});
  const { push } = useToast();

  const filtered = useMemo(() => {
    if (!nodes.data) { return []; }
    const needle = q.trim().toLowerCase();
    return nodes.data.nodes.filter((n) =>
      (needle === '' || n.displayName.toLowerCase().includes(needle) || n.nodeId.toLowerCase().includes(needle))
      && (quality === 'all' || (values[n.nodeId]?.severity ?? 'good') === quality));
  }, [nodes.data, q, quality, values]);

  // 表示中ノードの最新値（初回取得 + ポーリング。SignalR は Phase A の次ステップで差し替え）
  useLoad(async () => {
    const ids = filtered.slice(0, 200).map((n) => n.nodeId);
    if (ids.length === 0) { return []; }
    const fresh = await api.values(ids);
    setValues((prev) => {
      const next = { ...prev };
      for (const v of fresh) { next[v.nodeId] = { value: v.value, severity: v.severity }; }
      return next;
    });
    return fresh;
  }, [filtered.map((n) => n.nodeId).join('|')]);

  if (nodes.loading) { return <SkeletonRows rows={6} cols={4} />; }
  if (nodes.error) { return <ErrorState error={nodes.error} onRetry={nodes.reload} />; }
  if (!nodes.data) { return <EmptyState title="ノードがありません" />; }

  const setParam = (key: string, value: string) => {
    const next = new URLSearchParams(params);
    if (value === '' || value === 'all') { next.delete(key); } else { next.set(key, value); }
    setParams(next, { replace: true });
  };

  return (
    <>
      <div className="toolbar">
        <input
          placeholder="ノード検索（表示名 / NodeId）"
          value={q}
          onChange={(e) => setParam('q', e.target.value)}
          aria-label="ノード検索"
        />
        <select value={quality} onChange={(e) => setParam('quality', e.target.value)} aria-label="品質フィルタ">
          <option value="all">すべての品質</option>
          <option value="good">良</option>
          <option value="uncertain">不確実</option>
          <option value="bad">異常</option>
        </select>
        <span className="muted">{filtered.length} / {nodes.data.nodes.length} ノード（rev {nodes.data.revision}）</span>
      </div>
      {filtered.length === 0
        ? <EmptyState title="条件に一致するノードがありません" hint="検索条件や品質フィルタを見直してください。" />
        : (
          <table>
            <thead><tr><th>ノード</th><th>品質</th><th>値</th><th>単位</th></tr></thead>
            <tbody>
              {filtered.map((n) => {
                const v = values[n.nodeId];
                return (
                  <tr key={n.nodeId} className={n.nodeId === node ? 'selected' : undefined}>
                    <td
                      onClick={() => { setParam('node', n.nodeId); push('info', `${n.displayName} を選択しました。`); }}
                    >
                      {n.displayName}<div className="muted mono">{n.nodeId}</div>
                    </td>
                    <td>{v ? <SeverityBadge severity={v.severity} /> : <span className="muted">—</span>}</td>
                    <td className="mono">{v ? String(v.value) : '—'}</td>
                    <td>{n.unit ?? '—'}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
    </>
  );
}

/** 監査ログビュー（フィルタは URL に保持、CSV エクスポート付き、→ Issue #68 / AC1/AC3）。 */
export function AuditPage() {
  const [params, setParams] = useSearchParams();
  const [more, setMore] = useState<AuditRecordDto[]>([]);
  const { push } = useToast();

  const filter: AuditFilter = {
    from: params.get('from') ?? '',
    to: params.get('to') ?? '',
    actor: params.get('actor') ?? '',
    action: params.get('action') ?? '',
    target: params.get('target') ?? '',
    success: params.get('success') ?? '',
  };

  const { data, loading, error, reload } = useLoad(
    () => api.audit({ ...filter }),
    [params.toString()],
  );
  const rows = useMemo(() => {
    if (!data) { return more.length ? more : []; }
    return more.length > 0 && more[0].id < (data[0]?.id ?? 0) ? [...data, ...more] : data;
  }, [data, more]);

  const setParam = (key: string, value: string) => {
    const next = new URLSearchParams(params);
    if (value === '') { next.delete(key); } else { next.set(key, value); }
    setParams(next, { replace: true });
    setMore([]);
  };

  const exportCsv = () => {
    const header = ['日時', 'ユーザー', '操作', '対象', 'OldValue', 'NewValue', '結果', 'エラー', 'IP', 'セッション'];
    const lines = rows.map((r) => [
      r.timestamp, r.actor ?? '', r.action, r.target ?? '', r.oldValue ?? '', r.newValue ?? '',
      r.success ? '成功' : '失敗', r.statusCode ?? '', r.ipAddress ?? '', r.sessionId ?? '',
    ].map((v) => `"${String(v).replaceAll('"', '""')}"`).join(','));
    const blob = new Blob(['\uFEFF' + [header.join(','), ...lines].join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'audit-log.csv';
    a.click();
    URL.revokeObjectURL(url);
    push('success', `${rows.length} 件を CSV にエクスポートしました。`);
  };

  const loadMore = async () => {
    const oldest = rows.length ? Math.min(...rows.map((r) => r.id)) : undefined;
    const next = await api.audit({ ...filter, beforeId: oldest });
    if (next.length === 0) { push('info', 'これより古い記録はありません。'); return; }
    setMore((prev) => [...prev, ...next]);
  };

  if (loading) { return <SkeletonRows rows={8} cols={6} />; }
  if (error) { return <ErrorState error={error} onRetry={reload} />; }

  return (
    <>
      <div className="toolbar">
        <input type="datetime-local" value={filter.from ?? ''} onChange={(e) => setParam('from', e.target.value)} aria-label="開始日時" />
        <input type="datetime-local" value={filter.to ?? ''} onChange={(e) => setParam('to', e.target.value)} aria-label="終了日時" />
        <input placeholder="ユーザー" value={filter.actor ?? ''} onChange={(e) => setParam('actor', e.target.value)} aria-label="ユーザーフィルタ" />
        <select value={filter.action ?? ''} onChange={(e) => setParam('action', e.target.value)} aria-label="操作種別フィルタ">
          <option value="">すべての操作</option>
          {AUDIT_ACTIONS.map((a) => <option key={a} value={a}>{a}</option>)}
        </select>
        <input placeholder="対象（部分一致）" value={filter.target ?? ''} onChange={(e) => setParam('target', e.target.value)} aria-label="対象フィルタ" />
        <select value={filter.success ?? ''} onChange={(e) => setParam('success', e.target.value)} aria-label="結果フィルタ">
          <option value="">成功 / 失敗</option>
          <option value="true">成功</option>
          <option value="false">失敗</option>
        </select>
        <button onClick={exportCsv} disabled={rows.length === 0}>CSV エクスポート</button>
        <span className="muted">{rows.length} 件</span>
      </div>
      {rows.length === 0
        ? <EmptyState title="監査ログがありません" hint="フィルタ条件を緩めて再読み込みしてください。" />
        : (
          <table>
            <thead>
              <tr><th>日時</th><th>ユーザー</th><th>操作</th><th>対象</th><th>変更前 → 後</th><th>結果</th><th>IP / セッション</th></tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td className="mono">{new Date(r.timestamp).toLocaleString('ja-JP')}</td>
                  <td>{r.actor ?? '—'}</td>
                  <td><span className="badge">{r.action}</span></td>
                  <td className="mono">{r.target ?? '—'}</td>
                  <td className="mono">{r.oldValue || r.newValue ? `${r.oldValue ?? '—'} → ${r.newValue ?? '—'}` : '—'}</td>
                  <td>{r.success ? <span className="badge badge-good">成功</span> : <span className="badge badge-bad">失敗{r.statusCode ? ` (${r.statusCode})` : ''}</span>}</td>
                  <td className="mono muted">{r.ipAddress ?? '—'}{r.sessionId ? ` / ${r.sessionId.slice(0, 8)}` : ''}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      {rows.length > 0 && <div className="toolbar"><button onClick={() => void loadMore()}>さらに読み込む</button></div>}
    </>
  );
}

/** .NET TimeSpan 文字列（d.HH:mm:ss）を日本語表示に。 */
function formatUptime(iso: string): string {
  const m = /^(\d+)\.(\d{2}):(\d{2}):(\d{2})/.exec(iso);
  if (!m) { return iso; }
  const [, d, h, min, s] = m;
  return `${Number(d) * 24 + Number(h)} 時間 ${min} 分 ${s} 秒`;
}
