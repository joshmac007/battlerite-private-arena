import React, { useState } from 'react';
import { CheckCircle2, Download, ExternalLink, GitBranch, RefreshCw } from 'lucide-react';
import { InstallStatus, LauncherSettings, UpdateCheckResult } from '../types';

interface Props {
  githubUrl: string;
  install: InstallStatus;
  settings: LauncherSettings;
  updateCheck: UpdateCheckResult | null;
  updateProgress: { message: string; percent: number } | null;
  onCheckUpdates: (channel?: string) => Promise<void>;
  onApplyUpdate: () => Promise<void>;
  onChangeChannel: (channel: 'stable' | 'experimental') => Promise<void>;
  onOpenUrl: (url: string) => void;
}

export const UpdatesView: React.FC<Props> = ({
  githubUrl,
  install,
  settings,
  updateCheck,
  updateProgress,
  onCheckUpdates,
  onApplyUpdate,
  onChangeChannel,
  onOpenUrl
}) => {
  const [checking, setChecking] = useState(false);
  const [applying, setApplying] = useState(false);

  const check = async (channel?: string) => {
    setChecking(true);
    try {
      await onCheckUpdates(channel);
    } finally {
      setChecking(false);
    }
  };

  const apply = async () => {
    setApplying(true);
    try {
      await onApplyUpdate();
    } finally {
      setApplying(false);
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16, maxWidth: 880 }}>
      <div className="card" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
        <div>
          <div style={{ fontSize: 18, fontWeight: 800 }}>GitHub Updates &amp; Releases</div>
          <div style={{ fontSize: 12, color: 'var(--text-1)', marginTop: 2 }}>
            Delta updates only download changed host/mod files (~5–15 MB) and never re-copy your 2.5 GB Steam client.
          </div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn" onClick={() => onOpenUrl(`${githubUrl}/releases`)}>
            <ExternalLink size={14} /> Open GitHub Releases
          </button>
          <button className="btn primary" disabled={checking || applying} onClick={() => check()}>
            <RefreshCw size={14} /> {checking ? 'Checking...' : 'Check for Updates'}
          </button>
        </div>
      </div>

      <div className="grid-2">
        <div className="card">
          <div className="card-title">Installed Build</div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 6, fontSize: 12.5 }}>
            <div>
              Launcher Version: <strong style={{ color: 'var(--gold-bright)' }}>v{install.installedVersion}</strong>
            </div>
            <div>
              Sim Host Hash: <code>{install.simBuildHash || 'not installed'}</code>
            </div>
            <div>
              Required Steam Build: <code>25058153</code>{' '}
              <span style={{ color: install.steamBuildMatches ? '#86efac' : '#fca5a5' }}>
                ({install.steamBuild || 'unverified'})
              </span>
            </div>
            <div>
              Repository: <code>joshmac007/battlerite-private-arena</code>
            </div>
          </div>
        </div>

        <div className="card">
          <div className="card-title">
            <GitBranch size={14} color="var(--gold)" /> Release Channel
          </div>
          <div style={{ display: 'flex', gap: 8, marginBottom: 8 }}>
            <button
              className={`btn ${settings.updateChannel === 'stable' ? 'primary' : ''}`}
              style={{ flex: 1 }}
              onClick={async () => {
                await onChangeChannel('stable');
                await check('stable');
              }}
            >
              Stable
            </button>
            <button
              className={`btn ${settings.updateChannel === 'experimental' ? 'primary' : ''}`}
              style={{ flex: 1 }}
              onClick={async () => {
                await onChangeChannel('experimental');
                await check('experimental');
              }}
            >
              Experimental / Nightly
            </button>
          </div>
          <div style={{ fontSize: 11.5, color: 'var(--text-2)' }}>
            Use <strong>Stable</strong> for friend nights. Switch to <strong>Experimental</strong> to test prerelease
            sim fixes or custom champion builds.
          </div>
        </div>
      </div>

      {updateProgress && (
        <div className="card" style={{ borderColor: 'var(--gold)' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 6, fontSize: 12.5 }}>
            <strong>{updateProgress.message}</strong>
            <span>{updateProgress.percent}%</span>
          </div>
          <div className="progress-track">
            <div className="progress-fill" style={{ width: `${updateProgress.percent}%` }} />
          </div>
        </div>
      )}

      {updateCheck && (
        <div className="card">
          <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, marginBottom: 10 }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              {updateCheck.error ? (
                <span style={{ color: '#fca5a5', fontWeight: 700 }}>{updateCheck.error}</span>
              ) : updateCheck.updateAvailable ? (
                <span style={{ color: 'var(--gold-bright)', fontWeight: 800, fontSize: 15 }}>
                  Update Available: v{updateCheck.latestVersion}
                </span>
              ) : (
                <span style={{ color: '#86efac', fontWeight: 700, display: 'flex', alignItems: 'center', gap: 6 }}>
                  <CheckCircle2 size={16} /> You are on the latest {updateCheck.channel} release (v{updateCheck.latestVersion})
                </span>
              )}
            </div>
            {updateCheck.updateAvailable && !updateCheck.error && (
              <button className="btn success" disabled={applying} onClick={apply}>
                <Download size={14} /> {applying ? 'Installing Update...' : `Install v${updateCheck.latestVersion}`}
              </button>
            )}
          </div>

          {updateCheck.releaseNotes && (
            <pre
              style={{
                background: 'var(--bg-1)',
                border: '1px solid var(--border)',
                borderRadius: 8,
                padding: 12,
                whiteSpace: 'pre-wrap',
                fontFamily: 'inherit',
                fontSize: 12.5,
                color: 'var(--text-1)',
                margin: 0
              }}
            >
              {updateCheck.releaseNotes}
            </pre>
          )}
        </div>
      )}
    </div>
  );
};
