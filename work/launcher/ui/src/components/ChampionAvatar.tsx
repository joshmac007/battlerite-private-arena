import React from 'react';
import { ChampionInfo } from '../types';

const PALETTES: Record<string, [string, string]> = {
  Alysia: ['#38bdf8', '#1d4ed8'],
  Ashka: ['#f97316', '#b91c1c'],
  Bakko: ['#f59e0b', '#92400e'],
  Blossom: ['#4ade80', '#15803d'],
  Croak: ['#84cc16', '#365314'],
  Destiny: ['#22d3ee', '#0e7490'],
  Ezmo: ['#c084fc', '#6b21a8'],
  Freya: ['#60a5fa', '#1e40af'],
  Iva: ['#fbbf24', '#78350f'],
  Jade: ['#a78bfa', '#4c1d95'],
  Jamila: ['#f43f5e', '#881337'],
  Jumong: ['#2dd4bf', '#115e59'],
  Lucie: ['#34d399', '#065f46'],
  Oldur: ['#fbbf24', '#0f766e'],
  Pearl: ['#38bdf8', '#0369a1'],
  Pestilus: ['#a3e635', '#4d7c0f'],
  Poloma: ['#818cf8', '#3730a3'],
  Raigon: ['#fb923c', '#9a3412'],
  Rook: ['#f87171', '#7f1d1d'],
  'Ruh Kaan': ['#e879f9', '#581c87'],
  'Shen Rao': ['#67e8f9', '#1e3a8a'],
  Shifu: ['#facc15', '#854d0e'],
  Sirius: ['#fde047', '#a16207'],
  Taya: ['#fb7185', '#9f1239'],
  Thorn: ['#4ade80', '#14532d'],
  Ulric: ['#fcd34d', '#b45309'],
  Varesh: ['#a855f7', '#3b0764'],
  Zander: ['#f472b6', '#831843'],
  Illaoi: ['#2dd4bf', '#134e4a']
};

function initials(name: string): string {
  if (!name) return '?';
  const parts = name.trim().split(/\s+/);
  if (parts.length >= 2) return (parts[0][0] + parts[1][0]).toUpperCase();
  return name.slice(0, 2).toUpperCase();
}

export const ChampionAvatar: React.FC<{
  champion?: ChampionInfo;
  name?: string;
  size?: number;
}> = ({ champion, name, size = 40 }) => {
  const displayName = champion?.name || name || '';
  if (displayName === 'Hidden') {
    return (
      <div
        className="champ-avatar"
        style={{
          width: size,
          height: size,
          background: 'linear-gradient(135deg, #334155, #0f172a)',
          fontSize: Math.round(size * 0.42),
          color: '#94a3b8'
        }}
      >
        ?
      </div>
    );
  }
  const [c1, c2] = PALETTES[displayName] || ['#64748b', '#1e293b'];
  return (
    <div
      className="champ-avatar"
      style={{
        width: size,
        height: size,
        background: `linear-gradient(135deg, ${c1}, ${c2})`,
        fontSize: Math.round(size * 0.36)
      }}
      title={displayName}
    >
      {champion?.portraitDataUrl ? (
        <img src={champion.portraitDataUrl} alt={displayName} />
      ) : (
        <span>{initials(displayName)}</span>
      )}
    </div>
  );
};
