import React, { useState } from 'react';
import {
  Archive,
  Bug,
  CheckCircle2,
  FolderOpen,
  Monitor,
  Shield,
  ShieldAlert,
  Wifi,
  Wrench
} from 'lucide-react';
import { InstallStatus, LauncherSettings, MatchSessionSummary, NetworkDiagnostics } from '../types';

interface Props {
  settings: LauncherSettings;
  install: InstallStatus;
  network: NetworkDiagnostics;
  sessions: MatchSessionSummary[];
  onSaveSettings: (next: LauncherSettings) => Promise<void>;
  onFixFirewall: () => Promise<void>;
  onTestPeer: (ip: string) => Promise<void>;
  onBrowseSteam: () => Promise<void>;
  onRepairInstall: () => Promise<void>;
  onArchiveReplays: () => Promise<void>;
  onExportBugReport: (sessionId?: string) => Promise<void>;
  onOpenFolder: (kind: string) => void;
}

export const SettingsView: React.FC<Props> = ({
  settings,
  install,
  network,
  sessions,
  onSaveSettings,
  onFixFirewall,
  onTestPeer,
  onBrowseSteam,
  onRepairInstall,
  onArchiveReplays,
  onExportBugReport,
  onOpenFolder
}) => {
  const [testIp, setTestIp] = useState(network.discoveredHamachiPeers[0] || '');
  const [busy, setBusy] = useState('');

  const update = (patch: Partial<LauncherSettings>) => onSaveSettings({ ...settings, ...patch });

  const runBusy = async (label: string, fn: () => Promise<void>) => {
    setBusy(label);
    try {
      await fn();
    } finally {
      setBusy('');
    }
  };

  const allFwOk = network.firewallGameRule && network.firewallLobbyUdpRule && network.firewallLobbyTcpRule;

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16, maxWidth: 960 }}>
      {/* Network & Hamachi Doctor */}
      <div className="card">
        <div className="card-title">
          <Shield size={15} color="var(--gold)" /> Hamachi, VPN &amp; Windows Firewall Doctor
        </div>

        <div className="grid-2">
          <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
            <div style={{ fontSize: 12, color: 'var(--text-1)' }}>
              Windows classifies Hamachi as a <strong>Public</strong> network, which silently drops inbound UDP
              packets unless explicitly allowed.
            </div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 5, fontSize: 12 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                {network.firewallGameRule ? <CheckCircle2 size={14} color="#4ade80" /> : <ShieldAlert size={14} color="#fbbf24" />}
                <span>Host Game Port (UDP {settings.gamePort})</span>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                {network.firewallLobbyUdpRule ? <CheckCircle2 size={14} color="#4ade80" /> : <ShieldAlert size={14} color="#fbbf24" />}
                <span>Game Browser Beacon (UDP {settings.lobbyPort})</span>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                {network.firewallLobbyTcpRule ? <CheckCircle2 size={14} color="#4ade80" /> : <ShieldAlert size={14} color="#fbbf24" />}
                <span>Lobby Server (TCP {settings.lobbyPort})</span>
              </div>
            </div>
            <div>
              <button
                className={`btn ${allFwOk ? '' : 'primary'}`}
                disabled={Boolean(busy)}
                onClick={() => runBusy('fw', onFixFirewall)}
              >
                <Shield size={14} /> {busy === 'fw' ? 'Applying Rules...' : allFwOk ? 'Re-apply Firewall Rules' : 'Fix Windows Firewall (One-Time UAC)'}
              </button>
            </div>
          </div>

          <div style={{ display: 'flex', flexDirection: 'column', gap: 9 }}>
            <label style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
              <span style={{ fontSize: 11.5, color: 'var(--text-1)' }}>Preferred Network Adapter</span>
              <select
                className="select"
                value={settings.preferredBindIp}
                onChange={(e) => update({ preferredBindIp: e.target.value })}
              >
                <option value="">Auto-detect (Hamachi → VPN → LAN)</option>
                {network.adapters.map((a) => (
                  <option key={a.ip} value={a.ip}>
                    [{a.kind}] {a.ip} — {a.name}
                  </option>
                ))}
              </select>
            </label>

            <div style={{ display: 'flex', gap: 6 }}>
              <input
                className="input"
                style={{ flex: 1 }}
                placeholder="Test friend IP (e.g. 25.12.34.56)"
                value={testIp}
                onChange={(e) => setTestIp(e.target.value)}
              />
              <button
                className="btn"
                disabled={!testIp.trim() || Boolean(busy)}
                onClick={() => runBusy('ping', () => onTestPeer(testIp.trim()))}
              >
                <Wifi size={14} /> Test Reachability
              </button>
            </div>
          </div>
        </div>
      </div>

      {/* Video & Client Preferences */}
      <div className="grid-2">
        <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          <div className="card-title">
            <Monitor size={14} color="var(--gold)" /> Game Launch &amp; Audio
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
            <input
              type="checkbox"
              checked={settings.windowed}
              onChange={(e) => update({ windowed: e.target.checked })}
            />
            <span>Launch Battlerite in Windowed Mode</span>
          </label>
          {settings.windowed && (
            <div style={{ display: 'flex', gap: 8 }}>
              <input
                className="input"
                type="number"
                style={{ width: 100 }}
                value={settings.screenWidth}
                onChange={(e) => update({ screenWidth: Number(e.target.value) || 1280 })}
              />
              <span style={{ alignSelf: 'center', color: 'var(--text-2)' }}>×</span>
              <input
                className="input"
                type="number"
                style={{ width: 100 }}
                value={settings.screenHeight}
                onChange={(e) => update({ screenHeight: Number(e.target.value) || 720 })}
              />
            </div>
          )}
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
            <input
              type="checkbox"
              checked={settings.soundAlerts}
              onChange={(e) => update({ soundAlerts: e.target.checked })}
            />
            <span>Play chime when lobby readies up or match launches</span>
          </label>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
            <input
              type="checkbox"
              checked={settings.autoArchiveReplays}
              onChange={(e) => update({ autoArchiveReplays: e.target.checked })}
            />
            <span>Auto-archive .clientreplay files after every match (prevents 50-file eviction)</span>
          </label>
        </div>

        {/* Steam & Private Client Installation */}
        <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          <div className="card-title">
            <Wrench size={14} color="var(--gold)" /> Installation &amp; Steam Link
          </div>
          <div style={{ fontSize: 12, color: 'var(--text-1)' }}>
            <div>
              Install Folder: <code>{install.installRoot}</code>
            </div>
            <div style={{ marginTop: 4 }}>
              Steam Battlerite: <code>{install.steamPath || 'Not detected'}</code>{' '}
              {install.steamBuild && <span>(Build {install.steamBuild})</span>}
            </div>
          </div>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <button className="btn sm" onClick={onBrowseSteam}>
              <FolderOpen size={13} /> Locate Steam Folder
            </button>
            <button
              className="btn sm primary"
              disabled={Boolean(busy)}
              onClick={() => runBusy('repair', onRepairInstall)}
            >
              <Wrench size={13} /> {busy === 'repair' ? 'Repairing...' : 'Repair / Reinstall Private Client'}
            </button>
            <button className="btn sm" onClick={() => onOpenFolder('install')}>
              <FolderOpen size={13} /> Open Install Folder
            </button>
          </div>
        </div>
      </div>

      {/* Replays & Bug Report Export */}
      <div className="card">
        <div className="card-title">
          <Archive size={14} color="var(--gold)" /> Replay Archive &amp; Bug Reports
        </div>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 10, marginBottom: 12 }}>
          <div style={{ fontSize: 12.5, color: 'var(--text-1)' }}>
            Archived replays: <strong style={{ color: 'var(--gold-bright)' }}>{install.archivedReplayCount}</strong> ·
            Recent sessions: <strong>{sessions.length}</strong>
          </div>
          <div style={{ display: 'flex', gap: 8 }}>
            <button className="btn sm" onClick={onArchiveReplays}>
              <Archive size={13} /> Archive Replays Now
            </button>
            <button className="btn sm" onClick={() => onOpenFolder('replays')}>
              <FolderOpen size={13} /> Open Replays Folder
            </button>
            <button className="btn sm primary" onClick={() => onExportBugReport()}>
              <Bug size={13} /> Export Last Match Bug Report (.zip)
            </button>
          </div>
        </div>

        {sessions.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 5, maxHeight: 160, overflowY: 'auto' }}>
            {sessions.slice(0, 6).map((s) => (
              <div
                key={s.sessionId}
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  background: 'var(--bg-1)',
                  border: '1px solid var(--border)',
                  borderRadius: 6,
                  padding: '6px 10px',
                  fontSize: 11.5
                }}
              >
                <div>
                  <strong>{s.sessionId}</strong>{' '}
                  <span style={{ color: 'var(--text-2)' }}>{s.roster ? `· ${s.roster}` : ''}</span>
                </div>
                <button className="btn sm" onClick={() => onExportBugReport(s.sessionId)}>
                  <Bug size={11} /> Zip Logs
                </button>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
};
