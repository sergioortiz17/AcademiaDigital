import { ChangeDetectorRef, Component, Inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MaterialModule } from '../../../shared/material.module';
import { AttendanceService, CourseSchedule, ScheduleBlock } from '../../../core/services/attendance.service';
import { WEEKDAYS, hhmm, scheduleProblem } from '../../../core/utils/class-schedule';

export interface ClassScheduleDialogData {
  courseSectionId: number;
  academicYear: number;
  schedule: CourseSchedule | null;
}

/** Días y horarios fijos de una materia, y entre qué fechas rigen. Cierra con el horario guardado. */
@Component({
  selector: 'app-class-schedule-dialog',
  templateUrl: './class-schedule-dialog.component.html',
  styleUrls: ['./class-schedule-dialog.component.scss'],
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule]
})
export class ClassScheduleDialogComponent {
  readonly weekdays = WEEKDAYS;
  readonly minDate: Date;
  readonly maxDate: Date;
  readonly hasSchedule: boolean;
  from: Date | null;
  to: Date | null;
  blocks: ScheduleBlock[];
  isSaving = false;
  errorMsg = '';

  constructor(
    private readonly dialogRef: MatDialogRef<ClassScheduleDialogComponent, CourseSchedule>,
    @Inject(MAT_DIALOG_DATA) public readonly data: ClassScheduleDialogData,
    private readonly attendance: AttendanceService,
    private readonly cdr: ChangeDetectorRef
  ) {
    this.minDate = new Date(data.academicYear, 0, 1);
    this.maxDate = new Date(data.academicYear, 11, 31);
    this.hasSchedule = !!data.schedule?.blocks.length;
    this.from = toDate(data.schedule?.startsOn);
    this.to = toDate(data.schedule?.endsOn);
    this.blocks = this.hasSchedule
      ? data.schedule!.blocks.map(b => ({ ...b, startTime: hhmm(b.startTime), endTime: hhmm(b.endTime) }))
      : [{ dayOfWeek: 1, startTime: '', endTime: '', units: 1 }];
  }

  get problem(): string | null {
    return scheduleProblem(toDateOnly(this.from), toDateOnly(this.to), this.data.academicYear, this.blocks);
  }

  /** Suma el día siguiente con el mismo horario que el último, que es lo más habitual. */
  addBlock(): void {
    const last = this.blocks[this.blocks.length - 1];
    this.blocks.push(last ? { ...last, dayOfWeek: (last.dayOfWeek + 1) % 7 } : { dayOfWeek: 1, startTime: '', endTime: '', units: 1 });
  }

  removeBlock(index: number): void {
    this.blocks.splice(index, 1);
  }

  cancel(): void {
    this.dialogRef.close();
  }

  save(): void {
    if (this.problem || this.isSaving) return;
    this.start();
    this.attendance.setSchedule(this.data.courseSectionId, {
      startsOn: toDateOnly(this.from)!,
      endsOn: toDateOnly(this.to)!,
      blocks: this.blocks.map(b => ({ ...b, startTime: `${b.startTime}:00`, endTime: `${b.endTime}:00` }))
    }).subscribe({ next: saved => this.dialogRef.close(saved), error: err => this.fail(err) });
  }

  clear(): void {
    if (this.isSaving || !confirm('¿Quitar los días y horarios fijos de esta materia? Las clases ya creadas no cambian.')) return;
    this.start();
    this.attendance.deleteSchedule(this.data.courseSectionId).subscribe({
      next: () => this.dialogRef.close({ courseSectionId: this.data.courseSectionId, startsOn: null, endsOn: null, blocks: [] }),
      error: err => this.fail(err)
    });
  }

  private start(): void {
    this.isSaving = true;
    this.errorMsg = '';
  }

  private fail(err: { message?: string }): void {
    this.isSaving = false;
    this.errorMsg = err?.message || 'No se pudo guardar el horario.';
    this.cdr.markForCheck();
  }
}

function toDate(day: string | null | undefined): Date | null {
  return day ? new Date(day + 'T00:00:00') : null;
}

function toDateOnly(date: Date | null): string | null {
  if (!date || isNaN(date.getTime())) return null;
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}
