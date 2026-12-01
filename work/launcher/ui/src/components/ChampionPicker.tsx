import React, { useMemo, useState } from 'react';
import { Bookmark, Check, RotateCcw, Search, Shuffle, Sparkles, Trash2 } from 'lucide-react';
import { ChampionInfo, SavedLoadout } from '../types';
import { ChampionAvatar } from './ChampionAvatar';

interface Props {
  roster: ChampionInfo[];
  selectedChampion: string;
  selectedRites: string[];
  loadouts: SavedLoadout[];
  disabled?: boolean;
  onChange: (champion: string, rites: string[]) => void;
  onSaveLoadout: (loadout: SavedLoadout) => void;
  onDeleteLoadout: (id: string) => void;
}

export const ChampionPicker: React.FC<Props> = ({
  roster,
  selectedChampion,
  selectedRites,
  loadouts,
  disabled,
  onChange,
  onSaveLoadout,
  onDeleteLoadout
}) => {
  const [roleFilter, setRoleFilter] = useState<string>('All');
  const [search, setSearch] = useState('');
  const [presetName, setPresetName] = useState('');

  const activeChamp = useMemo(
    () => roster.find((c) => c.name.toLowerCase() === selectedChampion.toLowerCase()) || roster[0],
    [roster, selectedChampion]
  );

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return roster.filter((c) => {
      if (roleFilter === 'Custom' && !c.custom) return false;
      if (roleFilter !== 'All' && roleFilter !== 'Custom' && c.role !== roleFilter) return false;
      if (q && !c.name.toLowerCase().includes(q) && !c.title.toLowerCase().includes(q)) return false;
      return true;
    });
  }, [roster, roleFilter, search]);

  const champLoadouts = useMemo(
    () => loadouts.filter((l) => activeChamp && l.champion.toLowerCase() === activeChamp.name.toLowerCase()),
    [loadouts, activeChamp]
  );

  const selectChamp = (c: ChampionInfo) => {
    if (disabled) return;
    onChange(c.name, [...c.default]);
  };

  const toggleRite = (riteType: string) => {
    if (disabled || !activeChamp) return;
    if (selectedRites.includes(riteType)) {
      onChange(activeChamp.name, selectedRites.filter((r) => r !== riteType));
    } else if (selectedRites.length < 5) {
      onChange(activeChamp.name, [...selectedRites, riteType]);
    }
  };

  const pickRandom = () => {
    if (disabled || roster.length === 0) return;
    const stock = roster.filter((c) => !c.custom);
    const pool = stock.length > 0 ? stock : roster;
    const c = pool[Math.floor(Math.random() * pool.length)];
    onChange(c.name, [...c.default]);
  };

  const handleSavePreset = () => {
    if (!activeChamp || !presetName.trim()) return;
    onSaveLoadout({
      id: '',
      champion: activeChamp.name,
      name: presetName.trim(),
      rites: [...selectedRites]
    });
    setPresetName('');
  };

  return (
    <div style={{ display: 'grid', gridTemplateColumns: '1.05fr 1.25fr', gap: 14 }}>
      {/* Left: Champion Grid */}
      <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
          <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
            {['All', 'Melee', 'Ranged', 'Support', 'Custom'].map((role) => (
              <button
                key={role}
                className={`btn sm ${roleFilter === role ? 'primary' : ''}`}
                onClick={() => setRoleFilter(role)}
              >
                {role}
              </button>
            ))}
          </div>
          <button className="btn sm" onClick={pickRandom} disabled={disabled} title="Pick a random champion">
            <Shuffle size={13} /> Random
          </button>
        </div>

        <div style={{ position: 'relative' }}>
          <Search size={14} style={{ position: 'absolute', left: 10, top: 9, color: 'var(--text-2)' }} />
          <input
            className="input"
            style={{ width: '100%', paddingLeft: 30 }}
            placeholder="Search 28 champions + custom..."
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </div>

        <div className="champ-grid">
          {filtered.map((c) => {
            const isSel = activeChamp?.name === c.name;
            return (
              <div
                key={c.name}
                className={`champ-tile ${isSel ? 'selected' : ''}`}
                onClick={() => selectChamp(c)}
                title={c.title ? `${c.name} — ${c.title}` : c.name}
              >
                <ChampionAvatar champion={c} size={44} />
                <div style={{ fontWeight: 700, fontSize: 12, color: isSel ? 'var(--gold-bright)' : 'var(--text-0)' }}>
                  {c.name}
                </div>
                <div style={{ fontSize: 10, color: c.custom ? '#5eead4' : 'var(--text-2)' }}>
                  {c.custom ? 'Custom' : c.role}
                </div>
              </div>
            );
          })}
        </div>
      </div>

      {/* Right: Champion Details + 5-Battlerite Builder */}
      <div className="card" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
        {activeChamp ? (
          <>
            <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
              <ChampionAvatar champion={activeChamp} size={52} />
              <div style={{ flex: 1, minWidth: 0 }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <span style={{ fontSize: 18, fontWeight: 800 }}>{activeChamp.name}</span>
                  <span className="slot-tag">{activeChamp.role}</span>
                  {activeChamp.custom && (
                    <span className="slot-tag" style={{ color: '#5eead4' }}>
                      <Sparkles size={10} style={{ marginRight: 3 }} />
                      Custom
                    </span>
                  )}
                </div>
                <div style={{ fontSize: 12, color: 'var(--gold)', fontWeight: 600 }}>
                  {activeChamp.title || 'Arena Champion'}
                </div>
                {activeChamp.description && (
                  <div
                    style={{
                      fontSize: 11.5,
                      color: 'var(--text-2)',
                      marginTop: 2,
                      display: '-webkit-box',
                      WebkitLineClamp: 2,
                      WebkitBoxOrient: 'vertical',
                      overflow: 'hidden'
                    }}
                    title={activeChamp.description}
                  >
                    {activeChamp.description}
                  </div>
                )}
              </div>
            </div>

            {/* Abilities Strip */}
            {activeChamp.abilities.length > 0 && (
              <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                {activeChamp.abilities.map((ab) => (
                  <div
                    key={ab.slot}
                    title={`${ab.slot}: ${ab.name}\n${ab.description}`}
                    style={{
                      background: 'var(--bg-1)',
                      border: '1px solid var(--border)',
                      borderRadius: 6,
                      padding: '4px 8px',
                      fontSize: 11
                    }}
                  >
                    <span style={{ color: 'var(--gold)', fontWeight: 800, marginRight: 5 }}>{ab.slot}</span>
                    <span style={{ color: 'var(--text-1)' }}>{ab.name}</span>
                  </div>
                ))}
              </div>
            )}

            {/* Battlerites Header + Actions */}
            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 }}>
              <div style={{ fontWeight: 700, fontSize: 12.5 }}>
                Battlerites:{' '}
                <span style={{ color: selectedRites.length === 5 ? '#4ade80' : 'var(--gold)' }}>
                  {selectedRites.length} / 5
                </span>
              </div>
              <div style={{ display: 'flex', gap: 6 }}>
                <button
                  className="btn sm"
                  disabled={disabled}
                  onClick={() => onChange(activeChamp.name, [...activeChamp.default])}
                >
                  <RotateCcw size={12} /> Retail Default
                </button>
                <button
                  className="btn sm"
                  disabled={disabled}
                  onClick={() => onChange(activeChamp.name, [])}
                >
                  Clear
                </button>
              </div>
            </div>

            {activeChamp.battlerites.length === 0 ? (
              <div style={{ color: 'var(--text-2)', fontSize: 12, padding: '12px 0' }}>
                This custom champion does not use retail battlerite cards.
              </div>
            ) : (
              <div className="rite-grid">
                {activeChamp.battlerites.map((rite) => {
                  const picked = selectedRites.includes(rite.type);
                  const isDefault = activeChamp.default.includes(rite.type);
                  const maxed = !picked && selectedRites.length >= 5;
                  return (
                    <div
                      key={rite.type}
                      className={`rite-card ${picked ? 'picked' : ''} ${maxed || disabled ? 'disabled' : ''}`}
                      onClick={() => !maxed && toggleRite(rite.type)}
                      title={rite.description || `${rite.name} (${rite.slot})`}
                    >
                      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 4 }}>
                        <span style={{ fontWeight: 700, fontSize: 12, color: picked ? 'var(--gold-bright)' : 'var(--text-0)' }}>
                          {rite.name}
                          {isDefault ? ' *' : ''}
                        </span>
                        <span className="slot-tag">{rite.slot}</span>
                      </div>
                      <div
                        style={{
                          fontSize: 11,
                          color: 'var(--text-2)',
                          display: '-webkit-box',
                          WebkitLineClamp: 2,
                          WebkitBoxOrient: 'vertical',
                          overflow: 'hidden'
                        }}
                      >
                        {rite.description || rite.category || rite.type}
                      </div>
                    </div>
                  );
                })}
              </div>
            )}

            {/* Saved Loadouts */}
            {activeChamp.battlerites.length > 0 && (
              <div
                style={{
                  borderTop: '1px solid var(--border)',
                  paddingTop: 10,
                  display: 'flex',
                  flexDirection: 'column',
                  gap: 8
                }}
              >
                <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
                  <Bookmark size={13} color="var(--gold)" />
                  <input
                    className="input"
                    style={{ flex: 1 }}
                    placeholder={`Save ${activeChamp.name} loadout preset name...`}
                    value={presetName}
                    onChange={(e) => setPresetName(e.target.value)}
                    onKeyDown={(e) => e.key === 'Enter' && handleSavePreset()}
                  />
                  <button className="btn sm" onClick={handleSavePreset} disabled={!presetName.trim()}>
                    <Check size={12} /> Save
                  </button>
                </div>
                {champLoadouts.length > 0 && (
                  <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                    {champLoadouts.map((l) => (
                      <div
                        key={l.id}
                        style={{
                          display: 'inline-flex',
                          alignItems: 'center',
                          gap: 4,
                          background: 'var(--bg-1)',
                          border: '1px solid var(--border)',
                          borderRadius: 6,
                          padding: '3px 7px',
                          fontSize: 11.5
                        }}
                      >
                        <span
                          style={{ cursor: 'pointer', color: 'var(--gold-bright)', fontWeight: 600 }}
                          onClick={() => !disabled && onChange(activeChamp.name, [...l.rites])}
                        >
                          {l.name} ({l.rites.length})
                        </span>
                        <Trash2
                          size={12}
                          style={{ cursor: 'pointer', color: 'var(--text-2)' }}
                          onClick={() => onDeleteLoadout(l.id)}
                        />
                      </div>
                    ))}
                  </div>
                )}
              </div>
            )}
          </>
        ) : (
          <div style={{ color: 'var(--text-2)' }}>Loading champion roster...</div>
        )}
      </div>
    </div>
  );
};
