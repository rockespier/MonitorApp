import { MonitorStatus } from './models';

export type StatusColor = 'up' | 'down' | 'paused' | 'pending';

export function statusColor(s: MonitorStatus): StatusColor {
  return s.toLowerCase() as StatusColor;
}

/** Mismo formato que las alertas de Telegram: 45s, 3m 20s, 1h 05m, 2d 4h. */
export function formatDuration(seconds: number): string {
  const s = Math.floor(seconds);
  const d = Math.floor(s / 86400);
  const h = Math.floor((s % 86400) / 3600);
  const m = Math.floor((s % 3600) / 60);
  const sec = s % 60;
  const pad = (n: number) => n.toString().padStart(2, '0');
  if (d >= 1) return `${d}d ${h}h`;
  if (h >= 1) return `${h}h ${pad(m)}m`;
  if (m >= 1) return `${m}m ${pad(sec)}s`;
  return `${sec}s`;
}

export function formatUptime(p: number): string {
  return `${p.toFixed(2)}%`;
}

export const STATUS_LABEL: Record<MonitorStatus, string> = {
  Up: 'Activo',
  Down: 'Caído',
  Paused: 'Pausado',
  Pending: 'Pendiente',
};
