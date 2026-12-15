import { ChangeDetectorRef, Component, EventEmitter, Input, OnChanges, OnDestroy, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatDialog } from '@angular/material/dialog';
import { Subscription } from 'rxjs';
import { MaterialModule } from '../../../shared/material.module';
import { AttendanceService, CourseSchedule } from '../../../core/services/attendance.service';
import { scheduleSummary } from '../../../core/utils/class-schedule';
import { ClassScheduleDialogComponent, ClassScheduleDialogData } from './class-schedule-dialog.component';

/** Renglón con el horario fijo de la materia elegida y el botón para fijarlo o editarlo. */
@Component({
  selector: 'app-class-schedule-bar',
  standalone: true,
  imports: [CommonModule, MaterialModule],
  template: `
    <div class="bar" *ngIf="loaded">
      <mat-icon>schedule</mat-icon>
      <span *ngIf="summary; else none"><strong>Cursada:</strong> {{ summary }}</span>
      <ng-template #none><span>Esta materia no tiene días ni horarios fijos.</span></ng-template>
      <button mat-button type="button" color="primary" (click)="edit()">{{ summary ? 'Editar' : 'Fijar días y horarios' }}</button>
    </div>`,
  styles: ['.bar { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 8px; margin: 4px 0; font-size: 14px; color: #33475b; } mat-icon { color: #125081; }']
})
export class ClassScheduleBarComponent implements OnChanges, OnDestroy {
  @Input({ required: true }) courseSectionId!: number;
  @Input({ required: true }) academicYear!: number;
  @Output() readonly scheduleChange = new EventEmitter<CourseSchedule | null>();

  loaded = false;
  summary = '';
  private schedule: CourseSchedule | null = null;
  private request?: Subscription;

  constructor(
    private readonly attendance: AttendanceService,
    private readonly dialog: MatDialog,
    private readonly cdr: ChangeDetectorRef
  ) {}

  ngOnChanges(): void {
    this.loaded = false;
    this.request?.unsubscribe();
    this.request = this.attendance.getSchedule(this.courseSectionId).subscribe({
      next: schedule => this.show(schedule),
      error: () => this.scheduleChange.emit(null)
    });
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
  }

  edit(): void {
    const data: ClassScheduleDialogData = {
      courseSectionId: this.courseSectionId, academicYear: this.academicYear, schedule: this.schedule
    };
    this.dialog.open<ClassScheduleDialogComponent, ClassScheduleDialogData, CourseSchedule>(
      ClassScheduleDialogComponent, { width: '620px', maxWidth: '95vw', disableClose: true, data }
    ).afterClosed().subscribe(saved => {
      if (saved && saved.courseSectionId === this.courseSectionId) this.show(saved);
    });
  }

  private show(schedule: CourseSchedule): void {
    this.schedule = schedule;
    this.summary = scheduleSummary(schedule);
    this.loaded = true;
    this.scheduleChange.emit(schedule);
    this.cdr.markForCheck();
  }
}
