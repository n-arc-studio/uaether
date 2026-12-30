import { Navigate, NavLink, Route, Routes } from 'react-router-dom';
import { ToastProvider } from './toast';
import { DashboardPage, DevicesPage, LivePage } from './pages';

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
          </nav>
        </header>
        <main>
          <Routes>
            <Route path="/" element={<Navigate to="/dashboard" replace />} />
            <Route path="/dashboard" element={<DashboardPage />} />
            <Route path="/devices" element={<DevicesPage />} />
            <Route path="/live" element={<LivePage />} />
            <Route path="*" element={<Navigate to="/dashboard" replace />} />
          </Routes>
        </main>
      </div>
    </ToastProvider>
  );
}
