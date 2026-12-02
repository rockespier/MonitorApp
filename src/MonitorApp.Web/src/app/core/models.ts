export type MonitorStatus = 'Pending' | 'Up' | 'Down' | 'Paused';

export interface User { email: string; }

export interface Client {
  id: string;
  name: string;
  contact?: string | null;
  notes?: string | null;
  monitorCount: number;
}

export interface ClientRequest { name: string; contact?: string | null; notes?: string | null; }

export interface MonitorSummary {
  id: string;
  clientId: string;
  clientName: string;
  name: string;
  url: string;
  status: MonitorStatus;
  uptime24h: number;
  lastResponseMs: number | null;
  lastCheckedAt: string | null;
}

export interface MonitorDetail extends MonitorSummary {
  intervalMinutes: number;
  timeoutSeconds: number;
  uptime7d: number;
  uptime30d: number;
}

export interface MonitorRequest {
  clientId: string;
  name: string;
  url: string;
  intervalMinutes: number;
  timeoutSeconds: number;
}

export interface ResponseTimePoint { at: string; ms: number; success: boolean; }

export interface Incident {
  id: string;
  startedAt: string;
  endedAt: string | null;
  durationSeconds: number | null;
  cause: string;
}
