import { AcademicMapCareer, AcademicMapCourse, AcademicMapPlan, AcademicMapSubject } from '../../../core/services/career.service';

export type FlowKind = 'career' | 'plan' | 'course' | 'subject';

export interface FlowNode {
  id: string;
  kind: FlowKind;
  x: number;
  y: number;
  height: number;
  title: string;
  subtitle: string;
  /** Alumnos (cursos, planes y materias); null en la carrera. */
  students: number | null;
  /** Materias del curso (para el chip «9 materias»). */
  childCount: number;
  expanded: boolean;
  data: AcademicMapCareer | AcademicMapPlan | AcademicMapCourse | AcademicMapSubject;
  parent?: FlowNode;
}

export interface FlowEdge { id: string; path: string; kind: FlowKind; }

export const NODE_WIDTH = 236;
const COLUMN_GAP = 92;
const HEIGHTS: Record<FlowKind, number> = { career: 84, plan: 84, course: 84, subject: 62 };
const ROW_GAP = 18;

/**
 * Árbol de izquierda a derecha: carrera → plan → curso → materias (solo de los cursos abiertos).
 * Cada hoja ocupa una fila y cada padre queda centrado sobre sus hijos.
 */
export function layoutFlow(careers: AcademicMapCareer[], expandedCourses: ReadonlySet<number>): { nodes: FlowNode[]; edges: FlowEdge[]; width: number; height: number } {
  const nodes: FlowNode[] = [];
  const edges: FlowEdge[] = [];
  let cursor = 0;

  const place = (node: Omit<FlowNode, 'x' | 'y'>, level: number, children: (() => FlowNode)[]): FlowNode => {
    const placed = children.map(build => build());
    const y = placed.length
      ? (placed[0].y + placed[0].height / 2 + placed[placed.length - 1].y + placed[placed.length - 1].height / 2) / 2 - node.height / 2
      : (cursor += node.height + ROW_GAP) - node.height - ROW_GAP;
    const full: FlowNode = { ...node, x: level * (NODE_WIDTH + COLUMN_GAP), y };
    for (const child of placed) {
      child.parent = full;
      edges.push({ id: `${full.id}>${child.id}`, kind: child.kind, path: curve(full, child) });
    }
    nodes.push(full);
    return full;
  };

  for (const career of careers) {
    place({
      id: `career-${career.careerId}`, kind: 'career', height: HEIGHTS.career, title: career.careerName,
      subtitle: `${career.plans.length} plan(es) de estudio`, students: null, childCount: career.plans.length,
      expanded: true, data: career
    }, 0, career.plans.map(plan => () => place({
      id: `plan-${plan.planId}`, kind: 'plan', height: HEIGHTS.plan, title: plan.name,
      subtitle: plan.isActive ? 'Vigente' : (plan.status === 'Draft' ? 'Borrador' : 'Archivado'),
      students: plan.studentCount, childCount: plan.courses.length, expanded: true, data: plan
    }, 1, plan.courses.map(course => () => {
      const open = expandedCourses.has(course.divisionId);
      return place({
        id: `course-${course.divisionId}`, kind: 'course', height: HEIGHTS.course, title: `${course.yearNumber}.º año · ${course.shift}`,
        subtitle: [course.code, course.campusName].filter(Boolean).join(' · '),
        students: course.studentCount, childCount: course.subjects.length, expanded: open, data: course
      }, 2, open ? course.subjects.map(subject => () => place({
        id: `subject-${subject.courseSectionId}`, kind: 'subject', height: HEIGHTS.subject, title: subject.courseName,
        subtitle: subject.teacherName ?? 'Sin docente', students: subject.studentCount, childCount: 0, expanded: false, data: subject
      }, 3, [])) : []);
    }))));
    cursor += ROW_GAP * 2; // aire entre carreras
  }

  const width = nodes.reduce((max, n) => Math.max(max, n.x + NODE_WIDTH), 0);
  const height = nodes.reduce((max, n) => Math.max(max, n.y + n.height), 0);
  return { nodes, edges, width, height };
}

/** Curva tipo n8n: sale del borde derecho del padre y entra por el izquierdo del hijo. */
function curve(from: FlowNode, to: FlowNode): string {
  const x1 = from.x + NODE_WIDTH;
  const y1 = from.y + from.height / 2;
  const x2 = to.x;
  const y2 = to.y + to.height / 2;
  const bend = (x2 - x1) / 2;
  return `M ${x1} ${y1} C ${x1 + bend} ${y1}, ${x2 - bend} ${y2}, ${x2} ${y2}`;
}

/** Actuales: solo los alumnos del curso. Histórico: todos los inscriptos, con recursantes de otros cursos. */
export type StudentScope = 'current' | 'history';

/** Devuelve el mapa con el conteo de cada materia según el alcance elegido (no modifica el original). */
export function scopeMap(careers: AcademicMapCareer[], scope: StudentScope): AcademicMapCareer[] {
  if (scope === 'history') return careers;
  return careers.map(career => ({
    ...career,
    plans: career.plans.map(plan => ({
      ...plan,
      courses: plan.courses.map(course => ({
        ...course,
        subjects: course.subjects.map(subject => ({ ...subject, studentCount: subject.currentStudentCount }))
      }))
    }))
  }));
}
