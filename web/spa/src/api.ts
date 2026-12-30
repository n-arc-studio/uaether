// REST/JSON API クライアント（→ Issue #54 の /api/v1）。認証 Cookie は同一オリジンで自動送信。

export interface DiagnosticDto { severity: string; code: string; message: string; path?: string | null }
export interface ApiErrorBody { code: string; messageKey: string; message: string; diagnostics: DiagnosticDto[] }
export interface DiagnosticsDto {
  startTime: string; uptime: string; workingSetMb: number; deviceTotal: number; deviceOnline: number;
  nodeCount: number; revision: number; uaServerRunning: boolean; sessionCount: number;
  monitoredItemCount: number; isReady: boolean;
}
export interface DeviceDto { deviceId: string; protocol: string; displayName: string; state: string; nodeCount: number }
export interface NodeDto {
  nodeId: string; browseName: string; displayName: string; nodeClass: string; parentNodeId?: string | null;
  dataType?: string | null; accessLevel: string; deviceId?: string | null; unit?: string | null;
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
  authStatus: () => request<AuthStatusDto>('/auth/status'),
  me: () => request<CurrentUserDto>('/auth/me'),
};
