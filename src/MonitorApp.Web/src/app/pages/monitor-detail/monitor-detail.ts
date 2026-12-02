import { Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { forkJoin, switchMap, timer } from 'rxjs';
import { ChartConfiguration } from 'chart.js';
import { BaseChartDirective, provideCharts, withDefaultRegisterables } from 'ng2-charts';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { ApiService, apiError } from '../../core/api.service';
import { Incident, MonitorDetail, ResponseTimePoint } from '../../core/models';
import { STATUS_LABEL, formatDuration, formatUptime, statusColor } from '../../core/status';

const RANGES = [
  { label: '24 h', hours: 24 },
  { label: '7 días', hours: 168 },
  { label: '30 días', hours: 720 },
];

@Component({
  selector: 'app-monitor-detail',
  imports: [RouterLink, DatePipe, BaseChartDirective, MatButtonToggleModule],
  providers: [provideCharts(withDefaultRegisterables())],
  templateUrl: './monitor-detail.html',
  styleUrl: './monitor-detail.scss',
})
export class MonitorDetailPage {
  /** Parámetro de ruta :id */
  readonly id = input.required<string>();

  private readonly api = inject(ApiService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly ranges = RANGES;
  protected readonly hours = signal(24);
  protected readonly monitor = signal<MonitorDetail | null>(null);
  protected readonly incidents = signal<Incident[]>([]);
  protected readonly points = signal<ResponseTimePoint[]>([]);
  protected readonly error = signal<string | null>(null);

  protected readonly statusColor = statusColor;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly formatUptime = formatUptime;
  protected readonly formatDuration = formatDuration;

  protected readonly chartData = computed<ChartConfiguration<'line'>['data']>(() => {
    const pts = this.points();
    const longRange = this.hours() > 24;
    return {
      labels: pts.map(p => new Date(p.at).toLocaleString('es', longRange
        ? { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }
        : { hour: '2-digit', minute: '2-digit' })),
      datasets: [{
        data: pts.map(p => p.ms),
        label: 'Respuesta (ms)',
        borderColor: '#1a73e8',
        backgroundColor: 'rgba(26,115,232,0.08)',
        fill: true,
        tension: 0.25,
        pointRadius: pts.map(p => (p.success ? 0 : 4)),
        pointBackgroundColor: pts.map(p => (p.success ? '#1a73e8' : '#d93025')),
        borderWidth: 1.5,
      }],
    };
  });

  protected readonly chartOptions: ChartConfiguration<'line'>['options'] = {
    responsive: true,
    maintainAspectRatio: false,
    animation: false,
    plugins: { legend: { display: false } },
    scales: {
      x: { ticks: { maxTicksLimit: 8, autoSkip: true }, grid: { display: false } },
      y: { beginAtZero: true, title: { display: true, text: 'ms' } },
    },
  };

  constructor() {
    // Recarga al cambiar de monitor o rango, y cada 30 s
    effect(onCleanup => {
      const id = this.id();
      const hours = this.hours();
      const sub = timer(0, 30_000)
        .pipe(
          switchMap(() => forkJoin({
            monitor: this.api.monitor(id),
            incidents: this.api.incidents(id),
            points: this.api.responseTimes(id, hours),
          })),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe({
          next: r => {
            this.monitor.set(r.monitor);
            this.incidents.set(r.incidents);
            this.points.set(r.points);
            this.error.set(null);
          },
          error: err => this.error.set(err.status === 404 ? 'El monitor no existe' : apiError(err)),
        });
      onCleanup(() => sub.unsubscribe());
    });
  }

  ongoingSeconds(i: Incident): number {
    return (Date.now() - new Date(i.startedAt).getTime()) / 1000;
  }
}
