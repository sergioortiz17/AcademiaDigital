import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Store } from '@ngrx/store';
import { filter, take } from 'rxjs';
import { Career, CareerService, StudyPlan } from '../../core/services/career.service';
import { StudentService } from '../../core/services/student.service';
import { selectUser } from '../../store/account/account.selectors';
import { UserRole } from '../../store/account/account.actions';

/**
 * Plan de estudios. El alumno ve el plan de su carrera; docentes y personal eligen carrera y plan
 * (por defecto, la primera carrera activa y su plan vigente más reciente).
 * El plan se arma desde sus materias (o muestra el archivo que cargó Administración), y solo
 * Administración puede cambiar ese archivo.
 */
@Component({
  selector: 'app-courses',
  templateUrl: './courses.component.html',
  styleUrls: ['./courses.component.scss'],
  standalone: false
})
export class CoursesComponent implements OnInit {
  private readonly careersApi = inject(CareerService);
  private readonly students = inject(StudentService);
  private readonly store = inject(Store);
  private readonly destroyRef = inject(DestroyRef);

  readonly isStudent = signal(false);
  readonly careers = signal<Pick<Career, 'id' | 'name'>[]>([]);
  readonly careerId = signal<number | null>(null);
  readonly studyPlanId = signal<number | null>(null);
  readonly plans = signal<StudyPlan[]>([]);
  readonly error = signal('');

  ngOnInit(): void {
    this.store.select(selectUser).pipe(filter(user => !!user), take(1), takeUntilDestroyed(this.destroyRef)).subscribe(user => {
      if (user?.role === UserRole.Alumno) {
        this.isStudent.set(true);
        this.loadStudentPlan();
      } else {
        this.loadCareers();
      }
    });
  }

  onCareerChange(value: string): void {
    this.careerId.set(value ? Number(value) : null);
    this.loadPlans();
  }

  onPlanChange(value: string): void {
    this.studyPlanId.set(value ? Number(value) : null);
  }

  planLabel(plan: StudyPlan): string {
    const state = plan.status === 'Draft' ? ' (borrador)' : plan.status === 'Archived' ? ' (archivado)' : '';
    return `${plan.name}${state}`;
  }

  /** Planes de la carrera elegida; por defecto, el vigente de versión más alta. */
  private loadPlans(): void {
    const careerId = this.careerId();
    this.plans.set([]);
    this.studyPlanId.set(null);
    if (careerId == null) return;
    this.careersApi.getStudyPlans(careerId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: plans => {
        const sorted = [...plans].sort((a, b) => b.versionNumber - a.versionNumber);
        this.plans.set(sorted);
        const current = sorted.find(plan => plan.isActive && plan.status === 'Active') ?? sorted[0];
        this.studyPlanId.set(current?.id ?? null);
      },
      error: () => this.error.set('No se pudieron cargar los planes de estudio de la carrera.')
    });
  }

  private loadStudentPlan(): void {
    this.students.getMyAcademicProgress().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: progress => {
        this.careerId.set(progress.careerId);
        this.studyPlanId.set(progress.studyPlanId);
      },
      error: () => this.error.set('No se pudo obtener tu carrera para mostrar el plan de estudios.')
    });
  }

  private loadCareers(): void {
    this.careersApi.getCareers().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: careers => {
        const active = careers.filter(career => career.isActive)
          .map(({ id, name }) => ({ id, name }))
          .sort((a, b) => a.name.localeCompare(b.name, 'es'));
        this.careers.set(active);
        if (active.length && this.careerId() == null) {
          this.careerId.set(active[0].id);
          this.loadPlans();
        }
      },
      error: () => this.error.set('No se pudieron cargar las carreras.')
    });
  }
}
