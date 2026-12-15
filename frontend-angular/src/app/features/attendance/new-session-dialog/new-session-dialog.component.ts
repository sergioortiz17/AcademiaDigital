import { Component, Inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatCalendarCellClassFunction } from '@angular/material/datepicker';
import { MaterialModule } from '../../../shared/material.module';
import { AttendanceScope, CreateAttendanceSessionRequest } from '../../../core/services/attendance.service';

export interface NewSessionDialogData {
  courseSectionId: number;
  defaultDate?: Date;
  /** Inicio de la asignación del docente (AAAA-MM-DD): no se cargan días anteriores. */
  assignmentStartedOn?: string;
  /** Administración carga cualquier día pasado del ciclo; el docente, solo las últimas 48 horas. */
  administration?: boolean;
  /** Ciclo lectivo de la comisión: las fechas tienen que ser de ese año. */
  academicYear?: number;
  /** Días que ya tienen clase de día completo (AAAA-MM-DD): no se repiten. */
  existingFullDays?: string[];
}

/**
 * Crea uno o varios días de clase a la vez (se tocan las fechas en el calendario). Cada día
 * aparece como columna para todos los alumnos. Devuelve un pedido por fecha.
 */
@Component({
  selector: 'app-new-session-dialog',
  templateUrl: './new-session-dialog.component.html',
  styleUrls: ['./new-session-dialog.component.scss'],
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule]
})
export class NewSessionDialogComponent {
  /** Fechas elegidas (AAAA-MM-DD), ordenadas. */
  selectedDates: string[] = [];
  /** Solo hora cátedra: la opción «Día completo» se quitó del formulario. */
  readonly scope: AttendanceScope = 'ClassHour';
  startTime = '';
  endTime = '';
  units = 1;

  maxDate: Date;
  minDate: Date;
  startAt: Date;
  private readonly existing: Set<string>;

  constructor(
    public dialogRef: MatDialogRef<NewSessionDialogComponent, CreateAttendanceSessionRequest[] | null>,
    @Inject(MAT_DIALOG_DATA) public data: NewSessionDialogData
  ) {
    const today = startOfDay(new Date());
    const year = data.academicYear ?? today.getFullYear();
    const yearEnd = new Date(year, 11, 31);
    this.maxDate = yearEnd < today ? yearEnd : today;
    const assignmentStart = data.assignmentStartedOn ? startOfDay(new Date(data.assignmentStartedOn + 'T00:00:00')) : null;
    const floor = data.administration
      ? new Date(year, 0, 1)
      : new Date(today.getFullYear(), today.getMonth(), today.getDate() - 2);
    this.minDate = assignmentStart && assignmentStart > floor ? assignmentStart : floor;
    this.existing = new Set(data.existingFullDays ?? []);
    this.startAt = data.defaultDate ?? this.maxDate;
    // El docente arranca con hoy elegido; Administración elige las fechas desde cero.
    const first = toDateOnly(today);
    if (!data.administration && this.isAllowed(first)) this.selectedDates = [first];
  }

  get rangeHint(): string {
    return this.data.administration
      ? 'Toque varias fechas del ciclo para crearlas juntas.'
      : 'Toque varias fechas para crearlas juntas (hasta 48 horas después de la clase).';
  }

  /** Fechas que se pueden tocar en el calendario. */
  readonly dateFilter = (date: Date | null): boolean => !!date && this.isAllowed(toDateOnly(date));

  /** Las fechas elegidas se pintan en el calendario. */
  readonly dateClass: MatCalendarCellClassFunction<Date> = (date, view) =>
    view === 'month' && this.selectedDates.includes(toDateOnly(date)) ? 'day--picked' : '';

  private isAllowed(day: string): boolean {
    const date = startOfDay(new Date(day + 'T00:00:00'));
    if (date < this.minDate || date > this.maxDate) return false;
    return !this.existing.has(day);
  }

  toggleDate(date: Date | null): void {
    if (!date) return;
    const day = toDateOnly(date);
    this.selectedDates = this.selectedDates.includes(day)
      ? this.selectedDates.filter(d => d !== day)
      : [...this.selectedDates, day].sort();
  }

  removeDate(day: string): void {
    this.selectedDates = this.selectedDates.filter(d => d !== day);
  }

  label(day: string): string {
    return new Date(day + 'T00:00:00').toLocaleDateString('es-AR', { weekday: 'short', day: '2-digit', month: '2-digit' });
  }

  get isValid(): boolean {
    if (this.selectedDates.length === 0) return false;
    if (this.scope === 'ClassHour') return !!this.startTime && !!this.endTime && this.startTime < this.endTime;
    return true;
  }

  cancel(): void {
    this.dialogRef.close(null);
  }

  confirm(): void {
    if (!this.isValid) return;
    this.dialogRef.close(this.selectedDates.map(day => ({
      courseSectionId: this.data.courseSectionId,
      sessionDate: day,
      scope: this.scope,
      units: this.scope === 'ClassHour' ? this.units : 1,
      startTime: this.scope === 'ClassHour' ? `${this.startTime}:00` : null,
      endTime: this.scope === 'ClassHour' ? `${this.endTime}:00` : null
    })));
  }
}

function startOfDay(date: Date): Date {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate());
}

function toDateOnly(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}
