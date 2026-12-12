import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { forkJoin, of, Subject } from 'rxjs';
import { catchError, takeUntil } from 'rxjs/operators';
import { CareerService, Career } from '../../../core/services/career.service';
import { TeachingPositionService, TeachingPosition } from '../../../core/services/teaching-position.service';
import {
  AttendanceService,
  AttendanceSession,
  AttendanceRecordStatus,
  AttendanceJustification,
  parseDateOnly,
  translateAttendanceError
} from '../../../core/services/attendance.service';
import { ReopenSessionDialogComponent } from './reopen-session-dialog/reopen-session-dialog.component';
import { JustifyAttendanceDialogComponent, JustifyAttendanceDialogResult } from './justify-attendance-dialog/justify-attendance-dialog.component';
import { courseDisplayName } from '../../../core/utils/academic-labels';

interface ReadonlyCell {
  recordId: number | null;
  status: AttendanceRecordStatus | null;
  justification: AttendanceJustification | null;
}

interface StudentRow {
  enrollmentId: number;
  studentId: number;
  studentName: string;
  legajoNumber: string;
  dni: string;
  cells: Record<number, ReadonlyCell>;
}

/** Estados de asistencia en español para el CSV. */
const STATUS_ES: Record<string, string> = { Present: 'Presente', Absent: 'Ausente', Late: 'Tarde', Justified: 'Justificado' };

@Component({
  selector: 'app-attendance-management',
  templateUrl: './attendance-management.component.html',
  styleUrls: ['./attendance-management.component.scss'],
  standalone: false
})
export class AttendanceManagementComponent implements OnInit, OnDestroy {
  // Emite al destruirse el componente para cancelar las subscripciones HTTP en vuelo
  // (evita que un 401 tardío de una request sin cancelar expulse al usuario tras navegar).
  private readonly destroy$ = new Subject<void>();
  careers: Career[] = [];
  selectedCareerId: number | null = null;
  // No hay sedes cargadas en el sistema: se filtra por turno, que sí tienen los cursos.
  selectedShift: string | null = null;
  planYears = [
    { value: 1, label: 'Primero' },
    { value: 2, label: 'Segundo' },
    { value: 3, label: 'Tercero' }
  ];
  selectedPlanYear: number | null = null;

  positions: TeachingPosition[] = [];
  selectedTeachingPositionId: number | null = null;

  allSessions: AttendanceSession[] = [];
  rows: StudentRow[] = [];
  currentMonth = new Date();
  searchTerm = '';
  selectedEnrollmentId: number | null = null;

  isLoading = false;
  isProcessing = false;
  errorMsg = '';
  successMsg = '';

  constructor(
    private readonly careerService: CareerService,
    private readonly teachingPositionService: TeachingPositionService,
    private readonly attendanceService: AttendanceService,
    private readonly dialog: MatDialog,
    private readonly cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    this.careerService.getCareers().pipe(takeUntil(this.destroy$)).subscribe(careers => {
      this.careers = careers;
      this.selectedCareerId = careers[0]?.id ?? null;
      this.cdr.detectChanges();
    });

    this.teachingPositionService.getTeachingPositions({ includeInactive: false }).pipe(takeUntil(this.destroy$)).subscribe({
      next: (positions) => {
        this.positions = positions;
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.showError(err.message || 'No se pudieron cargar los cargos docentes.');
      }
    });
  }

  ngOnDestroy(): void {
    this.destroy$.next();
    this.destroy$.complete();
  }

  private showError(message: string): void {
    this.errorMsg = message;
    this.cdr.detectChanges();
    setTimeout(() => { this.errorMsg = ''; this.cdr.detectChanges(); }, 6000);
  }

  get shifts(): string[] {
    return [...new Set(this.positions.map(p => p.shift).filter((s): s is string => !!s))].sort();
  }

  /** Comisiones que cumplen los filtros de carrera, año de la carrera y turno. */
  get filteredPositions(): TeachingPosition[] {
    return this.positions
      .filter(p => this.selectedCareerId == null || p.careerId == null || p.careerId === this.selectedCareerId)
      .filter(p => this.selectedPlanYear == null || p.yearNumber === this.selectedPlanYear)
      .filter(p => this.selectedShift == null || p.shift === this.selectedShift)
      .sort((a, b) => this.positionLabel(a).localeCompare(this.positionLabel(b), 'es'));
  }

  positionLabel(p: TeachingPosition): string {
    const division = p.divisionName ? ` — ${p.divisionName}` : '';
    return `${courseDisplayName(p.courseName, p.semester, p.isAnnual)}${division}`;
  }

  /** Si la materia elegida queda fuera de los filtros, se limpia la selección. */
  onFiltersChange(): void {
    if (this.selectedTeachingPositionId != null
      && !this.filteredPositions.some(p => p.id === this.selectedTeachingPositionId)) {
      this.selectedTeachingPositionId = null;
      this.allSessions = [];
      this.rows = [];
      this.selectedEnrollmentId = null;
    }
    this.cdr.markForCheck();
  }

  get monthValue(): string {
    return `${this.currentMonth.getFullYear()}-${String(this.currentMonth.getMonth() + 1).padStart(2, '0')}`;
  }

  set monthValue(value: string) {
    const [year, month] = (value ?? '').split('-').map(Number);
    if (year && month) this.currentMonth = new Date(year, month - 1, 1);
  }

  get selectedPosition(): TeachingPosition | undefined {
    return this.positions.find(p => p.id === this.selectedTeachingPositionId);
  }

  get visibleSessions(): AttendanceSession[] {
    const year = this.currentMonth.getFullYear();
    const month = this.currentMonth.getMonth();
    return this.allSessions
      .filter(s => {
        const d = parseDateOnly(s.sessionDate);
        return d.getFullYear() === year && d.getMonth() === month;
      })
      .sort((a, b) => a.sessionDate.localeCompare(b.sessionDate));
  }

  get filteredRows(): StudentRow[] {
    const term = this.searchTerm.trim().toLowerCase();
    if (!term) return this.rows;
    return this.rows.filter(r => r.studentName.toLowerCase().includes(term));
  }

  get selectedRow(): StudentRow | null {
    return this.rows.find(r => r.enrollmentId === this.selectedEnrollmentId) ?? null;
  }

  get justifiableRecordForSelected(): { sessionId: number; cell: ReadonlyCell } | null {
    const row = this.selectedRow;
    if (!row) return null;
    const candidates = this.allSessions
      .filter(s => {
        const cell = row.cells[s.id];
        return cell?.recordId != null && !cell.justification && (cell.status === 'Absent' || cell.status === 'Late');
      })
      .sort((a, b) => b.sessionDate.localeCompare(a.sessionDate));
    if (candidates.length === 0) return null;
    return { sessionId: candidates[0].id, cell: row.cells[candidates[0].id] };
  }

  formatDay(dateStr: string): string {
    const d = parseDateOnly(dateStr);
    return `${d.getDate().toString().padStart(2, '0')}/${(d.getMonth() + 1).toString().padStart(2, '0')}`;
  }

  monthLabel(): string {
    return this.currentMonth.toLocaleDateString('es-AR', { month: 'long', year: 'numeric' });
  }

  onPositionChange(): void {
    const position = this.selectedPosition;
    if (!position) return;

    this.currentMonth = new Date(position.academicYear, new Date().getFullYear() === position.academicYear ? new Date().getMonth() : 0, 1);
    this.loadSessions();
  }

  loadSessions(): void {
    const position = this.selectedPosition;
    if (!position) return;

    this.isLoading = true;
    this.errorMsg = '';
    this.attendanceService.getSessions({
      courseSectionId: position.id,
      academicYear: position.academicYear
    }).pipe(takeUntil(this.destroy$)).subscribe({
      next: (sessions) => {
        this.allSessions = sessions;
        this.loadAllDetails();
      },
      error: (err) => {
        this.isLoading = false;
        this.showError(translateAttendanceError(err.message, 'Error al cargar las sesiones.'));
      }
    });
  }

  private loadAllDetails(): void {
    if (this.allSessions.length === 0) {
      this.rows = [];
      this.isLoading = false;
      this.cdr.detectChanges();
      return;
    }

    const calls = this.allSessions.map(session =>
      this.attendanceService.getSession(session.id).pipe(catchError(() => of(null)))
    );

    forkJoin(calls).pipe(takeUntil(this.destroy$)).subscribe(details => {
      const rowsByEnrollment = new Map<number, StudentRow>();

      details.forEach((detail, index) => {
        if (!detail) return;
        const sessionId = this.allSessions[index].id;
        for (const record of detail.records) {
          let row = rowsByEnrollment.get(record.enrollmentId);
          if (!row) {
            row = {
              enrollmentId: record.enrollmentId,
              studentId: record.studentId,
              studentName: record.studentName,
              legajoNumber: record.legajoNumber,
              dni: record.dni,
              cells: {}
            };
            rowsByEnrollment.set(record.enrollmentId, row);
          }
          row.cells[sessionId] = { recordId: record.id, status: record.status, justification: record.justification };
        }
      });

      this.rows = [...rowsByEnrollment.values()].sort((a, b) => a.studentName.localeCompare(b.studentName));
      this.selectedEnrollmentId = this.rows[0]?.enrollmentId ?? null;
      this.isLoading = false;
      this.cdr.detectChanges();
    });
  }

  prevMonth(): void {
    this.currentMonth = new Date(this.currentMonth.getFullYear(), this.currentMonth.getMonth() - 1, 1);
  }

  nextMonth(): void {
    this.currentMonth = new Date(this.currentMonth.getFullYear(), this.currentMonth.getMonth() + 1, 1);
  }

  selectStudent(row: StudentRow): void {
    this.selectedEnrollmentId = row.enrollmentId;
    this.cdr.markForCheck();
  }

  attendancePercentage(row: StudentRow): number | null {
    let earned = 0;
    let possible = 0;
    for (const session of this.allSessions) {
      const cell = row.cells[session.id];
      if (!cell || cell.status == null || cell.status === 'Justified') continue;
      possible += session.units;
      if (cell.status === 'Present') earned += session.units;
      else if (cell.status === 'Late') earned += session.units * 0.5;
    }
    if (possible === 0) return null;
    return Math.round((earned / possible) * 100);
  }

  reopenSession(session: AttendanceSession, event: Event): void {
    event.stopPropagation();
    if (this.isProcessing) return;

    const dialogRef = this.dialog.open(ReopenSessionDialogComponent, { width: '450px', disableClose: true });
    dialogRef.afterClosed().subscribe((reason: string | null) => {
      if (!reason) return;
      this.isProcessing = true;
      this.attendanceService.reopenSession(session.id, reason).pipe(takeUntil(this.destroy$)).subscribe({
        next: () => {
          this.isProcessing = false;
          this.loadSessions();
        },
        error: (err) => {
          this.isProcessing = false;
          this.showError(translateAttendanceError(err.message, 'Error al reabrir la sesión.'));
        }
      });
    });
  }

  justifySelected(): void {
    const candidate = this.justifiableRecordForSelected;
    if (!candidate || !this.selectedRow) return;

    const dialogRef = this.dialog.open(JustifyAttendanceDialogComponent, {
      width: '450px',
      disableClose: true,
      data: {
        record: {
          id: candidate.cell.recordId,
          enrollmentId: this.selectedRow.enrollmentId,
          studentId: this.selectedRow.studentId,
          studentName: this.selectedRow.studentName,
          legajoNumber: this.selectedRow.legajoNumber,
          dni: this.selectedRow.dni,
          status: candidate.cell.status,
          notes: null,
          updatedAt: null,
          justification: null
        }
      }
    });

    dialogRef.afterClosed().subscribe((result: JustifyAttendanceDialogResult | null) => {
      if (!result) return;
      this.isProcessing = true;
      this.attendanceService.justifyRecord(candidate.cell.recordId!, result.category, result.reason, result.evidenceUrl).pipe(takeUntil(this.destroy$)).subscribe({
        next: () => {
          this.isProcessing = false;
          this.successMsg = 'Ausencia justificada correctamente.';
          this.loadSessions();
          setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
        },
        error: (err) => {
          this.isProcessing = false;
          this.showError(translateAttendanceError(err.message, 'Error al justificar la inasistencia.'));
        }
      });
    });
  }

  downloadSummary(): void {
    const header = ['Alumno', 'Legajo', ...this.visibleSessions.map(s => this.formatDay(s.sessionDate)), 'Promedio Asistencia'];
    const lines = [header.join(',')];

    for (const row of this.filteredRows) {
      const cells = this.visibleSessions.map(s => STATUS_ES[row.cells[s.id]?.status ?? ''] ?? row.cells[s.id]?.status ?? '');
      lines.push([row.studentName, row.legajoNumber, ...cells, `${this.attendancePercentage(row) ?? ''}%`].join(','));
    }

    const blob = new Blob(['\ufeff' + lines.join('\n')], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `asistencia_${this.currentMonth.getFullYear()}-${this.currentMonth.getMonth() + 1}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }
}
