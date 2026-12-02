import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { Router, RouterLink } from '@angular/router';
import { Observable, switchMap, timer } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ApiService, apiError } from '../../core/api.service';
import { MonitorSummary } from '../../core/models';
import { STATUS_LABEL, formatUptime, statusColor } from '../../core/status';
import { MonitorFormDialog } from '../../shared/monitor-form-dialog';

interface ClientGroup {
  clientName: string;
  monitors: MonitorSummary[];
}

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, DatePipe, MatButtonModule, MatMenuModule],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.scss',
})
export class DashboardPage {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  private readonly router = inject(Router);

  protected readonly monitors = signal<MonitorSummary[] | null>(null);
  protected readonly loadError = signal<string | null>(null);
  protected readonly counts = computed(() => {
    const list = this.monitors() ?? [];
    return {
      up: list.filter(m => m.status === 'Up').length,
      down: list.filter(m => m.status === 'Down').length,
      paused: list.filter(m => m.status === 'Paused').length,
    };
  });
  protected readonly groups = computed<ClientGroup[]>(() => {
    const map = new Map<string, MonitorSummary[]>();
    for (const m of this.monitors() ?? []) map.set(m.clientName, [...(map.get(m.clientName) ?? []), m]);
    return [...map].map(([clientName, monitors]) => ({ clientName, monitors }));
  });

  protected readonly statusColor = statusColor;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly formatUptime = formatUptime;

  constructor() {
    // Refresco automático cada 30 s
    timer(0, 30_000)
      .pipe(switchMap(() => this.api.monitors()), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe({
        next: list => {
          this.monitors.set(list);
          this.loadError.set(null);
        },
        error: err => this.loadError.set(apiError(err)),
      });
  }

  private reload() {
    this.api.monitors().subscribe(list => this.monitors.set(list));
  }

  open(m: MonitorSummary) {
    this.router.navigate(['/monitors', m.id]);
  }

  create() {
    this.api.clients().subscribe(clients =>
      this.dialog.open(MonitorFormDialog, { data: { clients } }).afterClosed().subscribe(ok => ok && this.reload()),
    );
  }

  edit(m: MonitorSummary) {
    this.api.clients().subscribe(clients =>
      this.api.monitor(m.id).subscribe(monitor =>
        this.dialog.open(MonitorFormDialog, { data: { clients, monitor } }).afterClosed().subscribe(ok => ok && this.reload()),
      ),
    );
  }

  togglePause(m: MonitorSummary) {
    this.run(m.status === 'Paused' ? this.api.resume(m.id) : this.api.pause(m.id),
      m.status === 'Paused' ? 'Monitor reanudado' : 'Monitor pausado');
  }

  remove(m: MonitorSummary) {
    if (!confirm(`¿Eliminar el monitor "${m.name}" y todo su historial?`)) return;
    this.run(this.api.deleteMonitor(m.id), 'Monitor eliminado');
  }

  private run(req: Observable<unknown>, ok: string) {
    req.subscribe({
      next: () => {
        this.snack.open(ok, undefined, { duration: 2500 });
        this.reload();
      },
      error: err => this.snack.open(apiError(err), 'Cerrar'),
    });
  }
}
