import { describe, expect, it } from 'vitest';
import { pickStaffDefaults } from './staff-defaults';

describe('pickStaffDefaults (Calificaciones del personal)', () => {
  const divisions = [
    { id: 1, academicYear: 2025, yearNumber: 1, shift: 'Mañana' },
    { id: 2, academicYear: 2026, yearNumber: 1, shift: 'Noche' },
    { id: 3, academicYear: 2026, yearNumber: 1, shift: 'Mañana' },
    { id: 4, academicYear: 2026, yearNumber: 2, shift: 'Mañana' }
  ];
  const plan = [
    { courseId: 10, yearNumber: 1, sortOrder: 2 },
    { courseId: 11, yearNumber: 1, sortOrder: 1 },
    { courseId: 20, yearNumber: 2, sortOrder: 10 }
  ];

  it('abre 1.º año, el curso de Mañana del ciclo actual y la primera materia del plan con comisión', () => {
    const sections = [
      { courseSectionId: 100, courseId: 10, divisionId: 3 },
      { courseSectionId: 101, courseId: 11, divisionId: 3 },
      { courseSectionId: 102, courseId: 11, divisionId: 1 }
    ];
    expect(pickStaffDefaults(divisions, plan, sections, 2026)).toEqual({ careerYear: 1, divisionId: 3, courseKey: 'section-101' });
  });

  it('si el curso de Mañana no tiene comisiones, prueba el de Noche y después el año siguiente', () => {
    expect(pickStaffDefaults(divisions, plan, [{ courseSectionId: 200, courseId: 10, divisionId: 2 }], 2026))
      .toEqual({ careerYear: 1, divisionId: 2, courseKey: 'section-200' });
    expect(pickStaffDefaults(divisions, plan, [{ courseSectionId: 300, courseId: 20, divisionId: 4 }], 2026))
      .toEqual({ careerYear: 2, divisionId: 4, courseKey: 'section-300' });
  });

  it('sin cursos del ciclo actual no elige nada', () => {
    expect(pickStaffDefaults(divisions, plan, [], 2030)).toBeNull();
  });
});
