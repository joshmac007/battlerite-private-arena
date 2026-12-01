import React, { useState } from 'react';
import {
  Globe,
  Link2,
  Lock,
  Plus,
  Radio,
  RefreshCw,
  ShieldAlert,
  Trash2,
  UserPlus,
  Users,
  Wifi
} from 'lucide-react';
import { InstallStatus, LobbySummary, NetworkDiagnostics, SquadPeer } from '../types';

interface Props {
  lobbies: LobbySummary[];
  squad: SquadPeer[];
  network: NetworkDiagnostics;
  install: InstallStatus;
  playerName: string;
  onRefresh: () => void;
  onHostLobby: (opts: {
    lobbyName: string;
    teamSize: number;
    bindIp: string;
    blindPick: boolean;
    password: string;
  }) => Promise<void>;
  onJoinLobby: (opts: { hostIp?: string; lobbyPort?: number; invite?: string; password?: string }) => Promise<void>;
  onAddSquadPeer: (name: string, ip: string) => Promise<void>;
  onRemoveSquadPeer: (ip: string) => Promise<void>;
  onTestPeer: (ip: string) => Promise<void>;
  onGoUpdates: () => void;
}

export const GameBrowserView: React.FC<Props> = ({
  lobbies,
  squad,
  network,
  install,
  playerName,
  onRefresh,
  onHostLobby,
  onJoinLobby,
  onAddSquadPeer,
  onRemoveSquadPeer,
  onTestPeer,
  onGoUpdates
}) => {
  const [inviteInput, setInviteInput] = useState('');
  const [invitePassword, setInvitePassword] = useState('');
  const [showHostModal, setShowHostModal] = useState(false);
  const [hostName, setHostName] = useState(`${playerName || 'Player'}'s Arena`);
  const [teamSize, setTeamSize] = useState(2);
  const [bindIp, setBindIp] = useState(network.primaryAdapter?.ip || '');
  const [blindPick, setBlindPick] = useState(false);
  const [hostPassword, setHostPassword] = useState('');
  const [busy, setBusy] = useState(false);

  const [peerName, setPeerName] = useState('');
  const [peerIp, setPeerIp] = useState('');

  const [passwordTarget, setPasswordTarget] = useState<LobbySummary | null>(null);
  const [joinPwd, setJoinPwd] = useState('');

  const submitHost = async () => {
    setBusy(true);
    try {
      await onHostLobby({
        lobbyName: hostName.trim() || `${playerName}'s Arena`,
        teamSize,
        bindIp: bindIp || network.primaryAdapter?.ip || '127.0.0.1',
        blindPick,
        password: hostPassword
      });
      setShowHostModal(false);
    } finally {
      setBusy(false);
    }
  };

  const handleJoinClick = async (lobby: LobbySummary) => {
    if (lobby.hasPassword) {
      setPasswordTarget(lobby);
      setJoinPwd('');
      return;
    }
    setBusy(true);
    try {
      await onJoinLobby({ hostIp: lobby.hostIp, lobbyPort: lobby.lobbyPort });
    } finally {
      setBusy(false);
    }
  };

  const submitDirectInvite = async () => {
    if (!inviteInput.trim()) return;
    setBusy(true);
    try {
      await onJoinLobby({ invite: inviteInput.trim(), password: invitePassword });
    } finally {
      setBusy(false);
    }
  };

  const submitAddPeer = async () => {
    if (!peerIp.trim()) return;
    await onAddSquadPeer(peerName.trim() || peerIp.trim(), peerIp.trim());
    setPeerName('');
    setPeerIp('');
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      {/* Hero Action Bar */}
      <div
        className="card"
        style={{
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          gap: 14,
          flexWrap: 'wrap',
          background: 'linear-gradient(120deg, rgba(240,179,74,0.12), rgba(22,29,43,0.95) 55%)'
        }}
      >
        <div>
          <div style={{ fontSize: 18, fontWeight: 800, letterSpacing: '0.02em' }}>Hamachi & LAN Game Browser</div>
          <div style={{ color: 'var(--text-1)', fontSize: 12.5, marginTop: 2 }}>
            Auto-discovers open lobbies on Hamachi (<code>25.x.x.x</code>), Tailscale, Radmin, ZeroTier, and LAN via
            broadcast + direct Squad Book probing.
          </div>
        </div>
        <div style={{ display: 'flex', gap: 10 }}>
          <button className="btn" onClick={onRefresh}>
            <RefreshCw size={14} /> Refresh
          </button>
          <button
            className="btn primary"
            onClick={() => {
              setHostName(`${playerName || 'Player'}'s Arena`);
              setBindIp(network.primaryAdapter?.ip || '');
              setShowHostModal(true);
            }}
          >
            <Plus size={15} /> Host Lobby
          </button>
        </div>
      </div>

      {/* Warning banner if private client not installed yet */}
      {(!install.clientInstalled || !install.simHostInstalled) && (
        <div
          className="card"
          style={{
            borderColor: 'rgba(245,158,11,0.5)',
            background: 'rgba(245,158,11,0.09)',
            display: 'flex',
            alignItems: 'center',
            gap: 10
          }}
        >
          <ShieldAlert size={18} color="#fbbf24" />
          <div style={{ fontSize: 12.5 }}>
            <strong>Private client or sim host not installed in this folder yet.</strong> Run{' '}
            <code>BattleriteArenaSetup.exe</code> or click <em>Repair / Install</em> in Doctor &amp; Settings.
          </div>
        </div>
      )}

      <div className="browser-layout">
        {/* Left: Live Lobbies Table + Direct Invite */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
          <div className="card">
            <div className="card-title">
              <Radio size={15} color="var(--gold)" /> Live Lobbies ({lobbies.length})
            </div>
            {lobbies.length === 0 ? (
              <div style={{ padding: '28px 16px', textAlign: 'center', color: 'var(--text-2)' }}>
                <Globe size={28} style={{ opacity: 0.45, marginBottom: 8 }} />
                <div style={{ fontWeight: 700, color: 'var(--text-1)' }}>No open lobbies detected yet</div>
                <div style={{ fontSize: 12, marginTop: 4 }}>
                  Click <strong>Host Lobby</strong> to start a match, add your friend&apos;s Hamachi IP in the{' '}
                  <strong>Squad Book</strong> on the right, or paste a <code>BRA@...</code> invite below.
                </div>
              </div>
            ) : (
              <table className="lobby-table">
                <thead>
                  <tr>
                    <th>Lobby</th>
                    <th>Mode</th>
                    <th>Players</th>
                    <th>Network / Ping</th>
                    <th>Version</th>
                    <th style={{ textAlign: 'right' }}>Action</th>
                  </tr>
                </thead>
                <tbody>
                  {lobbies.map((l) => {
                    const mismatch =
                      Boolean(install.simBuildHash) &&
                      Boolean(l.simHash) &&
                      l.simHash.toLowerCase() !== install.simBuildHash.toLowerCase();
                    return (
                      <tr key={l.lobbyId}>
                        <td>
                          <div style={{ fontWeight: 700, display: 'flex', alignItems: 'center', gap: 6 }}>
                            {l.hasPassword && <Lock size={12} color="var(--gold)" />}
                            {l.lobbyName}
                          </div>
                          <div style={{ fontSize: 11, color: 'var(--text-2)' }}>
                            Host: {l.hostName} ({l.hostIp}:{l.lobbyPort}){l.blindPick ? ' · Blind Pick' : ''}
                          </div>
                        </td>
                        <td>
                          <span className="slot-tag">
                            {l.teamSize}v{l.teamSize}
                          </span>
                        </td>
                        <td>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 5 }}>
                            <Users size={13} color="var(--text-2)" />
                            <strong>
                              {l.humanCount + l.botCount}/{l.maxPlayers}
                            </strong>
                            {l.botCount > 0 && (
                              <span style={{ fontSize: 11, color: 'var(--text-2)' }}>({l.botCount} AI)</span>
                            )}
                          </div>
                        </td>
                        <td>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                            <span className="slot-tag" style={{ color: '#93c5fd' }}>
                              {l.networkKind}
                            </span>
                            <span
                              style={{
                                fontSize: 12,
                                fontWeight: 700,
                                color: l.pingMs >= 0 && l.pingMs < 80 ? '#4ade80' : '#fbbf24'
                              }}
                            >
                              {l.pingMs >= 0 ? `${l.pingMs} ms` : '—'}
                            </span>
                          </div>
                        </td>
                        <td>
                          {mismatch ? (
                            <button className="btn sm danger" onClick={onGoUpdates} title="Sim host hash differs">
                              v{l.version} (Update)
                            </button>
                          ) : (
                            <span style={{ fontSize: 12, color: '#86efac' }}>v{l.version}</span>
                          )}
                        </td>
                        <td style={{ textAlign: 'right' }}>
                          <button
                            className="btn sm primary"
                            disabled={busy || l.inMatch || l.humanCount + l.botCount >= l.maxPlayers}
                            onClick={() => handleJoinClick(l)}
                          >
                            {l.inMatch ? 'In Match' : 'Join'}
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            )}
          </div>

          {/* Direct Invite / Manual Connect */}
          <div className="card">
            <div className="card-title">
              <Link2 size={14} color="var(--gold)" /> Direct Connect / Paste Invite
            </div>
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              <input
                className="input"
                style={{ flex: 2, minWidth: 200 }}
                placeholder="BRA@25.12.34.56:54374 or bra://join/25.12.34.56 or raw IP"
                value={inviteInput}
                onChange={(e) => setInviteInput(e.target.value)}
                onKeyDown={(e) => e.key === 'Enter' && submitDirectInvite()}
              />
              <input
                className="input"
                style={{ width: 130 }}
                type="password"
                placeholder="Password (opt)"
                value={invitePassword}
                onChange={(e) => setInvitePassword(e.target.value)}
              />
              <button className="btn primary" disabled={busy || !inviteInput.trim()} onClick={submitDirectInvite}>
                Connect
              </button>
            </div>
          </div>
        </div>

        {/* Right: Squad Book (Hamachi Direct Peer Probing) */}
        <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          <div className="card-title">
            <UserPlus size={14} color="var(--gold)" /> Squad Book (Hamachi Peers)
          </div>
          <div style={{ fontSize: 11.5, color: 'var(--text-2)', marginTop: -6 }}>
            Saved friend IPs are probed directly over UDP so lobbies appear instantly even when Windows blocks
            Hamachi broadcasts.
          </div>

          <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
            <input
              className="input"
              placeholder="Friend name (e.g. Alex)"
              value={peerName}
              onChange={(e) => setPeerName(e.target.value)}
            />
            <div style={{ display: 'flex', gap: 6 }}>
              <input
                className="input"
                style={{ flex: 1 }}
                placeholder="Hamachi IP (25.x.x.x)"
                value={peerIp}
                onChange={(e) => setPeerIp(e.target.value)}
                onKeyDown={(e) => e.key === 'Enter' && submitAddPeer()}
              />
              <button className="btn sm primary" onClick={submitAddPeer} disabled={!peerIp.trim()}>
                Add
              </button>
            </div>
          </div>

          {network.discoveredHamachiPeers.length > 0 && (
            <div style={{ fontSize: 11, color: '#86efac' }}>
              Auto-detected Hamachi peers: {network.discoveredHamachiPeers.join(', ')}
            </div>
          )}

          <div style={{ display: 'flex', flexDirection: 'column', gap: 6, maxHeight: 280, overflowY: 'auto' }}>
            {squad.length === 0 ? (
              <div style={{ fontSize: 12, color: 'var(--text-2)', padding: '8px 0' }}>
                No saved friends yet. Anyone you host or join is remembered automatically.
              </div>
            ) : (
              squad.map((p) => (
                <div
                  key={p.ip}
                  style={{
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'space-between',
                    gap: 6,
                    background: 'var(--bg-1)',
                    border: '1px solid var(--border)',
                    borderRadius: 7,
                    padding: '7px 9px'
                  }}
                >
                  <div style={{ minWidth: 0 }}>
                    <div style={{ fontWeight: 700, fontSize: 12.5 }}>{p.name}</div>
                    <div style={{ fontSize: 11, color: 'var(--text-2)' }}>
                      {p.ip} · {p.network}
                    </div>
                  </div>
                  <div style={{ display: 'flex', gap: 5 }}>
                    <button className="btn sm" onClick={() => onTestPeer(p.ip)} title="Ping & test lobby port">
                      <Wifi size={12} />
                    </button>
                    <button
                      className="btn sm primary"
                      onClick={() => onJoinLobby({ hostIp: p.ip, lobbyPort: p.port })}
                      title="Direct join friend's lobby"
                    >
                      Join
                    </button>
                    <button className="btn sm danger" onClick={() => onRemoveSquadPeer(p.ip)} title="Remove peer">
                      <Trash2 size={12} />
                    </button>
                  </div>
                </div>
              ))
            )}
          </div>
        </div>
      </div>

      {/* Host Lobby Modal */}
      {showHostModal && (
        <div className="modal-backdrop" onClick={() => setShowHostModal(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 14px 0', fontSize: 16 }}>Create Private Arena Lobby</h3>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 11 }}>
              <label style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                <span style={{ fontSize: 11.5, color: 'var(--text-1)' }}>Lobby Name</span>
                <input className="input" value={hostName} onChange={(e) => setHostName(e.target.value)} />
              </label>

              <div>
                <div style={{ fontSize: 11.5, color: 'var(--text-1)', marginBottom: 5 }}>Match Mode</div>
                <div style={{ display: 'flex', gap: 8 }}>
                  {[1, 2, 3].map((sz) => (
                    <button
                      key={sz}
                      className={`btn ${teamSize === sz ? 'primary' : ''}`}
                      style={{ flex: 1 }}
                      onClick={() => setTeamSize(sz)}
                    >
                      {sz}v{sz}
                    </button>
                  ))}
                </div>
              </div>

              <label style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                <span style={{ fontSize: 11.5, color: 'var(--text-1)' }}>Network Adapter (Hamachi / VPN / LAN)</span>
                <select className="select" value={bindIp} onChange={(e) => setBindIp(e.target.value)}>
                  {network.adapters.map((a) => (
                    <option key={a.ip} value={a.ip}>
                      [{a.kind}] {a.ip} — {a.name}
                    </option>
                  ))}
                  <option value="127.0.0.1">[Localhost] 127.0.0.1 (Local testing only)</option>
                </select>
              </label>

              <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
                <input type="checkbox" checked={blindPick} onChange={(e) => setBlindPick(e.target.checked)} />
                <span>Blind Pick (hide enemy team champion picks until match launch)</span>
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                <span style={{ fontSize: 11.5, color: 'var(--text-1)' }}>Lobby Password (optional)</span>
                <input
                  className="input"
                  type="password"
                  placeholder="Leave blank for open Hamachi lobby"
                  value={hostPassword}
                  onChange={(e) => setHostPassword(e.target.value)}
                />
              </label>

              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 8 }}>
                <button className="btn" onClick={() => setShowHostModal(false)}>
                  Cancel
                </button>
                <button className="btn primary" disabled={busy} onClick={submitHost}>
                  Create &amp; Open Lobby
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Password Prompt Modal */}
      {passwordTarget && (
        <div className="modal-backdrop" onClick={() => setPasswordTarget(null)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <h3 style={{ margin: '0 0 10px 0' }}>Enter Password for {passwordTarget.lobbyName}</h3>
            <input
              className="input"
              style={{ width: '100%', marginBottom: 12 }}
              type="password"
              autoFocus
              value={joinPwd}
              onChange={(e) => setJoinPwd(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  const target = passwordTarget;
                  setPasswordTarget(null);
                  onJoinLobby({ hostIp: target.hostIp, lobbyPort: target.lobbyPort, password: joinPwd });
                }
              }}
            />
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
              <button className="btn" onClick={() => setPasswordTarget(null)}>
                Cancel
              </button>
              <button
                className="btn primary"
                onClick={() => {
                  const target = passwordTarget;
                  setPasswordTarget(null);
                  onJoinLobby({ hostIp: target.hostIp, lobbyPort: target.lobbyPort, password: joinPwd });
                }}
              >
                Join Lobby
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
