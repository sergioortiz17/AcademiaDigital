import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Store } from '@ngrx/store';
import { filter, take } from 'rxjs';
import { Career, CareerService } from '../../core/services/career.service';
import { StudentService } from '../../core/services/student.service';
import { selectUser } from '../../store/account/account.selectors';
import { UserRole } from '../../store/account/account.actions';

/**
 * Plan de estudios. El alumno ve el plan de su carrera; docentes y personal eligen la carrera.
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
        if (active.length && this.careerId() == null) this.careerId.set(active[0].id);
      },
      error: () => this.error.set('No se pudieron cargar las carreras.')
    });
  }
}
