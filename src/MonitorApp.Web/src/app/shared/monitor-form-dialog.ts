import { Component, inject, signal } from '@angular/core';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ApiService, apiError } from '../core/api.service';
import { Client, MonitorDetail, MonitorRequest } from '../core/models';

export interface MonitorFormData {
  clients: Client[];
  monitor?: MonitorDetail;
}

const httpUrl = (c: AbstractControl): ValidationErrors | null => {
  try {
    const u = new URL(String(c.value).trim());
    return u.protocol === 'http:' || u.protocol === 'https:' ? null : { url: true };
  } catch {
    return { url: true };
  }
};

@Component({
  selector: 'app-monitor-form-dialog',
  imports: [ReactiveFormsModule, MatDialogModule, MatButtonModule, MatFormFieldModule, MatInputModule, MatSelectModule],
  template: `
    <h2 mat-dialog-title>{{ data.monitor ? 'Editar monitor' : 'Nuevo monitor' }}</h2>
    <form [formGroup]="form" (ngSubmit)="save()">
      <mat-dialog-content>
        <mat-form-field class="full-width">
          <mat-label>Cliente</mat-label>
          <mat-select formControlName="clientId">
            @for (c of data.clients; track c.id) {
              <mat-option [value]="c.id">{{ c.name }}</mat-option>
            }
          </mat-select>
          @if (!data.clients.length) {
            <mat-hint>Primero crea un cliente en la pestaña Clientes</mat-hint>
          }
        </mat-form-field>
        <mat-form-field class="full-width">
          <mat-label>Nombre</mat-label>
          <input matInput formControlName="name" placeholder="Web principal" />
        </mat-form-field>
        <mat-form-field class="full-width">
          <mat-label>URL</mat-label>
          <input matInput formControlName="url" placeholder="https://cliente.com" />
          @if (form.controls.url.hasError('url')) {
            <mat-error>Debe empezar con http:// o https://</mat-error>
          }
        </mat-form-field>
        <div class="row">
          <mat-form-field>
            <mat-label>Intervalo (min)</mat-label>
            <input matInput type="number" formControlName="intervalMinutes" min="1" max="1440" />
            <mat-error>Entre 1 y 1440</mat-error>
          </mat-form-field>
          <mat-form-field>
            <mat-label>Timeout (s)</mat-label>
            <input matInput type="number" formControlName="timeoutSeconds" min="1" max="60" />
            <mat-error>Entre 1 y 60</mat-error>
          </mat-form-field>
        </div>
        @if (error()) {
          <p class="error-text" role="alert">{{ error() }}</p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>Cancelar</button>
        <button mat-flat-button type="submit" [disabled]="form.invalid || busy()">Guardar</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: `
    mat-dialog-content { min-width: min(480px, 80vw); }
    .row { display: flex; gap: 12px; }
    .row mat-form-field { flex: 1; }
  `,
})
export class MonitorFormDialog {
  protected readonly data = inject<MonitorFormData>(MAT_DIALOG_DATA);
  private readonly ref = inject(MatDialogRef<MonitorFormDialog>);
  private readonly api = inject(ApiService);

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    clientId: [this.data.monitor?.clientId ?? this.data.clients[0]?.id ?? '', Validators.required],
    name: [this.data.monitor?.name ?? '', [Validators.required, Validators.maxLength(200)]],
    url: [this.data.monitor?.url ?? 'https://', [Validators.required, Validators.maxLength(2048), httpUrl]],
    intervalMinutes: [this.data.monitor?.intervalMinutes ?? 5, [Validators.required, Validators.min(1), Validators.max(1440)]],
    timeoutSeconds: [this.data.monitor?.timeoutSeconds ?? 30, [Validators.required, Validators.min(1), Validators.max(60)]],
  });

  save() {
    if (this.form.invalid) return;
    const body: MonitorRequest = { ...this.form.getRawValue(), url: this.form.controls.url.value.trim() };
    if (body.timeoutSeconds >= body.intervalMinutes * 60) {
      this.error.set('El timeout debe ser menor que el intervalo');
      return;
    }
    this.busy.set(true);
    const req = this.data.monitor ? this.api.updateMonitor(this.data.monitor.id, body) : this.api.createMonitor(body);
    req.subscribe({
      next: () => this.ref.close(true),
      error: err => {
        this.busy.set(false);
        this.error.set(apiError(err));
      },
    });
  }
}
