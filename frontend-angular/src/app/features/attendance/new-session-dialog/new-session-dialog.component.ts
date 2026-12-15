import { ChangeDetectorRef, Component, Inject, ViewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatCalendar, MatCalendarCellClassFunction } from '@angular/material/datepicker';
import { catchError, map, of } from 'rxjs';
import { CalendarService } from '../../../core/services/calendar.service';
import { MaterialModule } from '../../../shared/material.module';
import { AttendanceScope, CourseSchedule, CreateAttendanceSessionRequest, ScheduleBlock } from '../../../core/services/attendance.service';
import { blocksOn, hhmm, scheduleSummary } from '../../../core/utils/class-schedule';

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
  /** Días y horarios fijos de la materia: esas fechas toman su horario solas. */
  schedule?: CourseSchedule | null;
  /** Clases ya creadas («AAAA-MM-DD HH:MM»): no se vuelven a proponer. */
  existingClasses?: string[];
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
  readonly scheduleText: string;
  /** Aviso sobre los días del mes: feriados salteados, o que no queda ninguno por crear. */
  monthNote = '';

  @ViewChild(MatCalendar) private readonly calendar?: MatCalendar<Date>;

  maxDate: Date;
  minDate: Date;
  startAt: Date;
  private readonly existing: Set<string>;
  private readonly existingClasses: Set<string>;

  constructor(
    public dialogRef: MatDialogRef<NewSessionDialogComponent, CreateAttendanceSessionRequest[] | null>,
    @Inject(MAT_DIALOG_DATA) public data: NewSessionDialogData,
    private readonly calendarService: CalendarService,
    private readonly cdr: ChangeDetectorRef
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
    this.existingClasses = new Set(data.existingClasses ?? []);
    this.scheduleText = scheduleSummary(data.schedule);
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

  /** Franjas del horario fijo que faltan crear ese día; vacío si la hora va a mano. */
  private pendingBlocks(day: string): ScheduleBlock[] {
    return blocksOn(this.data.schedule, day).filter(b => !this.existingClasses.has(`${day} ${hhmm(b.startTime)}`));
  }

  /**
   * Elige todos los días de cursada del mes que se está viendo, menos los feriados del calendario
   * institucional (si no se puede consultar, se eligen todos). Un feriado se puede tocar igual.
   */
  pickScheduledMonth(): void {
    const month = this.calendar?.activeDate ?? this.startAt;
    const days: string[] = [];
    for (let d = 1; d <= new Date(month.getFullYear(), month.getMonth() + 1, 0).getDate(); d++) {
      const day = toDateOnly(new Date(month.getFullYear(), month.getMonth(), d));
      if (this.isAllowed(day) && this.pendingBlocks(day).length) days.push(day);
    }
    if (!days.length) {
      this.monthNote = 'En este mes no quedan días de cursada para crear.';
      return;
    }
    this.calendarService.getEvents(month.getFullYear(), month.getMonth() + 1).pipe(
      map(({ data }) => new Set(data
        .filter(e => e.isHoliday || (e.eventType === 'Feriado' && e.scope === 'Global'))
        .map(e => e.date.slice(0, 10)))),
      catchError(() => of(null))
    ).subscribe(holidays => {
      const skipped = days.filter(day => holidays?.has(day));
      this.monthNote = !holidays ? 'No se pudieron consultar los feriados: revise las fechas.'
        : skipped.length ? `Sin contar feriados: ${skipped.map(day => `${day.slice(8)}/${day.slice(5, 7)}`).join(', ')}.` : '';
      this.selectedDates = [...new Set([...this.selectedDates, ...days.filter(day => !holidays?.has(day))])].sort();
      this.repaint();
      this.cdr.markForCheck();
    });
  }

  /** Hay fechas fuera del horario fijo: para esas se escribe la hora. */
  get needsTimes(): boolean {
    return this.selectedDates.some(day => !this.pendingBlocks(day).length);
  }

  get classCount(): number {
    return this.selectedDates.reduce((sum, day) => sum + (this.pendingBlocks(day).length || 1), 0);
  }

  toggleDate(date: Date | null): void {
    if (!date) return;
    this.monthNote = '';
    const day = toDateOnly(date);
    this.selectedDates = this.selectedDates.includes(day)
      ? this.selectedDates.filter(d => d !== day)
      : [...this.selectedDates, day].sort();
    this.repaint();
  }

  removeDate(day: string): void {
    this.selectedDates = this.selectedDates.filter(d => d !== day);
    this.repaint();
  }

  /** El calendario solo vuelve a calcular qué días pinta cuando se le pide. */
  private repaint(): void {
    this.calendar?.updateTodaysDate();
  }

  /** Por qué todavía no se puede crear, o null si las horas están bien. */
  get timeHint(): string | null {
    if (!this.needsTimes) return null;
    if (!this.startTime || !this.endTime) {
      const which = !this.startTime && !this.endTime ? 'la hora de inicio y la de fin'
        : !this.startTime ? 'la hora de inicio' : 'la hora de fin';
      return `Complete ${which} en formato de 24 horas (por ejemplo, 18:30).`;
    }
    return this.startTime < this.endTime ? null : 'La hora de fin tiene que ser posterior a la de inicio.';
  }

  label(day: string): string {
    const date = new Date(day + 'T00:00:00').toLocaleDateString('es-AR', { weekday: 'short', day: '2-digit', month: '2-digit' });
    return [date, ...this.pendingBlocks(day).map(b => hhmm(b.startTime))].join(' · ');
  }

  get isValid(): boolean {
    return this.selectedDates.length > 0 && this.timeHint === null;
  }

  cancel(): void {
    this.dialogRef.close(null);
  }

  confirm(): void {
    if (!this.isValid) return;
    const manual = { startTime: this.startTime, endTime: this.endTime, units: this.units };
    this.dialogRef.close(this.selectedDates.flatMap(day => {
      const blocks = this.pendingBlocks(day);
      return (blocks.length ? blocks : [manual]).map(b => ({
        courseSectionId: this.data.courseSectionId,
        sessionDate: day,
        scope: this.scope,
        units: b.units,
        startTime: `${hhmm(b.startTime)}:00`,
        endTime: `${hhmm(b.endTime)}:00`
      }));
    }));
  }
}

function startOfDay(date: Date): Date {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate());
}

function toDateOnly(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}
