/** Curso del personal (Administración, secretaría) que Calificaciones abre por defecto. */
export interface StaffDefaults {
  careerYear: number;
  divisionId: number;
  courseKey: string;
}

interface DivisionLike { id: number; academicYear: number; yearNumber: number; shift: string; isActive?: boolean; code?: string }
interface PlanCourseLike { courseId: number; yearNumber: number; sortOrder: number }
interface SectionLike { courseSectionId: number; courseId: number; divisionId: number | null }

/**
 * Primer año de la carrera, su curso del ciclo actual (Mañana antes que Noche) y la primera
 * materia de ese curso, en el orden del plan, que tenga comisión. null si falta alguno.
 */
export function pickStaffDefaults(
  divisions: DivisionLike[], planCourses: PlanCourseLike[], sections: SectionLike[], currentYear: number
): StaffDefaults | null {
  const shiftOrder = (shift: string) => (shift === 'Mañana' ? 0 : shift === 'Noche' ? 1 : 2);
  const years = [...new Set(planCourses.map(c => c.yearNumber))].sort((a, b) => a - b);
  for (const careerYear of years) {
    const courses = planCourses.filter(c => c.yearNumber === careerYear).sort((a, b) => a.sortOrder - b.sortOrder);
    const candidates = divisions
      .filter(d => d.isActive !== false && d.yearNumber === careerYear && d.academicYear === currentYear)
      .sort((a, b) => shiftOrder(a.shift) - shiftOrder(b.shift) || (a.code ?? '').localeCompare(b.code ?? ''));
    for (const division of candidates) {
      for (const course of courses) {
        const section = sections.find(s => s.courseId === course.courseId && s.divisionId === division.id);
        if (section) return { careerYear, divisionId: division.id, courseKey: `section-${section.courseSectionId}` };
      }
    }
  }
  return null;
}
