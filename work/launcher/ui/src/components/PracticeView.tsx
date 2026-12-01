import React, { useState } from 'react';
import { Bot, Play, Square } from 'lucide-react';
import { ChampionInfo, SavedLoadout } from '../types';
import { ChampionPicker } from './ChampionPicker';

interface Props {
  roster: ChampionInfo[];
  loadouts: SavedLoadout[];
  matchStatus: { status: string; detail: string } | null;
  onStartPractice: (opts: {
    teamSize: number;
    champion: string;
    rites: string[];
    botChampions: string[];
  }) => Promise<void>;
  onStopMatch: () => Promise<void>;
  onSaveLoadout: (loadout: SavedLoadout) => void;
  onDeleteLoadout: (id: string) => void;
}

export const PracticeView: React.FC<Props> = ({
  roster,
  loadouts,
  matchStatus,
  onStartPractice,
  onStopMatch,
  onSaveLoadout,
  onDeleteLoadout
}) => {
  const defaultChamp = roster.find((c) => c.name === 'Ashka') || roster[0];
  const [teamSize, setTeamSize] = useState(1);
  const [champion, setChampion] = useState(defaultChamp?.name || 'Ashka');
  const [rites, setRites] = useState<string[]>(defaultChamp?.default || []);
  const [botChampions, setBotChampions] = useState<string[]>(['Jade', 'Croak', 'Pearl', 'Raigon', 'Lucie']);
  const [busy, setBusy] = useState(false);

  const botCount = teamSize * 2 - 1;
  const stockChamps = roster.filter((c) => !c.custom);
  const isRunning = matchStatus && (matchStatus.status === 'starting' || matchStatus.status === 'in_match' || matchStatus.status === 'waiting_clients');

  const updateBot = (idx: number, name: string) => {
    const next = [...botChampions];
    next[idx] = name;
    setBotChampions(next);
  };

  const launch = async () => {
    setBusy(true);
    try {
      await onStartPractice({
        teamSize,
        champion,
        rites,
        botChampions: botChampions.slice(0, botCount)
      });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
      <div
        className="card"
        style={{
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          gap: 12,
          flexWrap: 'wrap'
        }}
      >
        <div>
          <div style={{ fontSize: 18, fontWeight: 800, display: 'flex', alignItems: 'center', gap: 8 }}>
            <Bot size={18} color="var(--gold)" /> Solo Practice vs AI Bots
          </div>
          <div style={{ fontSize: 12, color: 'var(--text-1)', marginTop: 2 }}>
            Runs the data-driven sim host locally with host-side AI bots (zero extra game windows needed).
          </div>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          {[1, 2, 3].map((sz) => (
            <button
              key={sz}
              className={`btn sm ${teamSize === sz ? 'primary' : ''}`}
              onClick={() => setTeamSize(sz)}
              disabled={Boolean(isRunning)}
            >
              {sz}v{sz}
            </button>
          ))}
          {isRunning ? (
            <button className="btn danger" onClick={onStopMatch}>
              <Square size={14} /> Stop Match
            </button>
          ) : (
            <button className="btn primary" disabled={busy} onClick={launch}>
              <Play size={14} /> {busy ? 'Starting...' : `Launch ${teamSize}v${teamSize} Practice`}
            </button>
          )}
        </div>
      </div>

      {isRunning && matchStatus && (
        <div className="card" style={{ borderColor: 'var(--gold)', background: 'var(--gold-dim)' }}>
          <strong>Status:</strong> {matchStatus.detail}
        </div>
      )}

      {/* Bot Seat Roster */}
      <div className="card">
        <div className="card-title">AI Bot Lineup</div>
        <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap' }}>
          {Array.from({ length: botCount }).map((_, idx) => {
            const seatIdx = idx + 1;
            const team = (seatIdx % 2) + 1;
            return (
              <div
                key={seatIdx}
                style={{
                  display: 'flex',
                  flexDirection: 'column',
                  gap: 4,
                  minWidth: 165,
                  background: 'var(--bg-1)',
                  padding: '8px 10px',
                  borderRadius: 8,
                  border: '1px solid var(--border)',
                  borderLeft: `3px solid ${team === 1 ? 'var(--team1)' : 'var(--team2)'}`
                }}
              >
                <span style={{ fontSize: 11, color: team === 1 ? 'var(--team1)' : 'var(--team2)', fontWeight: 700 }}>
                  Seat #{seatIdx + 1} · {team === 1 ? 'Ally Bot' : 'Enemy Bot'}
                </span>
                <select
                  className="select"
                  value={botChampions[idx] || 'Jade'}
                  onChange={(e) => updateBot(idx, e.target.value)}
                >
                  {stockChamps.map((c) => (
                    <option key={c.name} value={c.name}>
                      {c.name} ({c.role})
                    </option>
                  ))}
                </select>
              </div>
            );
          })}
        </div>
      </div>

      <ChampionPicker
        roster={roster}
        selectedChampion={champion}
        selectedRites={rites}
        loadouts={loadouts}
        disabled={Boolean(isRunning)}
        onChange={(c, r) => {
          setChampion(c);
          setRites(r);
        }}
        onSaveLoadout={onSaveLoadout}
        onDeleteLoadout={onDeleteLoadout}
      />
    </div>
  );
};
