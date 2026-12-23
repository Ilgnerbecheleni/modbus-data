import { MonitorX } from 'lucide-react';
import { createRoot } from 'react-dom/client';
import { isHosted } from './bridge/bridge';
import { Shell } from './components/Shell';
import { Empty } from './components/ui';
import { DashboardPage } from './dashboards/DashboardPage';
import { AlertsPage } from './pages/AlertsPage';
import { HistoryPage } from './pages/HistoryPage';
import { LogsPage } from './pages/LogsPage';
import { SettingsPage } from './pages/SettingsPage';
import { TagsPage } from './pages/TagsPage';
import { start, useStore } from './store';
import './styles.css';

const PAGES = { dashboards: DashboardPage, history: HistoryPage, tags: TagsPage, alerts: AlertsPage, settings: SettingsPage, logs: LogsPage };

function App() {
  const { ready, fatal, page } = useStore();
  if (!isHosted) return <div className="flex h-full"><Empty icon={MonitorX} title="Abra pelo programa" text="Esta interface funciona dentro do Mini-Supervisório para Windows." /></div>;
  if (fatal) return <div className="flex h-full"><Empty icon={MonitorX} title="Não foi possível carregar" text={fatal} /></div>;
  if (!ready) return null;
  const Current = PAGES[page];
  return <Shell><Current /></Shell>;
}

if (isHosted) void start();
createRoot(document.getElementById('root')!).render(<App />);
