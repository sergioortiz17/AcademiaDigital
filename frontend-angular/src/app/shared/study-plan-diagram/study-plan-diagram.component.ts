import { Component, DestroyRef, OnChanges, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { DomSanitizer, SafeResourceUrl, SafeUrl } from '@angular/platform-browser';
import { Store } from '@ngrx/store';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Subscription, switchMap, of, map } from 'rxjs';
import { CareerService, GroupedStudyPlan, GroupedStudyPlanCourse, StudyPlan } from '../../core/services/career.service';
import { hasPermission } from '../../core/auth/permissions';
import { selectUser } from '../../store/account/account.selectors';
import { UserRole } from '../../store/account/account.actions';

interface DiagramRow {
  order: number;
  name: string;
  courseType: string;
  hours: number | null;
  regime: string;
  prerequisites: string[];
}

interface DiagramYear {
  yearNumber: number;
  title: string;
  rows: DiagramRow[];
  totalHours: number | null;
}

const YEAR_TITLES: Record<number, string> = { 1: 'Primer año', 2: 'Segundo año', 3: 'Tercer año', 4: 'Cuarto año', 5: 'Quinto año', 6: 'Sexto año' };
const ALLOWED_TYPES = ['application/pdf', 'image/png', 'image/jpeg'];
const MAX_BYTES = 5 * 1024 * 1024;

/**
 * Plan de estudios de una carrera. Si Administración cargó un archivo propio (imagen o PDF), se
 * muestra ese archivo; si no, el plan se arma solo a partir de sus materias, horas y correlativas.
 * Es de solo lectura para todos; con [editable] y el permiso de gestionar carreras (Admin) aparece
 * la barra para subir, reemplazar o quitar el archivo.
 */
@Component({
  selector: 'app-study-plan-diagram',
  standalone: true,
  imports: [CommonModule, MatButtonModule, MatIconModule, MatProgressSpinnerModule, MatTooltipModule],
  templateUrl: './study-plan-diagram.component.html',
  styleUrls: ['./study-plan-diagram.component.scss']
})
export class StudyPlanDiagramComponent implements OnChanges {
  /** Carrera a mostrar. */
  readonly careerId = input<number | null | undefined>(null);
  /** Plan puntual; sin valor se usa el plan activo de la carrera. */
  readonly studyPlanId = input<number | null | undefined>(null);
  /** Muestra la barra de edición (solo si además el usuario puede gestionar carreras). */
  readonly editable = input(false);

  private readonly careers = inject(CareerService);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly destroyRef = inject(DestroyRef);
  private readonly role = signal<UserRole | null>(null);

  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly plan = signal<StudyPlan | null>(null);
  readonly grouped = signal<GroupedStudyPlan | null>(null);
  readonly fileUrl = signal<SafeUrl | null>(null);
  readonly fileResourceUrl = signal<SafeResourceUrl | null>(null);
  readonly fileIsPdf = signal(false);
  /** Con archivo cargado, permite ver igual el plan generado. */
  readonly showGenerated = signal(false);

  readonly canEdit = computed(() => this.editable() && hasPermission(this.role(), 'ManageCareers'));
  readonly showingFile = computed(() => !!this.plan()?.hasDiagramFile && !this.showGenerated());

  readonly years = computed<DiagramYear[]>(() => {
    const grouped = this.grouped();
    if (!grouped) return [];
    const all = grouped.years.flatMap(year => year.semesters.flatMap(semester => semester.courses));
    const orderByCourse = new Map(all.map(course => [course.courseId, course.sortOrder]));
    return grouped.years.map(year => {
      const rows = year.semesters
        .flatMap(semester => semester.courses)
        .sort((a, b) => a.sortOrder - b.sortOrder)
        .map(course => this.toRow(course, orderByCourse));
      const withHours = rows.filter(row => row.hours != null);
      return {
        yearNumber: year.yearNumber,
        title: YEAR_TITLES[year.yearNumber] ?? `${year.yearNumber}° año`,
        rows,
        totalHours: withHours.length ? withHours.reduce((sum, row) => sum + (row.hours ?? 0), 0) : null
      };
    });
  });

  readonly totalHours = computed(() => {
    const totals = this.years().map(year => year.totalHours).filter((value): value is number => value != null);
    return totals.length ? totals.reduce((sum, value) => sum + value, 0) : null;
  });

  private loadSubscription?: Subscription;
  private objectUrl: string | null = null;

  constructor() {
    inject(Store).select(selectUser).pipe(takeUntilDestroyed()).subscribe(user => this.role.set(user?.role ?? null));
    this.destroyRef.onDestroy(() => this.revokeFile());
  }

  ngOnChanges(): void {
    this.load();
  }

  load(): void {
    const careerId = this.careerId();
    this.loadSubscription?.unsubscribe();
    this.revokeFile();
    this.plan.set(null);
    this.grouped.set(null);
    this.error.set('');
    this.showGenerated.set(false);
    if (careerId == null) return;

    this.loading.set(true);
    const requestedPlanId = this.studyPlanId();
    this.loadSubscription = this.careers.getStudyPlans(careerId).pipe(
      map(plans => requestedPlanId != null
        ? plans.find(plan => plan.id === requestedPlanId) ?? null
        : plans.filter(plan => plan.isActive && plan.status === 'Active').sort((a, b) => b.versionNumber - a.versionNumber)[0] ?? null),
      switchMap(plan => {
        this.plan.set(plan);
        return plan ? this.careers.getStudyPlanGrouped(careerId, plan.id) : of(null);
      }),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe({
      next: grouped => {
        this.grouped.set(grouped);
        this.loading.set(false);
        if (!this.plan()) this.error.set('La carrera no tiene un plan de estudios activo.');
        if (this.plan()?.hasDiagramFile) this.loadFile();
      },
      error: () => {
        this.loading.set(false);
        this.error.set('No se pudo cargar el plan de estudios.');
      }
    });
  }

  toggleView(): void {
    this.showGenerated.update(value => !value);
  }

  onFileSelected(event: Event): void {
    const inputElement = event.target as HTMLInputElement;
    const file = inputElement.files?.[0];
    inputElement.value = ''; // permite volver a elegir el mismo archivo
    const plan = this.plan();
    const careerId = this.careerId();
    if (!file || !plan || careerId == null) return;
    if (!ALLOWED_TYPES.includes(file.type)) { this.error.set('El archivo debe ser PDF, JPG o PNG.'); return; }
    if (file.size > MAX_BYTES) { this.error.set('El archivo debe pesar hasta 5 MB.'); return; }

    this.busy.set(true);
    this.error.set('');
    this.careers.uploadStudyPlanDiagram(careerId, plan.id, file).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: updated => {
        this.busy.set(false);
        this.plan.set(updated);
        this.showGenerated.set(false);
        this.flash('Archivo del plan actualizado.');
        this.loadFile();
      },
      error: err => {
        this.busy.set(false);
        this.error.set(err?.error?.msg || 'No se pudo subir el archivo.');
      }
    });
  }

  removeFile(): void {
    const plan = this.plan();
    const careerId = this.careerId();
    if (!plan || careerId == null) return;
    if (!confirm('¿Quitar el archivo del plan? Se volverá a mostrar el plan armado a partir de sus materias.')) return;

    this.busy.set(true);
    this.error.set('');
    this.careers.removeStudyPlanDiagram(careerId, plan.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: updated => {
        this.busy.set(false);
        this.plan.set(updated);
        this.revokeFile();
        this.flash('Se quitó el archivo; se muestra el plan generado.');
      },
      error: err => {
        this.busy.set(false);
        this.error.set(err?.error?.msg || 'No se pudo quitar el archivo.');
      }
    });
  }

  openFile(): void {
    if (this.objectUrl) window.open(this.objectUrl, '_blank', 'noopener');
  }

  private loadFile(): void {
    const plan = this.plan();
    const careerId = this.careerId();
    if (!plan || careerId == null) return;
    this.careers.getStudyPlanDiagramFile(careerId, plan.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: blob => {
        this.revokeFile();
        this.objectUrl = URL.createObjectURL(blob);
        const isPdf = blob.type === 'application/pdf';
        this.fileIsPdf.set(isPdf);
        // URL local creada por el navegador para el archivo descargado con la sesión.
        this.fileUrl.set(this.sanitizer.bypassSecurityTrustUrl(this.objectUrl));
        this.fileResourceUrl.set(isPdf ? this.sanitizer.bypassSecurityTrustResourceUrl(this.objectUrl) : null);
      },
      error: () => {
        // Sin el archivo, igual se puede mostrar el plan generado.
        this.showGenerated.set(true);
        this.error.set('No se pudo abrir el archivo del plan; se muestra el plan generado.');
      }
    });
  }

  private revokeFile(): void {
    if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
    this.objectUrl = null;
    this.fileUrl.set(null);
    this.fileResourceUrl.set(null);
  }

  private flash(text: string): void {
    this.message.set(text);
    setTimeout(() => this.message.set(''), 4000);
  }

  private toRow(course: GroupedStudyPlanCourse, orderByCourse: Map<number, number>): DiagramRow {
    return {
      order: course.sortOrder,
      name: course.name,
      courseType: course.courseType,
      hours: course.workloadHours,
      regime: course.isAnnual ? 'Anual' : course.semester === 2 ? '2° cuatrimestre' : '1° cuatrimestre',
      prerequisites: course.prerequisites
        .map(prerequisite => {
          const order = orderByCourse.get(prerequisite.prerequisiteCourseId);
          return { order: order ?? Number.MAX_SAFE_INTEGER, text: `${order != null ? order + '-' : ''}${prerequisite.prerequisiteCourseName}` };
        })
        .sort((a, b) => a.order - b.order)
        .map(item => item.text)
    };
  }
}
