import React, { useCallback, useEffect, useState } from 'react';
import {
  Bot,
  Download,
  Globe,
  RefreshCw,
  Settings,
  ShieldCheck,
  ShieldAlert,
  Swords,
  User,
  Wifi
} from 'lucide-react';
import { onBridgeEvent, playChime, rpc } from './bridge';
import {
  BootstrapData,
  LauncherSettings,
  LobbyState,
  LobbySummary,
  SavedLoadout,
  UpdateCheckResult
} from './types';
import { GameBrowserView } from './components/GameBrowserView';
import { LobbyView } from './components/LobbyView';
import { PracticeView } from './components/PracticeView';
import { UpdatesView } from './components/UpdatesView';
import { SettingsView } from './components/SettingsView';

type Tab = 'browser' | 'lobby' | 'practice' | 'updates' | 'settings';

export const App: React.FC = () => {
  const [data, setData] = useState<BootstrapData | null>(null);
  const [tab, setTab] = useState<Tab>('browser');
  const [updateCheck, setUpdateCheck] = useState<UpdateCheckResult | null>(null);
  const [updateProgress, setUpdateProgress] = useState<{ message: string; percent: number } | null>(null);
  const [matchStatus, setMatchStatus] = useState<{ status: string; detail: string } | null>(null);
  const [toast, setToast] = useState<{ text: string; err?: boolean } | null>(null);
  const [nameDraft, setNameDraft] = useState('');

  const showToast = useCallback((text: string, err = false) => {
    setToast({ text, err });
    setTimeout(() => setToast((curr) => (curr?.text === text ? null : curr)), 4500);
  }, []);

  const loadBootstrap = useCallback(async () => {
    try {
      const boot = await rpc<BootstrapData>('getBootstrap');
      setData(boot);
      setNameDraft(boot.settings.playerName);
      if (boot.lobbyState) setTab('lobby');

      // Auto-join if opened via bra://join/... URI
      const params = new URLSearchParams(window.location.search);
      const invite = params.get('invite');
      if (invite) {
        try {
          const joined = await rpc<LobbyState>('joinLobby', { invite });
          setData((prev) => (prev ? { ...prev, lobbyState: joined } : prev));
          setTab('lobby');
          showToast(`Joined lobby via link (${invite})`);
        } catch (err: any) {
          showToast(err.message || 'Could not join invite link', true);
        }
      }

      // Silent startup update check
      if (boot.settings.autoCheckUpdates) {
        rpc<UpdateCheckResult>('checkUpdates').then((res) => setUpdateCheck(res)).catch(() => {});
      }
    } catch (err: any) {
      showToast(err.message || 'Failed to initialize launcher', true);
    }
  }, [showToast]);

  useEffect(() => {
    loadBootstrap();
  }, [loadBootstrap]);

  useEffect(() => {
    const offLobbies = onBridgeEvent('lobbiesChanged', (lobbies: LobbySummary[]) => {
      setData((prev) => (prev ? { ...prev, lobbies } : prev));
    });
    const offLobby = onBridgeEvent('lobbyState', (lobbyState: LobbyState | null) => {
      setData((prev) => {
        if (!prev) return prev;
        if (prev.settings.soundAlerts && lobbyState && prev.lobbyState) {
          const prevHumans = prev.lobbyState.seats.filter((s) => s.occupiedBy === 'human').length;
          const nextHumans = lobbyState.seats.filter((s) => s.occupiedBy === 'human').length;
          if (nextHumans > prevHumans) playChime('join');
          if (prev.lobbyState.status === 'lobby' && lobbyState.status === 'starting') playChime('launch');
        }
        return { ...prev, lobbyState };
      });
      if (lobbyState) setTab((t) => (t === 'browser' ? 'lobby' : t));
    });
    const offDisc = onBridgeEvent('lobbyDisconnected', (ev: { reason: string }) => {
      setData((prev) => (prev ? { ...prev, lobbyState: null } : prev));
      setTab('browser');
      showToast(ev.reason || 'Disconnected from lobby', true);
    });
    const offMatch = onBridgeEvent('matchStatus', (ev: { status: string; detail: string }) => {
      setMatchStatus(ev);
    });
    const offUpd = onBridgeEvent('updateProgress', (ev: { message: string; percent: number }) => {
      setUpdateProgress(ev);
    });
    const offRoster = onBridgeEvent('rosterUpdated', (roster) => {
      setData((prev) => (prev ? { ...prev, roster } : prev));
    });
    return () => {
      offLobbies();
      offLobby();
      offDisc();
      offMatch();
      offUpd();
      offRoster();
    };
  }, [showToast]);

  if (!data) {
    return (
      <div className="app-shell" style={{ alignItems: 'center', justifyContent: 'center' }}>
        <div className="brand-crest" style={{ width: 48, height: 48, fontSize: 22, marginBottom: 12 }}>
          B
        </div>
        <div style={{ fontWeight: 700, fontSize: 15 }}>Loading Battlerite Private Arena...</div>
      </div>
    );
  }

  const saveSettings = async (next: LauncherSettings) => {
    const saved = await rpc<LauncherSettings>('saveSettings', { settings: next });
    setData((prev) => (prev ? { ...prev, settings: saved } : prev));
  };

  const commitName = async () => {
    const trimmed = nameDraft.trim();
    if (!trimmed || trimmed === data.settings.playerName) return;
    await saveSettings({ ...data.settings, playerName: trimmed });
    showToast(`Player name set to ${trimmed}`);
  };

  const fwReady =
    data.network.firewallGameRule && data.network.firewallLobbyUdpRule && data.network.firewallLobbyTcpRule;

  return (
    <div className="app-shell">
      {/* Top Status Bar */}
      <header className="topbar">
        <div className="brand">
          <div className="brand-crest">B</div>
          <div>
            <div className="brand-title">Battlerite Private Arena</div>
            <div className="brand-sub">Data-Driven Sim Host · 28 Champions · Steam Build 25058153</div>
          </div>
        </div>

        <div className="status-pills">
          <div
            className={`pill ${data.network.hamachiConnected ? 'ok' : 'warn'}`}
            onClick={() => setTab('settings')}
            title="Click to open Network & Hamachi Doctor"
          >
            <Wifi size={13} />
            {data.network.hamachiConnected
              ? `Hamachi ${data.network.hamachiIp}`
              : data.network.primaryAdapter
              ? `${data.network.primaryAdapter.kind} ${data.network.primaryAdapter.ip}`
              : 'No VPN / LAN'}
          </div>

          <div
            className={`pill ${fwReady ? 'ok' : 'warn'}`}
            onClick={() => setTab('settings')}
            title="Windows Firewall status for Host UDP & Lobby ports"
          >
            {fwReady ? <ShieldCheck size={13} /> : <ShieldAlert size={13} />}
            {fwReady ? 'Firewall OK' : 'Firewall Needed'}
          </div>

          <div
            className={`pill ${updateCheck?.updateAvailable ? 'gold' : ''}`}
            onClick={() => setTab('updates')}
            title="Check GitHub releases"
          >
            <Download size={13} />
            {updateCheck?.updateAvailable ? `Update v${updateCheck.latestVersion}` : `v${data.install.installedVersion}`}
          </div>

          <div className="player-name-box" title="Your display name in lobbies">
            <User size={13} color="var(--gold)" />
            <input
              value={nameDraft}
              maxLength={24}
              onChange={(e) => setNameDraft(e.target.value)}
              onBlur={commitName}
              onKeyDown={(e) => e.key === 'Enter' && commitName()}
            />
          </div>
        </div>
      </header>

      <div className="workspace">
        {/* Left Navigation Sidebar */}
        <nav className="sidebar">
          <button className={`nav-btn ${tab === 'browser' ? 'active' : ''}`} onClick={() => setTab('browser')}>
            <Globe size={16} /> Game Browser
            <span className={`nav-badge ${data.lobbies.length > 0 ? 'live' : ''}`}>{data.lobbies.length}</span>
          </button>

          {data.lobbyState && (
            <button className={`nav-btn ${tab === 'lobby' ? 'active' : ''}`} onClick={() => setTab('lobby')}>
              <Swords size={16} /> Active Lobby
              <span className="nav-badge live">LIVE</span>
            </button>
          )}

          <button className={`nav-btn ${tab === 'practice' ? 'active' : ''}`} onClick={() => setTab('practice')}>
            <Bot size={16} /> Solo Practice
          </button>

          <button className={`nav-btn ${tab === 'updates' ? 'active' : ''}`} onClick={() => setTab('updates')}>
            <Download size={16} /> Updates
            {updateCheck?.updateAvailable && <span className="nav-badge warn">NEW</span>}
          </button>

          <button className={`nav-btn ${tab === 'settings' ? 'active' : ''}`} onClick={() => setTab('settings')}>
            <Settings size={16} /> Doctor &amp; Settings
          </button>

          <div className="sidebar-footer">
            <button
              className="btn sm"
              onClick={async () => {
                const diag = await rpc<{ install: any; network: any }>('refreshDiagnostics');
                setData((prev) => (prev ? { ...prev, install: diag.install, network: diag.network } : prev));
                showToast('Refreshed Hamachi, Firewall, and Steam diagnostics.');
              }}
            >
              <RefreshCw size={12} /> Refresh Status
            </button>
            <div style={{ fontSize: 10.5, color: 'var(--text-2)', textAlign: 'center', marginTop: 4 }}>
              github.com/joshmac007
            </div>
          </div>
        </nav>

        {/* Main Content Area */}
        <main className="main-content">
          {tab === 'browser' && (
            <GameBrowserView
              lobbies={data.lobbies}
              squad={data.squad}
              network={data.network}
              install={data.install}
              playerName={data.settings.playerName}
              onRefresh={async () => {
                const list = await rpc<LobbySummary[]>('probeLobbies');
                setData((prev) => (prev ? { ...prev, lobbies: list } : prev));
                showToast('Probing Hamachi & Squad Book peers...');
              }}
              onHostLobby={async (opts) => {
                try {
                  const st = await rpc<LobbyState>('hostLobby', opts);
                  setData((prev) => (prev ? { ...prev, lobbyState: st } : prev));
                  setTab('lobby');
                  showToast(`Lobby opened! Invite: ${st.inviteCode}`);
                } catch (err: any) {
                  showToast(err.message, true);
                }
              }}
              onJoinLobby={async (opts) => {
                try {
                  const st = await rpc<LobbyState>('joinLobby', opts);
                  setData((prev) => (prev ? { ...prev, lobbyState: st } : prev));
                  setTab('lobby');
                  showToast(`Joined ${st.lobbyName}`);
                } catch (err: any) {
                  showToast(err.message, true);
                }
              }}
              onAddSquadPeer={async (name, ip) => {
                const squad = await rpc('addSquadPeer', { name, ip });
                setData((prev) => (prev ? { ...prev, squad } : prev));
                showToast(`Added ${name} (${ip}) to Squad Book`);
              }}
              onRemoveSquadPeer={async (ip) => {
                const squad = await rpc('removeSquadPeer', { ip });
                setData((prev) => (prev ? { ...prev, squad } : prev));
              }}
              onTestPeer={async (ip) => {
                const res = await rpc<{ summary: string; tcpOk: boolean }>('testPeer', { ip });
                showToast(res.summary, !res.tcpOk);
              }}
              onGoUpdates={() => setTab('updates')}
            />
          )}

          {tab === 'lobby' && data.lobbyState && (
            <LobbyView
              lobby={data.lobbyState}
              roster={data.roster}
              loadouts={data.loadouts}
              onPickChampion={(champion, rites) => rpc('pickChampion', { champion, rites })}
              onToggleReady={(ready) => rpc('setReady', { ready })}
              onClaimSeat={(seatIndex) => rpc('claimSeat', { seatIndex })}
              onSetBot={(seatIndex, add, champion) => rpc('setBot', { seatIndex, add, champion })}
              onShuffleTeams={() => rpc('shuffleTeams')}
              onSetBlindPick={(blindPick) => rpc('setBlindPick', { blindPick })}
              onKickPlayer={(playerId) => rpc('kickPlayer', { playerId })}
              onSendChat={(text) => rpc('sendChat', { text })}
              onStartMatch={async () => {
                try {
                  await rpc('startMatch');
                } catch (err: any) {
                  showToast(err.message, true);
                }
              }}
              onStopMatch={async () => {
                await rpc('stopMatch');
                showToast('Match stopped. Returned to lobby.');
              }}
              onLeaveLobby={async () => {
                await rpc('leaveLobby');
                setData((prev) => (prev ? { ...prev, lobbyState: null } : prev));
                setTab('browser');
              }}
              onCopyText={async (text, label) => {
                await rpc('copyClipboard', { text });
                showToast(`${label} copied to clipboard!`);
              }}
              onSaveLoadout={async (loadout: SavedLoadout) => {
                const loadouts = await rpc<SavedLoadout[]>('saveLoadout', { loadout });
                setData((prev) => (prev ? { ...prev, loadouts } : prev));
                showToast(`Saved loadout "${loadout.name}"`);
              }}
              onDeleteLoadout={async (id: string) => {
                const loadouts = await rpc<SavedLoadout[]>('deleteLoadout', { id });
                setData((prev) => (prev ? { ...prev, loadouts } : prev));
              }}
            />
          )}

          {tab === 'practice' && (
            <PracticeView
              roster={data.roster}
              loadouts={data.loadouts}
              matchStatus={matchStatus}
              onStartPractice={async (opts) => {
                try {
                  await rpc('startPractice', opts);
                } catch (err: any) {
                  showToast(err.message, true);
                }
              }}
              onStopMatch={async () => {
                await rpc('stopMatch');
                setMatchStatus(null);
              }}
              onSaveLoadout={async (loadout) => {
                const loadouts = await rpc<SavedLoadout[]>('saveLoadout', { loadout });
                setData((prev) => (prev ? { ...prev, loadouts } : prev));
                showToast(`Saved loadout "${loadout.name}"`);
              }}
              onDeleteLoadout={async (id) => {
                const loadouts = await rpc<SavedLoadout[]>('deleteLoadout', { id });
                setData((prev) => (prev ? { ...prev, loadouts } : prev));
              }}
            />
          )}

          {tab === 'updates' && (
            <UpdatesView
              githubUrl={data.githubUrl}
              install={data.install}
              settings={data.settings}
              updateCheck={updateCheck}
              updateProgress={updateProgress}
              onCheckUpdates={async (channel) => {
                const res = await rpc<UpdateCheckResult>('checkUpdates', channel ? { channel } : {});
                setUpdateCheck(res);
                if (res.error) showToast(res.error, true);
              }}
              onApplyUpdate={async () => {
                try {
                  const res = await rpc<any>('applyUpdate');
                  showToast(`Updated to v${res.version} (${res.downloaded} downloaded, ${res.skipped} unchanged)`);
                  await loadBootstrap();
                } catch (err: any) {
                  showToast(err.message, true);
                }
              }}
              onChangeChannel={async (channel) => {
                await saveSettings({ ...data.settings, updateChannel: channel });
              }}
              onOpenUrl={(url) => rpc('openUrl', { url })}
            />
          )}

          {tab === 'settings' && (
            <SettingsView
              settings={data.settings}
              install={data.install}
              network={data.network}
              sessions={data.sessions}
              onSaveSettings={saveSettings}
              onFixFirewall={async () => {
                const res = await rpc<{ ok: boolean; message: string; network: any }>('fixFirewall');
                setData((prev) => (prev ? { ...prev, network: res.network } : prev));
                showToast(res.message, !res.ok);
              }}
              onTestPeer={async (ip) => {
                const res = await rpc<{ summary: string; tcpOk: boolean }>('testPeer', { ip });
                showToast(res.summary, !res.tcpOk);
              }}
              onBrowseSteam={async () => {
                const res = await rpc<{ install: any; roster: any }>('browseSteamFolder');
                setData((prev) => (prev ? { ...prev, install: res.install, roster: res.roster } : prev));
              }}
              onRepairInstall={async () => {
                try {
                  const res = await rpc<{ install: any }>('repairInstall');
                  setData((prev) => (prev ? { ...prev, install: res.install } : prev));
                  showToast('Private client repaired and verified.');
                } catch (err: any) {
                  showToast(err.message, true);
                }
              }}
              onArchiveReplays={async () => {
                const res = await rpc<{ copied: number; install: any }>('archiveReplays');
                setData((prev) => (prev ? { ...prev, install: res.install } : prev));
                showToast(`Archived ${res.copied} new replay(s).`);
              }}
              onExportBugReport={async (sessionId) => {
                const res = await rpc<{ path: string }>('exportBugReport', sessionId ? { sessionId } : {});
                showToast(`Bug report saved: ${res.path}`);
              }}
              onOpenFolder={(kind) => rpc('openFolder', { kind })}
            />
          )}
        </main>
      </div>

      {toast && <div className={`toast ${toast.err ? 'err' : ''}`}>{toast.text}</div>}
    </div>
  );
};
