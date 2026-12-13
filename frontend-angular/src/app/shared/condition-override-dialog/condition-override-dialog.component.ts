import { Component, Inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MaterialModule } from '../material.module';
import { ConditionOverride } from '../../core/services/gradebook.service';

export const CONDITION_LABELS: Record<string, string> = {
  Promoted: 'Promocionado',
  Regularized: 'Regular',
  Failed: 'Libre'
};

export interface ConditionOverrideDialogData {
  studentName: string;
  courseName?: string;
  calculatedStatus: string | null;
  current: ConditionOverride | null;
  history: ConditionOverride[];
}

/** Lo que devuelve el diálogo: status null = quitar la condición asignada y volver a la calculada. */
export interface ConditionOverrideDialogResult {
  status: string | null;
  reason: string;
}

/**
 * Cambio manual de la condición de un alumno (solo Administración), para las excepciones que el
 * cálculo no contempla. La condición calculada no se borra: se muestra al lado y vuelve a regir
 * si se quita la asignada. El motivo es obligatorio y queda en el historial.
 */
@Component({
  selector: 'app-condition-override-dialog',
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule],
  template: `
    <h2 mat-dialog-title>Cambiar condición</h2>
    <mat-dialog-content class="condition-dialog">
      <p><strong>{{ data.studentName }}</strong><span *ngIf="data.courseName"> · {{ data.courseName }}</span></p>
      <p class="muted">
        Condición calculada por las notas: <strong>{{ label(data.calculatedStatus) }}</strong>.
        <ng-container *ngIf="data.current?.status">
          Condición asignada vigente: <strong>{{ label(data.current!.status) }}</strong>.
        </ng-container>
      </p>

      <mat-form-field appearance="outline" class="full">
        <mat-label>Nueva condición</mat-label>
        <mat-select [(ngModel)]="status">
          <mat-option *ngFor="let option of options" [value]="option">{{ label(option) }}</mat-option>
          <mat-option *ngIf="data.current?.status" [value]="CLEAR">Quitar la asignada (volver a la calculada)</mat-option>
        </mat-select>
      </mat-form-field>

      <mat-form-field appearance="outline" class="full">
        <mat-label>Motivo</mat-label>
        <textarea matInput rows="3" maxlength="1000" [(ngModel)]="reason"
          placeholder="Ej.: Resolución de Dirección n.º …, equivalencia aprobada, error de carga"></textarea>
        <mat-hint>Obligatorio. Queda en el historial.</mat-hint>
      </mat-form-field>

      <div class="history" *ngIf="data.history.length">
        <h3>Historial de cambios</h3>
        <ul>
          <li *ngFor="let h of data.history">
            {{ h.createdAt | date:'dd/MM/yyyy HH:mm' }} · {{ h.createdBy || 'Administración' }}:
            <strong>{{ h.status ? label(h.status) : 'volvió a la calculada' }}</strong> — {{ h.reason }}
          </li>
        </ul>
      </div>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="dialogRef.close(null)">Cancelar</button>
      <button mat-raised-button color="primary" type="button" [disabled]="!valid" (click)="confirm()">Guardar</button>
    </mat-dialog-actions>
  `,
  styles: [`
    .condition-dialog { min-width: min(480px, 80vw); }
    .full { width: 100%; margin-top: 8px; }
    .muted { color: var(--mat-sys-on-surface-variant, #666); }
    .history { margin-top: 20px; }
    .history h3 { font-size: 0.95rem; margin: 0 0 4px; }
    .history ul { margin: 0; padding-left: 18px; font-size: 0.85rem; }
    .history li { margin-bottom: 4px; }
  `]
})
export class ConditionOverrideDialogComponent {
  readonly CLEAR = '__clear__';
  readonly options = ['Promoted', 'Regularized', 'Failed'];
  status: string | null = null;
  reason = '';

  constructor(
    public dialogRef: MatDialogRef<ConditionOverrideDialogComponent, ConditionOverrideDialogResult | null>,
    @Inject(MAT_DIALOG_DATA) public data: ConditionOverrideDialogData
  ) {}

  label(status: string | null | undefined): string {
    return status ? (CONDITION_LABELS[status] ?? status) : 'sin calcular (faltan notas)';
  }

  get valid(): boolean {
    return this.status != null && this.reason.trim().length >= 5;
  }

  confirm(): void {
    if (!this.valid) return;
    this.dialogRef.close({ status: this.status === this.CLEAR ? null : this.status, reason: this.reason.trim() });
  }
}
