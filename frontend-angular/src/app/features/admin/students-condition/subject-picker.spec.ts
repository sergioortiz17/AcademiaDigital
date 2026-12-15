import { describe, expect, it } from 'vitest';
import { PlanSubject, SubjectOption, courseLabel, coursesOf, groupByPlan, groupSubjects, ofCareer, ofPlan } from './subject-picker';

const opt = (sectionId: number, courseId: number, courseName: string, yearNumber: number | null, shift: string | null, semester = 1): SubjectOption =>
  ({ key: `s${sectionId}`, sectionId, gradebookId: null, courseId, courseName, yearNumber, semester, isAnnual: false, shift, academicYear: 2026, divisionCode: `DS-${sectionId}`, careerId: courseId === 30 ? 2 : 1 });

describe('selector de materia y curso (Alumnos)', () => {
  const options = [
    opt(1, 10, 'Base de datos', 1, 'Noche'),
    opt(2, 10, 'Base de datos', 1, 'Mañana'),
    opt(3, 20, 'Arquitectura', 1, 'Mañana'),
    opt(4, 30, 'Redes', 2, 'Mañana', 2)
  ];

  it('muestra cada materia una sola vez, agrupada por año y cuatrimestre', () => {
    expect(groupSubjects(options)).toEqual([
      { label: '1.º año · 1.er cuatrimestre', subjects: [{ courseId: 20, name: 'Arquitectura' }, { courseId: 10, name: 'Base de datos' }] },
      { label: '2.º año · 2.º cuatrimestre', subjects: [{ courseId: 30, name: 'Redes' }] }
    ]);
  });

  it('lista los cursos de la materia con Mañana antes que Noche', () => {
    expect(coursesOf(options, 10).map(courseLabel)).toEqual(['1.º año · Mañana · 2026 · 1C', '1.º año · Noche · 2026 · 1C']);
  });

  it('sin año de la carrera agrupa solo por período y distingue el curso por su código', () => {
    const teacher = opt(5, 40, 'Ética', null, 'Noche');
    expect(groupSubjects([teacher])[0].label).toBe('1.er cuatrimestre');
    expect(courseLabel(teacher)).toBe('Noche · 2026 · 1C · DS-5');
  });

  it('filtra por carrera y deja las de carrera desconocida', () => {
    const unknown = { ...opt(9, 50, 'Inglés', 1, 'Noche'), careerId: null };
    expect(ofCareer([...options, unknown], 2).map(o => o.sectionId)).toEqual([4, 9]);
    expect(ofCareer(options, null)).toHaveLength(4);
  });

  it('arma el desplegable como el plan: anuales primero, después cada cuatrimestre, en el orden del plan', () => {
    const plan: PlanSubject[] = [
      { courseId: 30, courseName: 'Redes', yearNumber: 2, semester: 2, isAnnual: false, sortOrder: 16 },
      { courseId: 20, courseName: 'Arquitectura', yearNumber: 1, semester: 2, isAnnual: false, sortOrder: 7 },
      { courseId: 10, courseName: 'Base de datos', yearNumber: 1, semester: 1, isAnnual: true, sortOrder: 4 },
      { courseId: 60, courseName: 'Aproximación', yearNumber: 1, semester: 1, isAnnual: false, sortOrder: 6 }
    ];
    expect(groupByPlan(plan, options)).toEqual([
      { label: '1.º año · Anuales', subjects: [{ courseId: 10, name: '4. Base de datos', available: true }] },
      { label: '1.º año · 1.er cuatrimestre', subjects: [{ courseId: 60, name: '6. Aproximación', available: false }] },
      { label: '1.º año · 2.º cuatrimestre', subjects: [{ courseId: 20, name: '7. Arquitectura', available: true }] },
      { label: '2.º año · 2.º cuatrimestre', subjects: [{ courseId: 30, name: '16. Redes', available: true }] }
    ]);
    expect(ofPlan(options, plan.slice(0, 2)).map(o => o.sectionId)).toEqual([3, 4]);
  });
});
