import { Navigate, NavLink, Route, Routes } from 'react-router-dom';
import { ToastProvider } from './toast';
import { AddressSpacePage, AuditPage, DashboardPage, DevicesPage, LivePage } from './pages';

// B2: URL ルーティング。各ページが検索条件・選択ノードを URL に保持し、
// ブックマーク / 共有 / 戻る操作で画面状態が復元できる。

export default function App() {
  return (
    <ToastProvider>
      <div className="layout">
        <header className="topbar">
          <span className="brand">uaether</span>
          <nav>
            <NavLink to="/dashboard">ダッシュボード</NavLink>
            <NavLink to="/devices">デバイス</NavLink>
            <NavLink to="/live">ライブ値</NavLink>
            <NavLink to="/address-space">アドレス空間</NavLink>
            <NavLink to="/audit">監査ログ</NavLink>
          </nav>
        </header>
        <main>
          <Routes>
            <Route path="/" element={<Navigate to="/dashboard" replace />} />
            <Route path="/dashboard" element={<DashboardPage />} />
            <Route path="/devices" element={<DevicesPage />} />
            <Route path="/live" element={<LivePage />} />
            <Route path="/address-space" element={<AddressSpacePage />} />
            <Route path="/audit" element={<AuditPage />} />
            <Route path="*" element={<Navigate to="/dashboard" replace />} />
          </Routes>
        </main>
      </div>
    </ToastProvider>
  );
}
