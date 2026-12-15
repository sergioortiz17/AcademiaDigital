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
}

/** Materia del primer desplegable (solo el nombre), agrupada por año de la carrera y período. */
export interface SubjectGroup {
  label: string;
  subjects: { courseId: number; name: string }[];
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

/** «1.º año · Mañana · 2026»; si falta año o turno, se agrega el código del curso para distinguirlo. */
export function courseLabel(o: SubjectOption): string {
  const parts = [o.yearNumber ? `${o.yearNumber}.º año` : null, o.shift, String(o.academicYear)];
  if (!o.yearNumber || !o.shift) parts.push(o.divisionCode);
  return parts.filter(Boolean).join(' · ');
}

function shiftOrder(shift: string | null): number {
  return shift === 'Mañana' ? 0 : shift === 'Noche' ? 1 : 2;
}
