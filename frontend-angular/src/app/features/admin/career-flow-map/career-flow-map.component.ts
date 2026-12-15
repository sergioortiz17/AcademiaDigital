import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatSelectModule } from '@angular/material/select';
import { MatTooltipModule } from '@angular/material/tooltip';
import { catchError, of } from 'rxjs';
import {
  AcademicMapCareer, AcademicMapCourse, AcademicMapPlan, AcademicMapSubject, Campus, CareerService
} from '../../../core/services/career.service';
import { periodLabel } from '../../../core/utils/academic-labels';
import { pickDefaultCareer } from '../../../core/utils/default-career';
import { GradebookService, SectionStudent } from '../../../core/services/gradebook.service';
import { FlowNode, NODE_WIDTH, StudentScope, layoutFlow, scopeMap } from './flow-layout';

/**
 * Gestión de Carreras → Flujo de trabajo: mapa de carrera → plan de estudio → curso → materias,
 * con alumnos por curso y por materia. Lienzo con desplazamiento (arrastrar) y zoom (rueda).
 * Al elegir un nodo se abre el panel derecho, que se puede contraer.
 */
@Component({
  selector: 'app-career-flow-map',
  standalone: true,
  imports: [CommonModule, FormsModule, MatButtonModule, MatButtonToggleModule, MatFormFieldModule, MatIconModule, MatSelectModule, MatTooltipModule],
  templateUrl: './career-flow-map.component.html',
  styleUrls: ['./career-flow-map.component.scss']
})
export class CareerFlowMapComponent {
  private readonly careers = inject(CareerService);
  private readonly gradebooks = inject(GradebookService);
  private readonly viewport = viewChild.required<ElementRef<HTMLElement>>('viewport');

  readonly nodeWidth = NODE_WIDTH;
  readonly academicYear = signal(new Date().getFullYear());
  readonly academicYears = [this.academicYear() - 1, this.academicYear(), this.academicYear() + 1];
  readonly campuses = signal<Campus[]>([]);
  readonly campusId = signal<number | null>(null);
  readonly map = signal<AcademicMapCareer[]>([]);
  /** Carrera que se dibuja; por defecto, Desarrollo de Software. */
  readonly careerId = signal<number | null>(null);
  /** Actuales (por defecto): en cada materia, solo los alumnos del curso. Histórico: todos los inscriptos. */
  readonly scope = signal<StudentScope>('current');
  readonly visibleCareers = computed(() => scopeMap(this.map().filter(c => c.careerId === this.careerId()), this.scope()));
  readonly expanded = signal<ReadonlySet<number>>(new Set());
  readonly selectedId = signal<string | null>(null);
  readonly panelCollapsed = signal(false);
  readonly loading = signal(false);
  readonly error = signal('');

  /** Alumnos de la materia elegida en el panel (se piden al elegirla y se guardan por comisión). */
  private readonly allSubjectStudents = signal<SectionStudent[] | null>(null);
  /** Lista del panel: con Actuales, solo los alumnos asignados al curso de la materia. */
  readonly subjectStudents = computed(() => {
    const students = this.allSubjectStudents();
    const node = this.selected();
    if (!students || this.scope() === 'history' || node?.kind !== 'subject' || !node.parent) return students;
    const ids = new Set((node.parent.data as AcademicMapCourse).studentIds);
    return students.filter(s => ids.has(s.studentId));
  });
  readonly subjectStudentsError = signal('');
  private readonly studentsCache = new Map<number, SectionStudent[]>();

  readonly scale = signal(0.9);
  readonly offset = signal({ x: 40, y: 40 });
  private drag: { x: number; y: number; ox: number; oy: number } | null = null;

  readonly graph = computed(() => layoutFlow(this.visibleCareers(), this.expanded()));
  readonly selected = computed(() => this.graph().nodes.find(n => n.id === this.selectedId()) ?? null);
  readonly transform = computed(() => `translate(${this.offset().x}px, ${this.offset().y}px) scale(${this.scale()})`);

  constructor() {
    this.careers.getCampuses().pipe(catchError(() => of([] as Campus[]))).subscribe(campuses => this.campuses.set(campuses));
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.error.set('');
    this.careers.getAcademicMap(this.academicYear(), this.campusId()).subscribe({
      next: map => {
        this.map.set(map);
        this.careerId.set(defaultCareerId(map, this.careerId()));
        this.selectedId.set(null);
        this.loading.set(false);
        queueMicrotask(() => this.fit());
      },
      error: () => {
        this.error.set('No se pudo cargar el mapa de carreras.');
        this.loading.set(false);
      }
    });
  }

  onFilterChange(): void {
    this.expanded.set(new Set());
    this.load();
  }

  onCareerChange(id: number): void {
    this.careerId.set(id);
    this.expanded.set(new Set());
    this.selectedId.set(null);
    queueMicrotask(() => this.fit());
  }

  /** Elegir un nodo abre el panel; en un curso, además abre o cierra sus materias. */
  select(node: FlowNode, event: Event): void {
    event.stopPropagation();
    this.selectedId.set(node.id);
    this.panelCollapsed.set(false);
    if (node.kind === 'subject') this.loadSubjectStudents((node.data as AcademicMapSubject).courseSectionId);
    if (node.kind === 'course') {
      const id = (node.data as AcademicMapCourse).divisionId;
      const next = new Set(this.expanded());
      if (next.has(id)) next.delete(id); else next.add(id);
      this.expanded.set(next);
    }
  }

  expandAll(open: boolean): void {
    this.expanded.set(open
      ? new Set(this.visibleCareers().flatMap(c => c.plans.flatMap(p => p.courses.map(k => k.divisionId))))
      : new Set());
    queueMicrotask(() => this.fit());
  }

  closePanel(): void { this.selectedId.set(null); }

  private loadSubjectStudents(sectionId: number): void {
    this.subjectStudentsError.set('');
    const cached = this.studentsCache.get(sectionId);
    this.allSubjectStudents.set(cached ?? null);
    if (cached) return;
    this.gradebooks.getSectionStudents(sectionId).subscribe({
      next: students => {
        const sorted = [...students].sort((a, b) => a.studentName.localeCompare(b.studentName));
        this.studentsCache.set(sectionId, sorted);
        if (this.selected()?.kind === 'subject' && this.asSubject(this.selected()!).courseSectionId === sectionId) this.allSubjectStudents.set(sorted);
      },
      error: () => this.subjectStudentsError.set('No se pudieron cargar los alumnos de la materia.')
    });
  }

  // --- Lienzo: arrastrar para mover, rueda para acercar/alejar ---
  onPointerDown(event: PointerEvent): void {
    if ((event.target as HTMLElement).closest('.node')) return;
    this.drag = { x: event.clientX, y: event.clientY, ox: this.offset().x, oy: this.offset().y };
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
  }

  onPointerMove(event: PointerEvent): void {
    if (!this.drag) return;
    this.offset.set({ x: this.drag.ox + event.clientX - this.drag.x, y: this.drag.oy + event.clientY - this.drag.y });
  }

  onPointerUp(): void { this.drag = null; }

  onWheel(event: WheelEvent): void {
    event.preventDefault();
    const rect = this.viewport().nativeElement.getBoundingClientRect();
    this.zoomAt(event.deltaY < 0 ? 1.1 : 1 / 1.1, event.clientX - rect.left, event.clientY - rect.top);
  }

  zoom(factor: number): void {
    const rect = this.viewport().nativeElement.getBoundingClientRect();
    this.zoomAt(factor, rect.width / 2, rect.height / 2);
  }

  private zoomAt(factor: number, cx: number, cy: number): void {
    const scale = Math.min(2, Math.max(0.25, this.scale() * factor));
    const ratio = scale / this.scale();
    const { x, y } = this.offset();
    this.offset.set({ x: cx - (cx - x) * ratio, y: cy - (cy - y) * ratio });
    this.scale.set(scale);
  }

  /** Ajusta el mapa entero a la pantalla. */
  fit(): void {
    const { width, height } = this.graph();
    const element = this.viewport().nativeElement;
    if (!width || !height || !element.clientWidth) return;
    const scale = Math.min(1.1, Math.max(0.25, Math.min((element.clientWidth - 80) / width, (element.clientHeight - 80) / height)));
    this.scale.set(scale);
    this.offset.set({ x: (element.clientWidth - width * scale) / 2, y: Math.max(30, (element.clientHeight - height * scale) / 2) });
  }

  // --- Panel derecho ---
  asCareer(node: FlowNode): AcademicMapCareer { return node.data as AcademicMapCareer; }
  asPlan(node: FlowNode): AcademicMapPlan { return node.data as AcademicMapPlan; }
  asCourse(node: FlowNode): AcademicMapCourse { return node.data as AcademicMapCourse; }
  asSubject(node: FlowNode): AcademicMapSubject { return node.data as AcademicMapSubject; }

  period(subject: AcademicMapSubject): string { return periodLabel(subject.semester, subject.isAnnual); }

  /** Ancho de la barra de alumnos de una materia, relativo a la materia con más alumnos del curso. */
  barWidth(subject: AcademicMapSubject, course: AcademicMapCourse): number {
    const max = Math.max(1, ...course.subjects.map(s => s.studentCount));
    return Math.round((subject.studentCount / max) * 100);
  }

  readonly kindLabel: Record<FlowNode['kind'], string> = { career: 'Carrera', plan: 'Plan de estudio', course: 'Curso', subject: 'Materia' };
  readonly kindIcon: Record<FlowNode['kind'], string> = { career: 'school', plan: 'account_tree', course: 'groups', subject: 'menu_book' };
}

/** Mantiene la carrera elegida si sigue en el mapa; si no, Desarrollo de Software o la primera. */
export function defaultCareerId(careers: AcademicMapCareer[], current: number | null): number | null {
  if (careers.some(c => c.careerId === current)) return current;
  return pickDefaultCareer(careers, c => c.careerName)?.careerId ?? null;
}
