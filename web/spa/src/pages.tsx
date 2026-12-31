import { useCallback, useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  api, AUDIT_ACTIONS,
  type AddressSpaceDiffDto, type AuditFilter, type AuditRecordDto, type DeviceDto,
  type DriverMappingDto, type NodeAttributesBody, type NodeDto, type LiveValueDto, type SetDriverMappingBody,
} from './api';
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

/** デバイス一覧（接続 / 今すぐ再接続 / 切断確認モーダル、操作結果はトースト、→ Issue #61 / V1・V6・V7）。 */
export function DevicesPage() {
  const { data, loading, error, reload } = useLoad(() => api.devices());
  const { push } = useToast();
  const [busy, setBusy] = useState<string>();
  const [disconnectTarget, setDisconnectTarget] = useState<DeviceDto>();

  if (loading) { return <SkeletonRows rows={4} cols={5} />; }
  if (error) { return <ErrorState error={error} onRetry={reload} />; }
  if (!data || data.length === 0) {
    return <EmptyState title="デバイスがありません" hint="config/devices.json にデバイスを宣言してください。" />;
  }

  const operate = async (d: DeviceDto, kind: 'connect' | 'disconnect' | 'reconnect') => {
    setBusy(d.deviceId);
    try {
      if (kind === 'connect') { await api.connectDevice(d.deviceId); } else if (kind === 'reconnect') { await api.reconnectDevice(d.deviceId); } else { await api.disconnectDevice(d.deviceId); }
      push('success', `${d.displayName} を${kind === 'connect' ? '接続' : kind === 'reconnect' ? '再接続' : '切断'}しました。`
        + (kind === 'disconnect' && d.nodeCount > 0 ? ` 割当ノード ${d.nodeCount} 件の品質が Bad になりました。` : ''));
      reload();
    } catch (err) {
      push('error', `${d.displayName}: ${(err as Error).message}`);
    } finally {
      setBusy(undefined);
    }
  };

  return (
    <>
      <table>
        <thead>
          <tr><th>デバイス</th><th>プロトコル</th><th>状態</th><th>ノード数</th><th></th></tr>
        </thead>
        <tbody>
          {data.map((d) => (
            <tr key={d.deviceId}>
              <td>
                {d.displayName}{d.isVirtual && <span className="badge badge-warn" style={{ marginLeft: 8 }}>Virtual</span>}
                <div className="muted mono">{d.deviceId}</div>
              </td>
              <td>{d.protocol}</td>
              <td><span className={`badge badge-device-${d.state}`}>{d.state}</span></td>
              <td>{d.nodeCount}</td>
              <td className="row-actions">
                {d.state === 'connected'
                  ? <button className="btn-danger" disabled={busy === d.deviceId} onClick={() => setDisconnectTarget(d)}>切断</button>
                  : d.state === 'error'
                    ? <button disabled={busy === d.deviceId} onClick={() => void operate(d, 'reconnect')}>今すぐ再接続</button>
                    : <button disabled={busy === d.deviceId} onClick={() => void operate(d, 'connect')}>接続</button>}
              </td>
            </tr>
          ))}
        </tbody>
      </table>

      {disconnectTarget && (
        <div className="overlay" role="dialog" aria-modal="true" aria-label="デバイス切断の確認"
          onClick={(e) => { if (e.target === e.currentTarget) { setDisconnectTarget(undefined); } }}>
          <div className="modal">
            <div className="modal-head">⚠ デバイス切断の確認</div>
            <div className="modal-body">
              <p><b>{disconnectTarget.displayName}</b>（<span className="mono">{disconnectTarget.deviceId}</span>）を切断しますか？</p>
              <p className="badge-bad" style={{ display: 'inline-block', padding: '6px 10px', borderRadius: 6 }}>
                このデバイスに割当済みのノード <b>{disconnectTarget.nodeCount} 件</b> の読み取りが停止し、品質が <b>Bad</b> になります。
              </p>
              <p className="muted">DESIGN.md §10: 画面表示中の古い値を根拠に操作しない</p>
            </div>
            <div className="modal-foot">
              <button onClick={() => setDisconnectTarget(undefined)}>キャンセル</button>
              <button className="btn-danger" disabled={busy === disconnectTarget.deviceId}
                onClick={() => { const d = disconnectTarget; setDisconnectTarget(undefined); void operate(d, 'disconnect'); }}>切断する</button>
            </div>
          </div>
        </div>
      )}
    </>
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

/** アドレス空間エディタ（→ Issue #63 / UIUX.md §7 A4・A12・A13）。 */
export function AddressSpacePage() {
  const { push } = useToast();
  const { data, loading, error, reload } = useLoad(() => api.addressSpace());
  const [draft, setDraft] = useState<string>();
  const [diff, setDiff] = useState<AddressSpaceDiffDto>();
  const [busy, setBusy] = useState(false);
  const [applyOpen, setApplyOpen] = useState(false);
  const canUndo = data?.canUndo ?? false;
  const canRedo = data?.canRedo ?? false;

  // ── A1 / A11: ノードツリー + 属性フォーム + ライブプレビュー（→ Issue #64、DESIGN.md §5.1）──
  const [params, setParams] = useSearchParams();
  const selected = params.get('node') ?? '';
  const liveNodes = useLoad(() => api.liveNodes(), [data?.revision]); // eslint-disable-line react-hooks/exhaustive-deps
  const sel = useMemo(
    () => (liveNodes.data?.nodes ?? []).find((n) => n.nodeId === selected) ?? null,
    [liveNodes.data, selected],
  );

  const [form, setForm] = useState<NodeForm | null>(null);
  useEffect(() => {
    setForm(sel ? seedForm(sel) : null);
    // サーバー由来の属性が変わった時だけフォームを再シードする
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selected, sel?.browseName, sel?.displayName, sel?.nodeClass, sel?.dataType, sel?.accessLevel, sel?.valueRank]);

  // ── A15: ドライバ割当フォーム（→ Issue #65）──
  const devices = useLoad(() => api.devices(), []);
  const [serverMapping, setServerMapping] = useState<DriverMappingDto | null>(null);
  const [mapForm, setMapForm] = useState<MappingForm | null>(null);
  const [unlinkOpen, setUnlinkOpen] = useState(false);
  useEffect(() => {
    if (!selected) { setServerMapping(null); setMapForm(null); return; }
    let alive = true;
    api.driverMapping(selected).then((m) => {
      if (!alive) { return; }
      setServerMapping(m);
      setMapForm(seedMapping(m));
    }, () => { if (alive) { setServerMapping(null); setMapForm(null); } });
    return () => { alive = false; };
  }, [selected, data?.revision]); // eslint-disable-line react-hooks/exhaustive-deps

  const mappingDirty = serverMapping !== null && mapForm !== null && mappingDiffers(serverMapping, mapForm);

  const applyMapping = async (unlink: boolean) => {
    if (!sel || !mapForm || !data) { return; }
    setBusy(true);
    try {
      const body: SetDriverMappingBody = { expectedRevision: data.revision };
      if (unlink) {
        body.deviceId = '';
      } else if (sel.nodeClass === 'method') {
        body.deviceId = mapForm.deviceId;
        body.writeTarget = mapForm.writeTarget;
        body.writeValue = mapForm.writeValue;
      } else {
        body.deviceId = mapForm.deviceId;
        body.registerType = mapForm.registerType;
        body.address = mapForm.address;
        body.srcType = mapForm.srcType;
        body.scale = mapForm.scale;
        body.unit = mapForm.unit;
        body.rangeLow = mapForm.rangeLow;
        body.rangeHigh = mapForm.rangeHigh;
      }
      const res = await api.setDriverMapping(sel.nodeId, body);
      push('success', unlink
        ? `割当を解除しました（${sel.displayName}: rev ${res.revision}、Undo 可）。`
        : `割当を適用しました（${sel.displayName}: rev ${res.revision}、Undo 可）。`);
      setUnlinkOpen(false);
      reloadAll();
    } catch (err) {
      push('error', `割当の適用に失敗しました: ${(err as Error).message}`);
    } finally {
      setBusy(false);
    }
  };

  const tree = useMemo(() => buildTree(liveNodes.data?.nodes ?? []), [liveNodes.data]);
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set());
  const rows = useMemo(() => flattenTree(tree, collapsed), [tree, collapsed]);

  // 品質ドット + ライブプレビュー（2 秒ポーリング。LivePage と同様 SignalR へ差し替え予定）
  const varKey = useMemo(
    () => (liveNodes.data?.nodes ?? [])
      .filter((n) => n.nodeClass === 'variable').map((n) => n.nodeId).slice(0, 200).join('|'),
    [liveNodes.data],
  );
  const [quality, setQuality] = useState<Record<string, string>>({});
  const [preview, setPreview] = useState<LiveValueDto | null>(null);
  const [history, setHistory] = useState<number[]>([]);
  useEffect(() => {
    const ids = varKey.length > 0 ? varKey.split('|') : [];
    if (selected.length > 0 && !ids.includes(selected)) { ids.push(selected); }
    if (ids.length === 0) { return; }
    let alive = true;
    const tick = () => {
      api.values(ids).then((fresh) => {
        if (!alive) { return; }
        const map: Record<string, string> = {};
        for (const v of fresh) { map[v.nodeId] = v.severity; }
        setQuality(map);
        const cur = fresh.find((v) => v.nodeId === selected);
        if (cur) {
          setPreview(cur);
          const num = typeof cur.value === 'number' ? cur.value : Number(cur.value);
          if (Number.isFinite(num)) { setHistory((h) => [...h, num].slice(-60)); }
        }
      }, () => undefined);
    };
    tick();
    const timer = window.setInterval(tick, 2000);
    return () => { alive = false; window.clearInterval(timer); };
  }, [varKey, selected]);

  const selectNode = (nodeId: string) => {
    const next = new URLSearchParams(params);
    if (nodeId === selected) { next.delete('node'); } else { next.set('node', nodeId); }
    setParams(next, { replace: true });
    setHistory([]);
    setPreview(null);
  };

  const toggleCollapse = (nodeId: string) => setCollapsed((s) => {
    const next = new Set(s);
    if (next.has(nodeId)) { next.delete(nodeId); } else { next.add(nodeId); }
    return next;
  });

  const formDirty = sel !== null && form !== null && (
    form.browseName !== sel.browseName
    || form.displayName !== sel.displayName
    || form.nodeClass !== sel.nodeClass
    || form.dataType !== (sel.dataType ?? '')
    || form.valueRank !== sel.valueRank
    || joinAccess(form) !== normalizeAccess(sel.accessLevel));

  const toggleFlag = (flag: string) => setForm((f) => (f ? {
    ...f,
    access: f.access.includes(flag) ? f.access.filter((a) => a !== flag) : [...f.access, flag],
  } : f));

  const applyAttributes = async () => {
    if (!sel || !form || !data) { return; }
    setBusy(true);
    try {
      const body: NodeAttributesBody = { expectedRevision: data.revision };
      if (form.browseName !== sel.browseName) { body.browseName = form.browseName; }
      if (form.displayName !== sel.displayName) { body.displayName = form.displayName; }
      if (form.nodeClass !== sel.nodeClass) { body.nodeClass = CAP_NODE_CLASS[form.nodeClass] ?? form.nodeClass; }
      if (form.dataType !== (sel.dataType ?? '')) { body.dataType = form.dataType; }
      if (joinAccess(form) !== normalizeAccess(sel.accessLevel)) { body.accessLevel = joinAccess(form); }
      if (form.valueRank !== sel.valueRank) { body.valueRank = form.valueRank; }
      const res = await api.updateNodeAttributes(sel.nodeId, body);
      push('success', `属性を適用しました（${sel.displayName}: rev ${res.revision}、Undo 可）。`);
      reloadAll();
    } catch (err) {
      push('error', `属性の適用に失敗しました: ${(err as Error).message}`);
    } finally {
      setBusy(false);
    }
  };

  // ドラフト確定（リビジョン変更時だけエディタへ反映）
  useEffect(() => {
    if (data) { setDraft(data.xml); }
  }, [data?.revision]); // eslint-disable-line react-hooks/exhaustive-deps

  const dirty = draft !== undefined && data !== undefined && draft !== data.xml;

  // 未保存バッジ / ERROR ブロック / 差分プレビュー：入力を 400ms デバウンスしてサーバーへ
  useEffect(() => {
    if (!dirty) { setDiff(undefined); return; }
    const timer = window.setTimeout(() => {
      api.addressSpaceDiff(draft as string).then(setDiff, () => setDiff(undefined));
    }, 400);
    return () => window.clearTimeout(timer);
  }, [dirty ? (draft ?? '') : null]); // eslint-disable-line react-hooks/exhaustive-deps

  const errors = useMemo(
    () => (dirty ? diff?.diagnostics ?? [] : data?.diagnostics ?? []).filter((d) => d.severity === 'error'),
    [dirty, diff, data]);

  const reloadAll = useCallback(() => {
    reload();
    setApplyOpen(false);
  }, [reload]);

  const apply = async () => {
    setBusy(true);
    try {
      await api.importXml(draft as string);
      push('success', `適用しました（rev ${data?.revision} → ${data ? data.revision + 1 : '?'}）。`);
      reloadAll();
    } catch (err) {
      push('error', `適用に失敗しました: ${(err as Error).message}`);
    } finally {
      setBusy(false);
    }
  };

  const undoRedo = async (kind: 'undo' | 'redo') => {
    setBusy(true);
    try {
      const res = kind === 'undo' ? await api.undo() : await api.redo();
      push('success', `${kind === 'undo' ? '取り消しました' : 'やり直しました'}（rev ${res.revision}）。`);
      reloadAll();
    } catch (err) {
      push('error', (err as Error).message);
    } finally {
      setBusy(false);
    }
  };

  // A12: Ctrl+Z / Ctrl+Y（CanUndo / CanRedo と連動）。XML エディタ内の入力では
  // テキスト編集のネイティブ Undo に譲る（編集内容を壊さない）。
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!(e.ctrlKey || e.metaKey)) { return; }
      const key = e.key.toLowerCase();
      const editing = ['INPUT', 'TEXTAREA', 'SELECT'].includes(
        (document.activeElement?.tagName ?? ''));
      if (key === 'z' && !editing && canUndo) { e.preventDefault(); void undoRedo('undo'); }
      if (key === 'y' && !editing && canRedo) { e.preventDefault(); void undoRedo('redo'); }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [canUndo, canRedo]);

  if (loading) { return <SkeletonRows rows={8} cols={2} />; }
  if (error) { return <ErrorState error={error} onRetry={reload} />; }
  if (!data) { return <EmptyState title="アドレス空間を読み込めません" />; }

  return (
    <>
      <div className="toolbar">
        <button onClick={reloadAll} disabled={busy}>リセット</button>
        <button onClick={() => setApplyOpen(true)} disabled={busy || !dirty || errors.length > 0}>適用</button>
        <button onClick={() => void undoRedo('undo')} disabled={busy || !canUndo}>Undo (Ctrl+Z)</button>
        <button onClick={() => void undoRedo('redo')} disabled={busy || !canRedo}>Redo (Ctrl+Y)</button>
        <span className="muted">rev {data.revision}</span>
        {dirty && (
          <span className="badge badge-warn" role="status">
            未保存の変更 {diff ? diff.affectedNodes : '…'}
          </span>
        )}
        {errors.length > 0 && (
          <span className="badge badge-bad" role="alert">ERROR {errors.length}</span>
        )}
      </div>

      <div className="as-grid">
        <section className="as-panel">
          <div className="panel-head">ノードツリー<span className="muted">（品質ドット = ライブ品質）</span></div>
          {liveNodes.loading && <div className="tree"><SkeletonRows rows={6} cols={1} /></div>}
          {!liveNodes.loading && (
            <div className="tree" role="tree" aria-label="ノードツリー">
              {rows.map(({ n, depth, kids }) => (
                <div key={n.nodeId}
                  className={`tree-row${n.nodeId === selected ? ' sel' : ''}`}
                  style={{ paddingLeft: `${6 + depth * 16}px` }}
                  onClick={() => selectNode(n.nodeId)}
                  role="treeitem" aria-selected={n.nodeId === selected}>
                  <button className="tree-tw" aria-label={collapsed.has(n.nodeId) ? '展開' : '折りたたむ'}
                    onClick={(e) => { e.stopPropagation(); if (kids > 0) { toggleCollapse(n.nodeId); } }}>
                    {kids > 0 ? (collapsed.has(n.nodeId) ? '▸' : '▾') : ''}
                  </button>
                  {n.nodeClass === 'variable'
                    ? (
                      <span className={`dot ${quality[n.nodeId] ? `dot-${quality[n.nodeId]}` : 'dot-none'}`}
                        title={`品質: ${quality[n.nodeId] ?? '無データ'}`} aria-label={`品質: ${quality[n.nodeId] ?? '無データ'}`} />
                    )
                    : <span className="tree-ico">{n.nodeClass === 'method' ? '⚡' : '📁'}</span>}
                  <span className="tree-nm">{n.displayName}</span>
                  <span className="tree-cls">{n.nodeClass}</span>
                </div>
              ))}
            </div>
          )}
        </section>

        <section className="as-panel">
          <div className="panel-head">
            ノード詳細
            {sel && <span className="mono">— {sel.nodeId}（{sel.browseName}）</span>}
          </div>
          {!sel && <EmptyState title="ノードが選択されていません" hint="ツリーでノードを選ぶと属性を編集できます。" />}
          {sel && form && (
            <div className="panel-body">
              <div className="detail-grid">
                <div className="field"><label htmlFor="nd-bn">BrowseName</label>
                  <input id="nd-bn" value={form.browseName} onChange={(e) => setForm({ ...form, browseName: e.target.value })} /></div>
                <div className="field"><label htmlFor="nd-dn">DisplayName</label>
                  <input id="nd-dn" value={form.displayName} onChange={(e) => setForm({ ...form, displayName: e.target.value })} /></div>
                <div className="field"><label htmlFor="nd-nc">NodeClass</label>
                  <select id="nd-nc" value={form.nodeClass} onChange={(e) => setForm({ ...form, nodeClass: e.target.value })}>
                    <option value="variable">Variable</option>
                    <option value="object">Object</option>
                    <option value="method">Method</option>
                  </select></div>
                <div className="field"><label htmlFor="nd-dt">DataType</label>
                  <select id="nd-dt" value={form.dataType} onChange={(e) => setForm({ ...form, dataType: e.target.value })}>
                    <option value="">—</option>
                    {DATA_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
                    {form.dataType !== '' && !DATA_TYPES.includes(form.dataType) && <option value={form.dataType}>{form.dataType}（カスタム）</option>}
                  </select></div>
                <div className="field"><span className="field-label">AccessLevel</span>
                  <span className="checks">
                    <label><input type="checkbox" checked={form.access.includes('CurrentRead')} onChange={() => toggleFlag('CurrentRead')} /> 読取</label>
                    <label><input type="checkbox" checked={form.access.includes('CurrentWrite')} onChange={() => toggleFlag('CurrentWrite')} /> 書込</label>
                    {form.access.filter((a) => a !== 'CurrentRead' && a !== 'CurrentWrite').length > 0 && (
                      <span className="muted">{form.access.filter((a) => a !== 'CurrentRead' && a !== 'CurrentWrite').join(' ')}</span>
                    )}
                  </span></div>
                <div className="field"><label htmlFor="nd-vr">ValueRank</label>
                  <select id="nd-vr" value={String(form.valueRank)} onChange={(e) => setForm({ ...form, valueRank: Number(e.target.value) })}>
                    <option value="0">スカラー（配列でない）</option>
                    <option value="1">1 次元配列</option>
                    <option value="2">2 次元配列</option>
                  </select></div>
              </div>

              {(sel.nodeClass === 'variable' || sel.nodeClass === 'method') && mapForm && (
                <div className="group-box">
                  <h4>── ドライバ割当 ──
                    {serverMapping?.deviceId
                      ? <span className="badge badge-device-connected">割当済み</span>
                      : <span className="badge badge-warn">未割当</span>}
                  </h4>
                  <div className="detail-grid">
                    <div className="field"><label htmlFor="dm-device">Device</label>
                      <select id="dm-device" value={mapForm.deviceId} onChange={(e) => setMapForm({ ...mapForm, deviceId: e.target.value })}>
                        <option value="">（割当なし）</option>
                        {(devices.data ?? []).map((d) => <option key={d.deviceId} value={d.deviceId}>{d.deviceId}</option>)}
                      </select></div>
                    {sel.nodeClass === 'method' ? (
                      <>
                        <div className="field"><label htmlFor="dm-wt">WriteTarget</label>
                          <input id="dm-wt" value={mapForm.writeTarget} onChange={(e) => setMapForm({ ...mapForm, writeTarget: e.target.value })} /></div>
                        <div className="field"><label htmlFor="dm-wv">WriteValue</label>
                          <input id="dm-wv" value={mapForm.writeValue} onChange={(e) => setMapForm({ ...mapForm, writeValue: e.target.value })} /></div>
                      </>
                    ) : (
                      <>
                        <div className="field"><label htmlFor="dm-reg">RegType</label>
                          <select id="dm-reg" value={mapForm.registerType} onChange={(e) => setMapForm({ ...mapForm, registerType: e.target.value })}>
                            <option value="">—</option>
                            {['Holding', 'Coil', 'Input'].map((t) => <option key={t} value={t}>{t}</option>)}
                            {mapForm.registerType !== '' && !['Holding', 'Coil', 'Input'].includes(mapForm.registerType) && <option value={mapForm.registerType}>{mapForm.registerType}</option>}
                          </select></div>
                        <div className="field"><label htmlFor="dm-addr">Address</label>
                          <input id="dm-addr" value={mapForm.address} onChange={(e) => setMapForm({ ...mapForm, address: e.target.value })} /></div>
                        <div className="field"><label htmlFor="dm-src">SrcType</label>
                          <select id="dm-src" value={mapForm.srcType} onChange={(e) => setMapForm({ ...mapForm, srcType: e.target.value })}>
                            <option value="">—</option>
                            {DATA_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
                            {mapForm.srcType !== '' && !DATA_TYPES.includes(mapForm.srcType) && <option value={mapForm.srcType}>{mapForm.srcType}</option>}
                          </select></div>
                        <div className="field"><label htmlFor="dm-scale">Scale</label>
                          <input id="dm-scale" value={mapForm.scale} placeholder="1" onChange={(e) => setMapForm({ ...mapForm, scale: e.target.value })} /></div>
                        <div className="field"><label htmlFor="dm-unit">単位</label>
                          <input id="dm-unit" value={mapForm.unit} onChange={(e) => setMapForm({ ...mapForm, unit: e.target.value })} /></div>
                        <div className="field"><label htmlFor="dm-rl">レンジ下限</label>
                          <input id="dm-rl" value={mapForm.rangeLow} onChange={(e) => setMapForm({ ...mapForm, rangeLow: e.target.value })} /></div>
                        <div className="field"><label htmlFor="dm-rh">レンジ上限</label>
                          <input id="dm-rh" value={mapForm.rangeHigh} onChange={(e) => setMapForm({ ...mapForm, rangeHigh: e.target.value })} /></div>
                      </>
                    )}
                  </div>
                  <div className="group-note">割当変更は <b>rev +1（Undo 可）</b>。適用前に検証（DeviceId 存在・アドレス妥当性・型整合）を実行</div>
                  <div className="panel-foot">
                    <button className="primary" onClick={() => void applyMapping(false)}
                      disabled={busy || !mappingDirty || mapForm.deviceId === ''}>割当を更新</button>
                    <button className="btn-danger" onClick={() => setUnlinkOpen(true)}
                      disabled={busy || !serverMapping?.deviceId}>割当を解除</button>
                  </div>
                </div>
              )}

              {sel.nodeClass === 'variable' && (
                <div className="live-preview">
                  <span className="field-label">── ライブプレビュー ──</span>
                  <span className="pv-value">{preview ? String(preview.value ?? '—') : '—'}</span>
                  {sel.unit && <span className="pv-unit">{sel.unit}</span>}
                  {preview ? <SeverityBadge severity={preview.severity} /> : <span className="muted">無データ</span>}
                  <span className="muted mono">{preview ? new Date(preview.sourceTimestamp).toLocaleTimeString('ja-JP') : ''}</span>
                  <Sparkline samples={history} />
                  <span className="muted">直近 60 秒</span>
                </div>
              )}

              <div className="panel-foot">
                <button className="primary" onClick={() => void applyAttributes()}
                  disabled={busy || !formDirty}>属性を適用</button>
                <button onClick={() => setForm(seedForm(sel))} disabled={busy || !formDirty}>戻す</button>
                <span className="muted">適用は rev +1（Undo 可・DriverMapping は保持）</span>
              </div>
            </div>
          )}
        </section>
      </div>

      <textarea
        className="editor"
        rows={20}
        value={draft ?? ''}
        onChange={(e) => setDraft(e.target.value)}
        aria-label="糖衣 XML エディタ"
        spellCheck={false}
      />

      {unlinkOpen && sel && (
        <div className="overlay" role="dialog" aria-modal="true" aria-label="ドライバ割当の解除"
          onClick={(e) => { if (e.target === e.currentTarget) { setUnlinkOpen(false); } }}>
          <div className="modal">
            <div className="modal-head">ドライバ割当の解除</div>
            <div className="modal-body">
              <p><b>{sel.displayName}</b>（{sel.nodeId}）の割当 <span className="mono">{serverMapping?.deviceId}</span> を解除します。</p>
              <p className="badge-bad" style={{ display: 'inline-block', padding: '6px 10px', borderRadius: 6 }}>
                解除後、このノードの品質は <b>Bad</b> になります（{sel.nodeClass === 'method' ? 'メソッド実行（書き込み）も不可' : 'ライブ値は更新されません'}）。
              </p>
              <p className="muted">rev {data.revision} → {data.revision + 1}（Undo 可）</p>
            </div>
            <div className="modal-foot">
              <button onClick={() => setUnlinkOpen(false)}>キャンセル</button>
              <button className="btn-danger" onClick={() => void applyMapping(true)} disabled={busy}>解除</button>
            </div>
          </div>
        </div>
      )}

      {applyOpen && (
        <div className="overlay" role="dialog" aria-modal="true" aria-label="アドレス空間の適用"
          onClick={(e) => { if (e.target === e.currentTarget) { setApplyOpen(false); } }}>
          <div className="modal">
            <div className="modal-head">アドレス空間の適用</div>
            <div className="modal-body">
              {dirty
                ? <p>未保存の変更 <b>{diff?.affectedNodes ?? '…'}</b> 件を適用します（rev {data.revision} → {data.revision + 1}）。</p>
                : <p>未保存の変更はありません。</p>}
              {diff && (
                <p className="muted">
                  影響ノード: {diff.addedNodes + diff.modifiedNodes + diff.removedNodes}
                  （追加 {diff.addedNodes} / 変更 {diff.modifiedNodes} / 削除 {diff.removedNodes}）
                  ・ 変換段 {diff.stagesBefore} → {diff.stagesAfter}
                </p>
              )}
              {errors.length > 0 && (
                <div className="modal-errors">
                  <b>ERROR が存在するため適用できません。</b>
                  <ul>
                    {errors.map((d, i) => (
                      <li key={i} className="mono">{d.code}: {d.message}{d.path ? ` (${d.path})` : ''}</li>
                    ))}
                  </ul>
                </div>
              )}
              {diff?.unifiedDiff && (
                <pre className="diff">
                  <div className="muted">rev {data.revision} → {data.revision + 1}（適用前プレビュー）</div>
                  {diff.unifiedDiff.split('\n').map((line, i) => (
                    <div key={i} className={
                      line.startsWith('+') ? 'diff-add'
                        : line.startsWith('-') ? 'diff-del'
                          : line.startsWith('@@') ? 'diff-hunk' : undefined}>{line || ' '}</div>
                  ))}
                </pre>
              )}
            </div>
            <div className="modal-foot">
              <button onClick={() => setApplyOpen(false)}>閉じる</button>
              <button className="primary" onClick={() => void apply()}
                disabled={busy || !dirty || errors.length > 0}>適用</button>
            </div>
          </div>
        </div>
      )}
    </>
  );
}

// ── ノード詳細フォーム系（→ Issue #64 / UIUX.md §7 A1・A11）──

interface NodeForm { browseName: string; displayName: string; nodeClass: string; dataType: string; access: string[]; valueRank: number }

const DATA_TYPES = ['Double', 'Single', 'Int32', 'UInt32', 'Int64', 'UInt64', 'Boolean', 'String', 'DateTime', 'Guid'];

/** 糖衣 XML の NodeClass 属性は先頭大文字（SugarNormalizer.ParseNodeClass と対応）。 */
const CAP_NODE_CLASS: Record<string, string> = { variable: 'Variable', object: 'Object', method: 'Method' };

// ── ドライバ割当フォーム系（→ Issue #65 / UIUX.md §7 A15）──

interface MappingForm {
  deviceId: string; registerType: string; address: string; srcType: string;
  scale: string; offset: string; unit: string;
  writeTarget: string; writeValue: string;
  rangeLow: string; rangeHigh: string;
}

function seedMapping(m: DriverMappingDto): MappingForm {
  return {
    deviceId: m.deviceId ?? '',
    registerType: m.registerType ?? '',
    address: m.address ?? '',
    srcType: m.srcType ?? '',
    scale: m.scale === '1' ? '' : m.scale,
    offset: m.offset === '0' ? '' : m.offset,
    unit: m.unit ?? '',
    writeTarget: m.writeTarget ?? '',
    writeValue: m.writeValue ?? '',
    rangeLow: m.rangeLow ?? '',
    rangeHigh: m.rangeHigh ?? '',
  };
}

function mappingDiffers(m: DriverMappingDto, f: MappingForm): boolean {
  return f.deviceId !== (m.deviceId ?? '')
    || f.registerType !== (m.registerType ?? '')
    || f.address !== (m.address ?? '')
    || f.srcType !== (m.srcType ?? '')
    || f.scale !== (m.scale === '1' ? '' : m.scale)
    || f.offset !== (m.offset === '0' ? '' : m.offset)
    || f.unit !== (m.unit ?? '')
    || f.writeTarget !== (m.writeTarget ?? '')
    || f.writeValue !== (m.writeValue ?? '')
    || f.rangeLow !== (m.rangeLow ?? '')
    || f.rangeHigh !== (m.rangeHigh ?? '');
}

function seedForm(n: NodeDto): NodeForm {
  return {
    browseName: n.browseName,
    displayName: n.displayName,
    nodeClass: n.nodeClass,
    dataType: n.dataType ?? '',
    access: n.accessLevel.split(/[|,]/).map((s) => s.trim()).filter((s) => s.length > 0),
    valueRank: n.valueRank ?? 0,
  };
}

/** フォームの AccessLevel を糖衣 XML 表記（| 区切り・ソート済み）に。 */
function joinAccess(f: NodeForm): string { return [...f.access].sort().join('|'); }

function normalizeAccess(raw: string): string {
  return raw.split(/[|,]/).map((s) => s.trim()).filter((s) => s.length > 0).sort().join('|');
}

interface NodeTree { roots: NodeDto[]; kids: Map<string, NodeDto[]> }

/** 親 NodeId からツリーを組み立てる（親不在ノードはルートにぶら下げる）。 */
function buildTree(list: NodeDto[]): NodeTree {
  const ids = new Set(list.map((n) => n.nodeId));
  const kids = new Map<string, NodeDto[]>();
  const roots: NodeDto[] = [];
  for (const n of list) {
    const p = n.parentNodeId && ids.has(n.parentNodeId) ? n.parentNodeId : '';
    if (p === '') {
      roots.push(n);
    } else {
      const bucket = kids.get(p);
      if (bucket) { bucket.push(n); } else { kids.set(p, [n]); }
    }
  }
  return { roots, kids };
}

/** 折りたたみ状態を反映した表示順（深さ付き）に平坦化。 */
function flattenTree(tree: NodeTree, collapsed: Set<string>) {
  const out: Array<{ n: NodeDto; depth: number; kids: number }> = [];
  const walk = (list: NodeDto[], depth: number) => {
    for (const n of list) {
      const child = tree.kids.get(n.nodeId) ?? [];
      out.push({ n, depth, kids: child.length });
      if (!collapsed.has(n.nodeId)) { walk(child, depth + 1); }
    }
  };
  walk(tree.roots, 0);
  return out;
}

/** ライブプレビューのスパークライン（直近 60 秒、→ DESIGN.md §5.1）。 */
function Sparkline({ samples }: { samples: number[] }) {
  if (samples.length < 2) { return <svg width={160} height={30} aria-label="トレンド（直近 60 秒）" />; }
  const min = Math.min(...samples);
  const max = Math.max(...samples);
  const span = max - min || 1;
  const step = 160 / (samples.length - 1);
  const pts = samples.map((v, i) => `${(i * step).toFixed(1)},${(28 - ((v - min) / span) * 26).toFixed(1)}`).join(' ');
  return (
    <svg width={160} height={30} aria-label="トレンド（直近 60 秒）">
      <polyline fill="none" stroke="var(--accent)" strokeWidth={1.5} points={pts} />
    </svg>
  );
}

/** .NET TimeSpan 文字列（d.HH:mm:ss）を日本語表示に。 */
function formatUptime(iso: string): string {
  const m = /^(\d+)\.(\d{2}):(\d{2}):(\d{2})/.exec(iso);
  if (!m) { return iso; }
  const [, d, h, min, s] = m;
  return `${Number(d) * 24 + Number(h)} 時間 ${min} 分 ${s} 秒`;
}
