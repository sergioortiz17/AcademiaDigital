import { periodLabel } from '../../../core/utils/academic-labels';

/** Una comisión elegible: con planilla de notas o solo asignada. */
export interface SubjectOption {
  key: string;
  sectionId: number;
  gradebookId: number | null;
  courseId: number;
  courseName: string;
  yearNumber: number | null;
  semester: number;
  isAnnual: boolean;
  shift: string | null;
  academicYear: number;
  divisionCode: string | null;
  /** Carrera del curso; null si no se conoce (se muestra con cualquier carrera). */
  careerId: number | null;
}

/** Materia del primer desplegable (solo el nombre), agrupada por año de la carrera y período. */
export interface SubjectGroup {
  label: string;
  /** available = false: la materia está en el plan pero no tiene cursos para mostrar. */
  subjects: { courseId: number; name: string; available?: boolean }[];
}

/** Materia del plan de estudio, con su número de orden y régimen. */
export interface PlanSubject {
  courseId: number;
  courseName: string;
  yearNumber: number;
  semester: number;
  isAnnual: boolean;
  sortOrder: number;
}

/**
 * Arma el desplegable como el plan de estudio: por año, primero las anuales y después cada
 * cuatrimestre, en el orden del plan («6. Aproximación al mundo del trabajo»).
 */
export function groupByPlan(plan: PlanSubject[], options: SubjectOption[]): SubjectGroup[] {
  const withCourses = new Set(options.map(o => o.courseId));
  const block = (s: PlanSubject) => (s.isAnnual ? 0 : s.semester);
  const sorted = [...plan].sort((a, b) => a.yearNumber - b.yearNumber || block(a) - block(b) || a.sortOrder - b.sortOrder);
  const groups = new Map<string, SubjectGroup>();
  for (const s of sorted) {
    const period = s.isAnnual ? 'Anuales' : periodLabel(s.semester, false);
    const label = `${s.yearNumber}.º año · ${period}`;
    if (!groups.has(label)) groups.set(label, { label, subjects: [] });
    groups.get(label)!.subjects.push({ courseId: s.courseId, name: `${s.sortOrder}. ${s.courseName}`, available: withCourses.has(s.courseId) });
  }
  return [...groups.values()];
}

/** Comisiones de las materias del plan. */
export function ofPlan(options: SubjectOption[], plan: PlanSubject[]): SubjectOption[] {
  const ids = new Set(plan.map(s => s.courseId));
  return options.filter(o => ids.has(o.courseId));
}

/** «1C», «2C» o «Anual». */
export function periodShort(o: Pick<SubjectOption, 'semester' | 'isAnnual'>): string {
  return o.isAnnual ? 'Anual' : `${o.semester}C`;
}

/** Agrupa las materias sin repetir: «1.º año · 1.er cuatrimestre» → nombres. Sin año, solo el período. */
export function groupSubjects(options: SubjectOption[]): SubjectGroup[] {
  const order = (o: SubjectOption) => [o.yearNumber ?? 99, o.isAnnual ? 0 : o.semester];
  const sorted = [...options].sort((a, b) => {
    const [ya, pa] = order(a); const [yb, pb] = order(b);
    return ya - yb || pa - pb || a.courseName.localeCompare(b.courseName);
  });
  const groups = new Map<string, SubjectGroup>();
  const seen = new Set<number>();
  for (const o of sorted) {
    if (seen.has(o.courseId)) continue;
    seen.add(o.courseId);
    const period = periodLabel(o.semester, o.isAnnual);
    const label = o.yearNumber ? `${o.yearNumber}.º año · ${period}` : period;
    if (!groups.has(label)) groups.set(label, { label, subjects: [] });
    groups.get(label)!.subjects.push({ courseId: o.courseId, name: o.courseName });
  }
  return [...groups.values()];
}

/** Cursos de una materia, ordenados por ciclo, año y turno. */
export function coursesOf(options: SubjectOption[], courseId: number | null): SubjectOption[] {
  return options
    .filter(o => o.courseId === courseId)
    .sort((a, b) => b.academicYear - a.academicYear || (a.yearNumber ?? 99) - (b.yearNumber ?? 99)
      || shiftOrder(a.shift) - shiftOrder(b.shift) || (a.divisionCode ?? '').localeCompare(b.divisionCode ?? ''));
}

/** «1.º año · Mañana · 2026 · 1C»; si falta año o turno, se agrega el código del curso para distinguirlo. */
export function courseLabel(o: SubjectOption): string {
  const parts = [o.yearNumber ? `${o.yearNumber}.º año` : null, o.shift, String(o.academicYear), periodShort(o)];
  if (!o.yearNumber || !o.shift) parts.push(o.divisionCode);
  return parts.filter(Boolean).join(' · ');
}

function shiftOrder(shift: string | null): number {
  return shift === 'Mañana' ? 0 : shift === 'Noche' ? 1 : 2;
}

/** Comisiones de la carrera elegida (las de carrera desconocida se muestran siempre). */
export function ofCareer(options: SubjectOption[], careerId: number | null): SubjectOption[] {
  return careerId == null ? options : options.filter(o => o.careerId == null || o.careerId === careerId);
}
