import React, { useEffect, useRef, useState } from 'react';
import {
  Bot,
  CheckCircle2,
  Copy,
  Crown,
  Eye,
  EyeOff,
  LogOut,
  Play,
  Send,
  Shuffle,
  Square,
  UserX
} from 'lucide-react';
import { ChampionInfo, LobbySeat, LobbyState, SavedLoadout } from '../types';
import { ChampionAvatar } from './ChampionAvatar';
import { ChampionPicker } from './ChampionPicker';

interface Props {
  lobby: LobbyState;
  roster: ChampionInfo[];
  loadouts: SavedLoadout[];
  onPickChampion: (champion: string, rites: string[]) => void;
  onToggleReady: (ready: boolean) => void;
  onClaimSeat: (seatIndex: number) => void;
  onSetBot: (seatIndex: number, add: boolean, champion?: string) => void;
  onShuffleTeams: () => void;
  onSetBlindPick: (blindPick: boolean) => void;
  onKickPlayer: (playerId: string) => void;
  onSendChat: (text: string) => void;
  onStartMatch: () => Promise<void>;
  onStopMatch: () => Promise<void>;
  onLeaveLobby: () => void;
  onCopyText: (text: string, label: string) => void;
  onSaveLoadout: (loadout: SavedLoadout) => void;
  onDeleteLoadout: (id: string) => void;
}

export const LobbyView: React.FC<Props> = ({
  lobby,
  roster,
  loadouts,
  onPickChampion,
  onToggleReady,
  onClaimSeat,
  onSetBot,
  onShuffleTeams,
  onSetBlindPick,
  onKickPlayer,
  onSendChat,
  onStartMatch,
  onStopMatch,
  onLeaveLobby,
  onCopyText,
  onSaveLoadout,
  onDeleteLoadout
}) => {
  const [chatText, setChatText] = useState('');
  const [starting, setStarting] = useState(false);
  const chatEndRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    chatEndRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [lobby.chat.length]);

  const selfSeat = lobby.seats.find((s) => s.playerId === lobby.selfPlayerId);
  const team1Seats = lobby.seats.filter((s) => s.team === 1).sort((a, b) => a.seatIndex - b.seatIndex);
  const team2Seats = lobby.seats.filter((s) => s.team === 2).sort((a, b) => a.seatIndex - b.seatIndex);
  const allFilled = lobby.seats.every((s) => s.occupiedBy !== 'empty');
  const allReady = allFilled && lobby.seats.every((s) => s.occupiedBy === 'bot' || s.ready);
  const isLocked = lobby.status !== 'lobby';

  const findChamp = (name: string) => roster.find((c) => c.name.toLowerCase() === name.toLowerCase());

  const handleChatSend = () => {
    if (!chatText.trim()) return;
    onSendChat(chatText.trim());
    setChatText('');
  };

  const handleStart = async () => {
    setStarting(true);
    try {
      await onStartMatch();
    } finally {
      setStarting(false);
    }
  };

  const renderSeat = (seat: LobbySeat) => {
    const isSelf = seat.playerId === lobby.selfPlayerId;
    const champ = findChamp(seat.champion);
    const teamClass = seat.team === 1 ? 'team1' : 'team2';

    if (seat.occupiedBy === 'empty') {
      return (
        <div
          key={seat.seatIndex}
          className={`seat-card ${teamClass} empty`}
          onClick={() => !isLocked && onClaimSeat(seat.seatIndex)}
          title="Click to switch into this seat"
        >
          <div className="champ-avatar" style={{ background: 'var(--bg-2)', color: 'var(--text-2)' }}>
            +
          </div>
          <div style={{ flex: 1 }}>
            <div style={{ fontWeight: 700, color: 'var(--text-1)' }}>Open Seat #{seat.seatIndex + 1}</div>
            <div style={{ fontSize: 11, color: 'var(--text-2)' }}>Click to move here</div>
          </div>
          {lobby.isHost && !isLocked && (
            <button
              className="btn sm"
              onClick={(e) => {
                e.stopPropagation();
                onSetBot(seat.seatIndex, true);
              }}
            >
              <Bot size={12} /> + AI Bot
            </button>
          )}
        </div>
      );
    }

    return (
      <div
        key={seat.seatIndex}
        className={`seat-card ${teamClass} ${isSelf ? 'self' : ''} ${seat.ready ? 'ready' : ''}`}
      >
        <ChampionAvatar champion={champ} name={seat.champion} size={42} />
        <div style={{ flex: 1, minWidth: 0 }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
            {seat.isHost && <Crown size={13} color="var(--gold)" />}
            {seat.occupiedBy === 'bot' && <Bot size={13} color="#93c5fd" />}
            <span style={{ fontWeight: 700, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
              {seat.playerName}
              {isSelf ? ' (You)' : ''}
            </span>
          </div>
          <div style={{ fontSize: 11.5, color: 'var(--text-1)' }}>
            <strong>{seat.champion || 'Choosing...'}</strong>
            {seat.champion !== 'Hidden' && seat.rites.length > 0 && (
              <span style={{ color: 'var(--text-2)' }}> · {seat.rites.length} rites</span>
            )}
          </div>
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          {seat.ready ? (
            <span className="pill ok" style={{ cursor: 'default', padding: '3px 8px' }}>
              <CheckCircle2 size={12} /> Ready
            </span>
          ) : (
            <span style={{ fontSize: 11, color: 'var(--text-2)' }}>Picking</span>
          )}

          {lobby.isHost && !isLocked && seat.occupiedBy === 'bot' && (
            <button className="btn sm danger" onClick={() => onSetBot(seat.seatIndex, false)} title="Remove AI Bot">
              <UserX size={12} />
            </button>
          )}
          {lobby.isHost && !isLocked && seat.occupiedBy === 'human' && !seat.isHost && (
            <button className="btn sm danger" onClick={() => onKickPlayer(seat.playerId)} title="Kick player">
              <UserX size={12} />
            </button>
          )}
        </div>
      </div>
    );
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
      {/* Lobby Header */}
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
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <span style={{ fontSize: 17, fontWeight: 800 }}>{lobby.lobbyName}</span>
            <span className="slot-tag">
              {lobby.teamSize}v{lobby.teamSize}
            </span>
            <span className="slot-tag" style={{ color: lobby.blindPick ? '#f472b6' : '#86efac' }}>
              {lobby.blindPick ? 'Blind Pick' : 'Open Pick'}
            </span>
          </div>
          <div style={{ fontSize: 12, color: 'var(--text-2)', marginTop: 2 }}>
            Invite: <code style={{ color: 'var(--gold-bright)' }}>{lobby.inviteCode}</code> · Status:{' '}
            <strong style={{ color: 'var(--text-0)' }}>{lobby.statusDetail}</strong>
          </div>
        </div>

        <div style={{ display: 'flex', gap: 7, flexWrap: 'wrap' }}>
          <button className="btn sm" onClick={() => onCopyText(lobby.inviteCode, 'Invite code')}>
            <Copy size={13} /> Copy Invite
          </button>
          <button
            className="btn sm"
            onClick={() => onCopyText(`bra://join/${lobby.hostIp}:${lobby.lobbyPort}`, 'Discord join link')}
          >
            <Copy size={13} /> Discord Link
          </button>
          {lobby.isHost && !isLocked && (
            <>
              <button className="btn sm" onClick={onShuffleTeams}>
                <Shuffle size={13} /> Shuffle
              </button>
              <button className="btn sm" onClick={() => onSetBlindPick(!lobby.blindPick)}>
                {lobby.blindPick ? <Eye size={13} /> : <EyeOff size={13} />}
                {lobby.blindPick ? 'Open Pick' : 'Blind Pick'}
              </button>
            </>
          )}
          <button className="btn sm danger" onClick={onLeaveLobby}>
            <LogOut size={13} /> {lobby.isHost ? 'Close Lobby' : 'Leave'}
          </button>
        </div>
      </div>

      {/* Match Starting / Running Status Banner */}
      {isLocked && (
        <div
          className="card"
          style={{
            borderColor: 'var(--gold)',
            background: 'rgba(240, 179, 74, 0.12)',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 12
          }}
        >
          <div>
            <div style={{ fontWeight: 800, color: 'var(--gold-bright)', fontSize: 14 }}>
              {lobby.status === 'starting' ? 'Launching Private Arena Server...' : 'Match In Progress'}
            </div>
            <div style={{ fontSize: 12, color: 'var(--text-1)', marginTop: 2 }}>{lobby.statusDetail}</div>
          </div>
          {lobby.isHost && (
            <button className="btn danger" onClick={onStopMatch}>
              <Square size={13} /> End Match &amp; Return to Lobby
            </button>
          )}
        </div>
      )}

      {/* Teams + Lobby Chat */}
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 300px', gap: 12 }}>
        <div className="card" style={{ borderTop: '2px solid var(--team1)' }}>
          <div className="card-title" style={{ color: 'var(--team1)' }}>
            Team 1 (Blue)
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>{team1Seats.map(renderSeat)}</div>
        </div>

        <div className="card" style={{ borderTop: '2px solid var(--team2)' }}>
          <div className="card-title" style={{ color: 'var(--team2)' }}>
            Team 2 (Red)
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>{team2Seats.map(renderSeat)}</div>
        </div>

        {/* Lobby Chat */}
        <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
          <div className="card-title" style={{ marginBottom: 4 }}>
            Lobby Chat
          </div>
          <div className="chat-box">
            {lobby.chat.map((m) => (
              <div key={m.id} style={{ color: m.system ? 'var(--text-2)' : 'var(--text-0)' }}>
                {!m.system && <strong style={{ color: 'var(--gold)' }}>{m.sender}: </strong>}
                <span>{m.text}</span>
              </div>
            ))}
            <div ref={chatEndRef} />
          </div>
          <div style={{ display: 'flex', gap: 6 }}>
            <input
              className="input"
              style={{ flex: 1 }}
              placeholder="Chat with lobby..."
              value={chatText}
              onChange={(e) => setChatText(e.target.value)}
              onKeyDown={(e) => e.key === 'Enter' && handleChatSend()}
            />
            <button className="btn sm" onClick={handleChatSend}>
              <Send size={13} />
            </button>
          </div>
        </div>
      </div>

      {/* Action Footer: Ready + Start Match */}
      <div
        className="card"
        style={{
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          gap: 12,
          padding: '12px 16px'
        }}
      >
        <div style={{ fontSize: 12.5, color: 'var(--text-1)' }}>
          {!allFilled
            ? 'Waiting for all seats to be filled (friends can join, or Host can add AI Bots).'
            : allReady
            ? 'Everyone is ready! Host can launch the Arena match now.'
            : 'Pick your champion and up to 5 battlerites below, then click Ready.'}
        </div>
        <div style={{ display: 'flex', gap: 10 }}>
          {selfSeat && (
            <button
              className={`btn ${selfSeat.ready ? 'success' : 'primary'}`}
              disabled={isLocked || !selfSeat.champion}
              onClick={() => onToggleReady(!selfSeat.ready)}
            >
              <CheckCircle2 size={15} /> {selfSeat.ready ? 'Ready! (Click to Unready)' : 'Lock In & Ready'}
            </button>
          )}
          {lobby.isHost && (
            <button
              className="btn primary"
              disabled={isLocked || starting || !allFilled}
              onClick={handleStart}
              title={!allReady ? 'Starts even if a player has not clicked Ready' : 'Launch match'}
            >
              <Play size={15} /> {starting ? 'Starting...' : 'Start Match'}
            </button>
          )}
        </div>
      </div>

      {/* Visual Champion & Battlerite Picker */}
      {selfSeat && (
        <ChampionPicker
          roster={roster}
          selectedChampion={selfSeat.champion}
          selectedRites={selfSeat.rites}
          loadouts={loadouts}
          disabled={isLocked}
          onChange={onPickChampion}
          onSaveLoadout={onSaveLoadout}
          onDeleteLoadout={onDeleteLoadout}
        />
      )}
    </div>
  );
};
