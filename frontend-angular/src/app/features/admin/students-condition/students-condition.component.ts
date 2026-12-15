import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { Store } from '@ngrx/store';
import { forkJoin, of, Subject } from 'rxjs';
import { catchError, map, switchMap, take, takeUntil } from 'rxjs/operators';
import { GradebookService, Gradebook, GradebookStudent } from '../../../core/services/gradebook.service';
import { TeacherService } from '../../../core/services/teacher.service';
import { TeachingPositionService } from '../../../core/services/teaching-position.service';
import { selectUserRole } from '../../../store/account/account.selectors';
import { hasPermission } from '../../../core/auth/permissions';
import { UserRole } from '../../../store/account/account.actions';
import {
  AdminApproveDialogComponent,
  AdminApproveDialogResult
} from '../gradebook-management/admin-approve-dialog/admin-approve-dialog.component';
import { ApproveReasonDialogComponent } from './approve-reason-dialog/approve-reason-dialog.component';
import {
  ConditionOverrideDialogComponent, ConditionOverrideDialogData, ConditionOverrideDialogResult
} from '../../../shared/condition-override-dialog/condition-override-dialog.component';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TourAnchorMatMenuDirective } from 'ngx-ui-tour-md-menu';
import { MaterialModule } from '../../../shared/material.module';
import { PlanSubject, SubjectGroup, SubjectOption, courseLabel, coursesOf, groupByPlan, groupSubjects, ofCareer, ofPlan } from './subject-picker';
import { StudyPlan, SubjectService } from '../../../core/services/subject.service';
import { CareerService } from '../../../core/services/career.service';
import { latestPlan, pickDefaultCareer } from '../../../core/utils/default-career';

const RESULT_LABELS: Record<string, string> = {
  Promoted: 'Promocionado',
  Regularized: 'Regular',
  Failed: 'Libre'
};

export type { SubjectOption } from './subject-picker';

interface SectionInfo {
  sectionId: number;
  courseId: number;
  courseName: string;
  divisionCode: string | null;
  academicYear: number;
  semester: number;
  isAnnual: boolean;
  yearNumber: number | null;
  shift: string | null;
  careerId: number | null;
}

@Component({
  selector: 'app-students-condition',
  templateUrl: './students-condition.component.html',
  styleUrls: ['./students-condition.component.scss'],
  standalone: true,
  // Standalone para tener también la ruta del docente (/app/students), fuera de Administración.
  imports: [CommonModule, FormsModule, MaterialModule, TourAnchorMatMenuDirective]
})
export class StudentsConditionComponent implements OnInit, OnDestroy {
  private readonly destroy$ = new Subject<void>();

  // Materias visibles según el rol: el backend ya limita GET /gradebooks a las del profesor
  // cuando no es admin. Se suman las comisiones asignadas que todavía no tienen planilla,
  // para que el docente vea a sus alumnos apenas se le asigna la materia.
  gradebooks: Gradebook[] = [];
  subjectOptions: SubjectOption[] = [];
  /** Primero la materia (solo el nombre), después el curso de esa materia. */
  /** Carrera arriba de todo (por defecto, Desarrollo de Software); filtra las materias. */
  careers: { id: number; name: string }[] = [];
  selectedCareerId: number | null = null;
  /** Plan de la carrera (por defecto, el más reciente): ordena y agrupa las materias como el plan. */
  plans: StudyPlan[] = [];
  selectedPlanId: number | null = null;
  private planSubjects: PlanSubject[] = [];
  subjectGroups: SubjectGroup[] = [];
  selectedCourseId: number | null = null;
  courseOptions: SubjectOption[] = [];
  readonly courseLabel = courseLabel;
  selectedKey: string | null = null;

  students: GradebookStudent[] = [];
  searchTerm = '';

  // enrollmentIds tildados para la aprobación en lote (solo alumnos Promocionados).
  selectedIds = new Set<number>();

  isAdmin = false;
  /** Solo el rol Administrador asigna la condición a mano (el resto del personal la ve). */
  isAdminRole = false;
  isLoading = false;
  isProcessing = false;
  errorMsg = '';
  successMsg = '';
  loadedOnce = false;

  constructor(
    private readonly gradebookService: GradebookService,
    private readonly teacherService: TeacherService,
    private readonly careerService: CareerService,
    private readonly subjectService: SubjectService,
    private readonly teachingPositionService: TeachingPositionService,
    private readonly dialog: MatDialog,
    private readonly store: Store,
    private readonly cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    this.store.select(selectUserRole).pipe(takeUntil(this.destroy$)).subscribe(role => {
      // Admin y personal con permiso sobre calificaciones (secretaría, coordinación).
      this.isAdmin = hasPermission(role as UserRole, 'ManageGrades');
      this.isAdminRole = role === UserRole.Admin;
      this.cdr.detectChanges();
    });

    this.isLoading = true;
    this.store.select(selectUserRole).pipe(
      take(1),
      map(role => hasPermission(role as UserRole, 'ManageGrades')),
      switchMap(isAdmin => forkJoin({
        gradebooks: this.gradebookService.getGradebooks({}),
        // Si fallan las comisiones igual se muestran las planillas.
        sections: this.loadSections(isAdmin).pipe(catchError(() => of([] as SectionInfo[]))),
        careers: this.careerService.getCareers().pipe(catchError(() => of([])))
      })),
      takeUntil(this.destroy$)
    ).subscribe({
      next: ({ gradebooks, sections, careers }) => {
        this.gradebooks = gradebooks;
        this.subjectOptions = this.buildOptions(gradebooks, sections);
        // Solo las carreras que tienen materias para mostrar.
        const withSubjects = new Set(this.subjectOptions.map(o => o.careerId));
        this.careers = careers.filter(c => withSubjects.has(c.id)).map(c => ({ id: c.id, name: c.name }))
          .sort((a, b) => a.name.localeCompare(b.name));
        this.selectedCareerId = pickDefaultCareer(this.careers, c => c.name)?.id ?? null;
        this.onCareerChange();
      },
      error: (err) => {
        this.errorMsg = err.message || 'No se pudieron cargar las materias.';
        this.isLoading = false;
        this.cdr.detectChanges();
      }
    });
  }

  private loadSections(isAdmin: boolean) {
    if (isAdmin) {
      return this.teachingPositionService.getTeachingPositions({ includeInactive: false }).pipe(
        map(positions => positions.map(p => ({
          sectionId: p.id, courseId: p.courseId, courseName: p.courseName, divisionCode: p.divisionCode ?? null,
          academicYear: p.academicYear, semester: p.semester, isAnnual: !!p.isAnnual,
          yearNumber: p.yearNumber ?? null, shift: p.shift ?? null, careerId: p.careerId ?? null
        }) as SectionInfo)));
    }
    return this.teacherService.getMyAssignments(false).pipe(
      map(assignments => assignments.filter(a => a.isCurrent).map(a => ({
        sectionId: a.courseSectionId, courseId: a.courseId, courseName: a.courseName, divisionCode: a.divisionCode,
        academicYear: a.academicYear, semester: a.semester, isAnnual: !!a.isAnnual,
        yearNumber: null, shift: a.shift ?? null, careerId: a.careerId ?? null
      }) as SectionInfo)));
  }

  private buildOptions(gradebooks: Gradebook[], sections: SectionInfo[]): SubjectOption[] {
    const bySection = new Map(sections.map(x => [x.sectionId, x]));
    const option = (key: string, sectionId: number, gradebookId: number | null, base: Partial<SectionInfo> & Pick<SectionInfo, 'courseId' | 'courseName' | 'academicYear' | 'semester'>): SubjectOption => {
      const info = bySection.get(sectionId);
      return {
        key, sectionId, gradebookId,
        courseId: base.courseId, courseName: base.courseName, academicYear: base.academicYear, semester: base.semester,
        divisionCode: base.divisionCode ?? info?.divisionCode ?? null,
        isAnnual: info?.isAnnual ?? false, yearNumber: info?.yearNumber ?? null, shift: info?.shift ?? null,
        careerId: info?.careerId ?? null
      };
    };
    const options = gradebooks.map(g => option(`g${g.id}`, g.courseSectionId, g.id, g));
    const withGradebook = new Set(gradebooks.map(g => g.courseSectionId));
    for (const section of bySection.values()) {
      if (!withGradebook.has(section.sectionId)) options.push(option(`s${section.sectionId}`, section.sectionId, null, section));
    }
    return options;
  }

  /** Al cambiar la carrera se cargan sus planes y se abre el más reciente. */
  onCareerChange(): void {
    this.plans = [];
    this.selectedPlanId = null;
    this.planSubjects = [];
    this.refreshSubjects();
    if (this.selectedCareerId == null) return;
    const careerId = this.selectedCareerId;
    this.subjectService.getStudyPlansByCareer(careerId).pipe(catchError(() => of([] as StudyPlan[])), takeUntil(this.destroy$))
      .subscribe(plans => {
        if (careerId !== this.selectedCareerId) return;
        this.plans = plans;
        this.selectedPlanId = latestPlan(plans)?.id ?? null;
        this.onPlanChange();
      });
  }

  /** Al cambiar el plan, las materias se ordenan y agrupan como en ese plan. */
  onPlanChange(): void {
    this.planSubjects = [];
    if (this.selectedPlanId == null) { this.refreshSubjects(); return; }
    const planId = this.selectedPlanId;
    this.subjectService.getSubjectsByCareer(planId).pipe(catchError(() => of([])), takeUntil(this.destroy$))
      .subscribe(subjects => {
        if (planId !== this.selectedPlanId) return;
        this.planSubjects = subjects;
        this.refreshSubjects();
      });
  }

  /** Comisiones de la carrera y, si hay plan cargado, solo de sus materias. */
  private visibleOptions(): SubjectOption[] {
    const options = ofCareer(this.subjectOptions, this.selectedCareerId);
    return this.planSubjects.length ? ofPlan(options, this.planSubjects) : options;
  }

  /** Rearma el desplegable de materias; si hay una sola con cursos, se abre directo. */
  private refreshSubjects(): void {
    const options = this.visibleOptions();
    this.subjectGroups = this.planSubjects.length ? groupByPlan(this.planSubjects, options) : groupSubjects(options);
    this.selectedCourseId = null;
    this.courseOptions = [];
    this.selectedKey = null;
    this.students = [];
    this.selectedIds.clear();
    if (new Set(options.map(o => o.courseId)).size === 1) {
      this.selectedCourseId = options[0].courseId;
      this.onSubjectChange();
      return;
    }
    this.isLoading = false;
    this.cdr.detectChanges();
  }

  /** Al elegir la materia se listan sus cursos; si hay uno solo, se abre directo. */
  onSubjectChange(): void {
    this.courseOptions = coursesOf(this.visibleOptions(), this.selectedCourseId);
    this.selectedKey = null;
    this.students = [];
    this.selectedIds.clear();
    if (this.courseOptions.length === 1) {
      this.selectedKey = this.courseOptions[0].key;
      this.onGradebookChange();
      return;
    }
    this.isLoading = false;
    this.cdr.detectChanges();
  }

  get selectedOption(): SubjectOption | undefined {
    return this.subjectOptions.find(o => o.key === this.selectedKey);
  }

  get selectedGradebookId(): number | null {
    return this.selectedOption?.gradebookId ?? null;
  }

  ngOnDestroy(): void {
    this.destroy$.next();
    this.destroy$.complete();
  }

  get filteredStudents(): GradebookStudent[] {
    const term = this.searchTerm.trim().toLowerCase();
    if (!term) return this.students;
    return this.students.filter(s =>
      s.studentName.toLowerCase().includes(term) ||
      (s.legajoNumber ?? '').toLowerCase().includes(term));
  }

  resultLabel(status: string | null): string {
    if (!status) return 'Sin cerrar';
    return RESULT_LABELS[status] ?? status;
  }

  isPromoted(row: GradebookStudent): boolean {
    return row.resultStatus === 'Promoted';
  }

  // Regular/Libre requieren mesa final; "sin condición" (resultStatus null) todavía no cerró notas.
  needsFinalExam(row: GradebookStudent): boolean {
    return row.resultStatus === 'Regularized' || row.resultStatus === 'Failed';
  }

  onGradebookChange(): void {
    const option = this.selectedOption;
    if (!option) return;
    this.isLoading = true;
    this.errorMsg = '';
    this.students = [];
    this.selectedIds.clear();
    if (option.gradebookId == null) {
      // Sin planilla todavía: listado de alumnos sin notas ni condición.
      this.gradebookService.getSectionStudents(option.sectionId).pipe(takeUntil(this.destroy$)).subscribe({
        next: (rows) => {
          this.students = rows.map(r => ({
            ...r, grades: [], average: null, resultStatus: null, latestExam: null
          }));
          this.loadedOnce = true;
          this.isLoading = false;
          this.cdr.detectChanges();
        },
        error: (err) => {
          this.errorMsg = err.message || 'No se pudo cargar el listado de alumnos.';
          this.isLoading = false;
          this.cdr.detectChanges();
        }
      });
      return;
    }
    this.gradebookService.getGradebook(option.gradebookId).pipe(takeUntil(this.destroy$)).subscribe({
      next: (detail) => {
        this.students = detail.students;
        this.loadedOnce = true;
        this.isLoading = false;
        this.cdr.detectChanges();
      },
      error: (err) => {
        this.errorMsg = err.message || 'No se pudo cargar el listado de alumnos.';
        this.isLoading = false;
        this.cdr.detectChanges();
      }
    });
  }

  // Aprobación manual: solo Admin y solo para Promocionado. Reusa el diálogo y el endpoint
  // existentes (AdminApproveDialogComponent + adminApproveEnrollment). El backend además
  // exige RequireAdmin(), así que un Profesor nunca puede aprobar aunque fuerce la llamada.
  approve(row: GradebookStudent): void {
    if (!this.isAdmin || !this.isPromoted(row) || this.isProcessing) return;
    const courseName = this.selectedOption?.courseName;
    const dialogRef = this.dialog.open(AdminApproveDialogComponent, {
      width: '480px',
      disableClose: true,
      data: {
        studentName: row.studentName,
        courseName: courseName ?? 'la materia',
        initialGrade: row.average
      }
    });
    dialogRef.afterClosed().subscribe((result: AdminApproveDialogResult | null) => {
      if (!result) return;
      this.isProcessing = true;
      this.errorMsg = '';
      this.gradebookService.adminApproveEnrollment(row.enrollmentId, result.finalGrade, result.reason)
        .pipe(takeUntil(this.destroy$)).subscribe({
          next: () => {
            this.isProcessing = false;
            this.successMsg = `Materia marcada como aprobada para ${row.studentName}.`;
            this.onGradebookChange();
            setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
          },
          error: (err) => {
            this.isProcessing = false;
            this.errorMsg = err.message || 'No se pudo aprobar la materia.';
            this.cdr.detectChanges();
          }
        });
    });
  }

  /** Condición asignada por Administración: prioridad sobre la calculada, que se conserva. */
  changeCondition(row: GradebookStudent): void {
    const gradebookId = this.selectedGradebookId;
    if (!this.isAdminRole || gradebookId == null || this.isProcessing) return;
    const ref = this.dialog.open<ConditionOverrideDialogComponent, ConditionOverrideDialogData, ConditionOverrideDialogResult | null>(
      ConditionOverrideDialogComponent, {
        width: '560px',
        maxWidth: '95vw',
        data: {
          studentName: row.studentName,
          courseName: this.selectedOption?.courseName,
          calculatedStatus: row.calculatedStatus ?? row.resultStatus,
          current: row.conditionOverride ?? null,
          history: row.conditionHistory ?? []
        }
      });
    ref.afterClosed().subscribe(result => {
      if (!result) return;
      this.isProcessing = true;
      this.errorMsg = '';
      this.gradebookService.setCondition(gradebookId, row.enrollmentId, result.status, result.reason)
        .pipe(takeUntil(this.destroy$)).subscribe({
          next: detail => {
            this.isProcessing = false;
            this.students = detail.students;
            this.successMsg = result.status
              ? `Condición de ${row.studentName}: ${this.resultLabel(result.status)} (asignada por Administración).`
              : `${row.studentName} vuelve a la condición calculada.`;
            setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 5000);
            this.cdr.detectChanges();
          },
          error: err => {
            this.isProcessing = false;
            this.errorMsg = err?.message || 'No se pudo cambiar la condición.';
            this.cdr.detectChanges();
          }
        });
    });
  }

  // ── Selección múltiple (checkboxes) ─────────────────────────────────────────
  // Solo tildable para Promocionados y solo para Admin. Regular/Libre/sin-nota no participan.

  canSelect(row: GradebookStudent): boolean {
    return this.isAdmin && this.isPromoted(row);
  }

  isSelected(row: GradebookStudent): boolean {
    return this.selectedIds.has(row.enrollmentId);
  }

  toggleSelection(row: GradebookStudent, checked: boolean): void {
    if (!this.canSelect(row)) return;
    if (checked) this.selectedIds.add(row.enrollmentId);
    else this.selectedIds.delete(row.enrollmentId);
  }

  /** Promocionados visibles bajo el filtro/búsqueda actual (candidatos a selección). */
  get selectablePromoted(): GradebookStudent[] {
    return this.filteredStudents.filter(row => this.canSelect(row));
  }

  get selectedCount(): number {
    // Contar solo los que siguen visibles y seleccionables (defensa ante filtros que cambian).
    return this.selectablePromoted.filter(row => this.isSelected(row)).length;
  }

  get allVisibleSelected(): boolean {
    const selectable = this.selectablePromoted;
    return selectable.length > 0 && selectable.every(row => this.isSelected(row));
  }

  get someVisibleSelected(): boolean {
    return this.selectedCount > 0 && !this.allVisibleSelected;
  }

  toggleSelectAll(checked: boolean): void {
    for (const row of this.selectablePromoted) {
      if (checked) this.selectedIds.add(row.enrollmentId);
      else this.selectedIds.delete(row.enrollmentId);
    }
  }

  // ── Aprobación en lote ──────────────────────────────────────────────────────

  approveSelected(): void {
    if (!this.isAdmin || this.isProcessing) return;
    // Blindaje: aprobar solo Promocionados seleccionados y visibles; excluir cualquier otro caso.
    const targets = this.selectablePromoted.filter(row => this.isSelected(row));
    if (targets.length === 0) return;

    const courseName = this.selectedOption?.courseName;
    const dialogRef = this.dialog.open(ApproveReasonDialogComponent, {
      width: '480px',
      disableClose: true,
      data: { count: targets.length, courseName: courseName ?? 'la materia' }
    });

    dialogRef.afterClosed().subscribe((reason: string | null) => {
      if (!reason) return;
      this.isProcessing = true;
      this.errorMsg = '';

      // Una request por alumno, cada uno con SU propio promedio como nota final. forkJoin espera
      // a todas y no aborta el lote si una falla (catchError -> resultado ok:false por alumno).
      forkJoin(
        targets.map(row =>
          this.gradebookService.adminApproveEnrollment(row.enrollmentId, row.average ?? 0, reason).pipe(
            map(() => ({ name: row.studentName, ok: true as const })),
            catchError(err => of({ name: row.studentName, ok: false as const, msg: err?.error?.msg || err?.message }))
          ))
      ).pipe(takeUntil(this.destroy$)).subscribe({
        next: results => {
          this.isProcessing = false;
          const approved = results.filter(r => r.ok).length;
          const failed = results.filter(r => !r.ok);
          this.successMsg = `${approved}/${targets.length} materia(s) aprobada(s).`;
          if (failed.length > 0) {
            this.errorMsg = `No se pudieron aprobar: ${failed.map(f => f.name).join(', ')}.`;
          }
          this.selectedIds.clear();
          this.onGradebookChange();
          setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 5000);
        },
        error: () => {
          this.isProcessing = false;
          this.errorMsg = 'No se pudo completar la aprobación en lote.';
          this.cdr.detectChanges();
        }
      });
    });
  }
}
