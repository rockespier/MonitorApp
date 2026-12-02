import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  Client, ClientRequest, Incident, MonitorDetail, MonitorRequest, MonitorSummary, ResponseTimePoint,
} from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  clients(): Observable<Client[]> { return this.http.get<Client[]>('/api/clients'); }
  createClient(body: ClientRequest): Observable<Client> { return this.http.post<Client>('/api/clients', body); }
  updateClient(id: string, body: ClientRequest): Observable<Client> { return this.http.put<Client>(`/api/clients/${id}`, body); }
  deleteClient(id: string): Observable<void> { return this.http.delete<void>(`/api/clients/${id}`); }

  monitors(): Observable<MonitorSummary[]> { return this.http.get<MonitorSummary[]>('/api/monitors'); }
  monitor(id: string): Observable<MonitorDetail> { return this.http.get<MonitorDetail>(`/api/monitors/${id}`); }
  createMonitor(body: MonitorRequest): Observable<{ id: string }> { return this.http.post<{ id: string }>('/api/monitors', body); }
  updateMonitor(id: string, body: MonitorRequest): Observable<{ id: string }> { return this.http.put<{ id: string }>(`/api/monitors/${id}`, body); }
  deleteMonitor(id: string): Observable<void> { return this.http.delete<void>(`/api/monitors/${id}`); }
  pause(id: string): Observable<unknown> { return this.http.post(`/api/monitors/${id}/pause`, null); }
  resume(id: string): Observable<unknown> { return this.http.post(`/api/monitors/${id}/resume`, null); }

  responseTimes(id: string, hours: number): Observable<ResponseTimePoint[]> {
    return this.http.get<ResponseTimePoint[]>(`/api/monitors/${id}/response-times`, { params: { hours } });
  }

  incidents(id: string): Observable<Incident[]> { return this.http.get<Incident[]>(`/api/monitors/${id}/incidents`); }
}

/** Extrae un mensaje legible de un error HTTP de la API. */
export function apiError(err: unknown): string {
  const e = err as { status?: number; error?: { error?: string; errors?: Record<string, string[]> } };
  if (e?.error?.error) return e.error.error;
  if (e?.error?.errors) return Object.values(e.error.errors).flat().join(' ');
  if (e?.status === 0) return 'Sin conexión con el servidor';
  return 'Ocurrió un error inesperado';
}
