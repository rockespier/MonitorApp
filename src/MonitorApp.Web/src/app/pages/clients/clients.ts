import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ApiService, apiError } from '../../core/api.service';
import { Client } from '../../core/models';

@Component({
  selector: 'app-clients',
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  templateUrl: './clients.html',
  styleUrl: './clients.scss',
})
export class ClientsPage {
  private readonly api = inject(ApiService);
  private readonly snack = inject(MatSnackBar);

  protected readonly clients = signal<Client[] | null>(null);
  /** null = formulario cerrado; '' = nuevo; id = editando */
  protected readonly editingId = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(200)]],
    contact: ['', Validators.maxLength(300)],
    notes: ['', Validators.maxLength(4000)],
  });

  constructor() {
    this.load();
  }

  private load() {
    this.api.clients().subscribe({
      next: c => this.clients.set(c),
      error: err => this.error.set(apiError(err)),
    });
  }

  startNew() {
    this.form.reset();
    this.error.set(null);
    this.editingId.set('');
  }

  startEdit(c: Client) {
    this.form.reset({ name: c.name, contact: c.contact ?? '', notes: c.notes ?? '' });
    this.error.set(null);
    this.editingId.set(c.id);
  }

  cancel() {
    this.editingId.set(null);
  }

  save() {
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const body = { name: v.name.trim(), contact: v.contact.trim() || null, notes: v.notes.trim() || null };
    const id = this.editingId();
    (id ? this.api.updateClient(id, body) : this.api.createClient(body)).subscribe({
      next: () => {
        this.editingId.set(null);
        this.snack.open(id ? 'Cliente actualizado' : 'Cliente creado', undefined, { duration: 2500 });
        this.load();
      },
      error: err => this.error.set(apiError(err)),
    });
  }

  remove(c: Client) {
    if (!confirm(`¿Eliminar el cliente "${c.name}"?`)) return;
    this.api.deleteClient(c.id).subscribe({
      next: () => {
        this.snack.open('Cliente eliminado', undefined, { duration: 2500 });
        this.load();
      },
      error: err => this.snack.open(apiError(err), 'Cerrar'),
    });
  }
}
