// REST/JSON API クライアント（→ Issue #54 の /api/v1）。認証 Cookie は同一オリジンで自動送信。

export interface DiagnosticDto { severity: string; code: string; message: string; path?: string | null }
export interface ApiErrorBody { code: string; messageKey: string; message: string; diagnostics: DiagnosticDto[] }
export interface DiagnosticsDto {
  startTime: string; uptime: string; workingSetMb: number; deviceTotal: number; deviceOnline: number;
  nodeCount: number; revision: number; uaServerRunning: boolean; sessionCount: number;
  monitoredItemCount: number; isReady: boolean;
}
export interface DeviceDto { deviceId: string; protocol: string; displayName: string; state: string; nodeCount: number; isVirtual: boolean }
export interface NodeDto {
  nodeId: string; browseName: string; displayName: string; nodeClass: string; parentNodeId?: string | null;
  dataType?: string | null; accessLevel: string; valueRank: number; deviceId?: string | null; unit?: string | null;
}
export interface LiveNodesDto { revision: number; nodes: NodeDto[] }
export interface LiveValueDto {
  nodeId: string; value: unknown; statusCode: number; severity: string;
  sourceTimestamp: string; serverTimestamp: string;
}
export interface AuthStatusDto { authRequired: boolean; needsSetup: boolean }
export interface CurrentUserDto { userId: string; displayName: string; permissions: string[] }

/** API 失敗（Problem 詳細を保持、→ §5.3.1）。 */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly diagnostics: DiagnosticDto[];

  constructor(status: number, body: ApiErrorBody | null, fallbackMessage: string) {
    super(body?.message ?? fallbackMessage);
    this.status = status;
    this.code = body?.code ?? 'UNKNOWN';
    this.diagnostics = body?.diagnostics ?? [];
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`/api/v1${path}`, {
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) },
    ...init,
  });
  if (!response.ok) {
    let body: ApiErrorBody | null = null;
    try { body = (await response.json()) as ApiErrorBody } catch { /* Problem 以外は無視 */ }
    throw new ApiError(response.status, body, `${response.status} ${response.statusText}`);
  }
  if (response.status === 204) { return undefined as T }
  return (await response.json()) as T;
}

export interface AuditRecordDto {
  id: number;
  timestamp: string;
  action: string;
  actor: string | null;
  target: string | null;
  oldValue: string | null;
  newValue: string | null;
  success: boolean;
  statusCode: string | null;
  ipAddress: string | null;
  sessionId: string | null;
}

export interface AuditFilter {
  from?: string;
  to?: string;
  actor?: string;
  action?: string;
  target?: string;
  success?: string;
  beforeId?: number;
}

export const AUDIT_ACTIONS = [
  'Read', 'Write', 'Call', 'ConfigChange', 'Connect', 'Disconnect', 'Reconnect', 'Subscribe', 'Unsubscribe',
  'FileTransfer', 'Update', 'Login', 'Logout', 'LoginFailed', 'SessionTimeout',
  'CertificateTrust', 'Security', 'HistoryUpdate', 'Event',
] as const;

export interface AddressSpaceDto {
  revision: number;
  xml: string;
  diagnostics: DiagnosticDto[];
  canUndo: boolean;
  canRedo: boolean;
}

/** 適用前プレビュー（→ Issue #63 / UIUX.md §7 A4）。 */
export interface AddressSpaceDiffDto {
  revision: number;
  unifiedDiff: string;
  addedNodes: number;
  modifiedNodes: number;
  removedNodes: number;
  affectedNodes: number;
  stagesBefore: number;
  stagesAfter: number;
  diagnostics: DiagnosticDto[];
}

export interface ImportResultDto {
  revision: number;
  added: number;
  modified: number;
  skipped: number;
  diagnostics: DiagnosticDto[];
}

export interface EditResponseDto {
  revision: number;
  canUndo: boolean;
  canRedo: boolean;
  diagnostics: DiagnosticDto[];
}

/** ノード属性の部分更新ボディ（null のフィールドは変更なし、→ Issue #64 / A1）。 */
export interface NodeAttributesBody {
  expectedRevision: number;
  browseName?: string | null;
  displayName?: string | null;
  nodeClass?: string | null;
  dataType?: string | null;
  accessLevel?: string | null;
  valueRank?: number | null;
}

/** ノードのドライバ割当（未割当は deviceId=null、→ Issue #65 / A15）。 */
export interface DriverMappingDto {
  nodeId: string;
  deviceId: string | null;
  registerType: string | null;
  address: string | null;
  srcType: string | null;
  scale: string;
  offset: string;
  unit: string | null;
  writeTarget: string | null;
  writeValue: string | null;
  rangeLow: string | null;
  rangeHigh: string | null;
}

/** ドライバ割当の割当 / 更新 / 解除ボディ（deviceId 空 = 解除、→ Issue #65 / A15）。 */
export interface SetDriverMappingBody {
  expectedRevision: number;
  deviceId?: string | null;
  registerType?: string | null;
  address?: string | null;
  srcType?: string | null;
  scale?: string | null;
  offset?: string | null;
  unit?: string | null;
  writeTarget?: string | null;
  writeValue?: string | null;
  rangeLow?: string | null;
  rangeHigh?: string | null;
}

export const api = {
  diagnostics: () => request<DiagnosticsDto>('/diagnostics'),
  devices: () => request<DeviceDto[]>('/devices'),
  liveNodes: () => request<LiveNodesDto>('/live-nodes'),
  values: (nodes: string[]) =>
    request<LiveValueDto[]>(`/values${nodes.length ? `?nodeIds=${nodes.map(encodeURIComponent).join(',')}` : ''}`),
  connectDevice: (id: string) =>
    request<DeviceDto[]>(`/devices/${encodeURIComponent(id)}/connect`, { method: 'POST' }),
  disconnectDevice: (id: string) =>
    request<DeviceDto[]>(`/devices/${encodeURIComponent(id)}/disconnect`, { method: 'POST' }),
  reconnectDevice: (id: string) =>
    request<DeviceDto[]>(`/devices/${encodeURIComponent(id)}/reconnect`, { method: 'POST' }),
  authStatus: () => request<AuthStatusDto>('/auth/status'),
  me: () => request<CurrentUserDto>('/auth/me'),
  addressSpace: () => request<AddressSpaceDto>('/address-space'),
  /** ドラフトと現リビジョンの適用前プレビュー（unified diff + サマリ、→ Issue #63 / A4）。 */
  addressSpaceDiff: (xml: string) =>
    request<AddressSpaceDiffDto>('/address-space/diff', { method: 'POST', body: JSON.stringify({ xml }) }),
  /** ノード属性の部分更新（DriverMapping など子要素は保持・楽観的ロック、→ Issue #64 / A1）。 */
  updateNodeAttributes: (nodeId: string, body: NodeAttributesBody) =>
    request<EditResponseDto>(`/nodes/${encodeURIComponent(nodeId)}/attributes`, { method: 'PATCH', body: JSON.stringify(body) }),
  /** ノードのドライバ割当を取得（未割当は deviceId=null、→ Issue #65 / A15）。 */
  driverMapping: (nodeId: string) =>
    request<DriverMappingDto>(`/nodes/${encodeURIComponent(nodeId)}/driver-mapping`),
  /** ドライバ割当を割当 / 更新 / 解除（deviceId 空 = 解除・rev +1・Undo 可、→ Issue #65 / A15）。 */
  setDriverMapping: (nodeId: string, body: SetDriverMappingBody) =>
    request<EditResponseDto>(`/nodes/${encodeURIComponent(nodeId)}/driver-mapping`, { method: 'PUT', body: JSON.stringify(body) }),
  /** 糖衣 XML をアドレス空間へ適用（rev +1・Undo 可）。 */
  importXml: (content: string) =>
    request<ImportResultDto>('/import-xml', { method: 'POST', body: JSON.stringify({ content, dryRun: false }) }),
  undo: () => request<EditResponseDto>('/undo', { method: 'POST' }),
  redo: () => request<EditResponseDto>('/redo', { method: 'POST' }),
  audit: (filter: AuditFilter) => {
    const q = new URLSearchParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value !== undefined && value !== '') { q.set(key, String(value)); }
    }
    return request<AuditRecordDto[]>(`/audit${q.size ? `?${q.toString()}` : ''}`);
  },
};
