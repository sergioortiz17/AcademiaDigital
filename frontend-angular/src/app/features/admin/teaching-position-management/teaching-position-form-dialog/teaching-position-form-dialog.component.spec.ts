import { of } from 'rxjs';
import { describe, expect, it, vi } from 'vitest';
import { TeachingPositionFormDialogComponent } from './teaching-position-form-dialog.component';

function build(position: unknown = null) {
  const careers = {
    getCareers: () => of([]),
    getStudyPlans: () => of([
      { id: 1, status: 'Archived', isActive: false },
      { id: 2, status: 'Active', isActive: true }
    ]),
    getStudyPlanCourses: vi.fn(() => of([
      { courseId: 10, semester: 1, isAnnual: true },
      { courseId: 11, semester: 2, isAnnual: false }
    ]))
  };
  const component = new TeachingPositionFormDialogComponent(
    { close: vi.fn() } as never, {} as never, { position } as never, careers as never,
    { getCoursesByCareer: () => of([]) } as never, { getCommissions: () => of([]) } as never,
    { detectChanges: vi.fn() } as never);
  return { component, careers };
}

describe('TeachingPositionFormDialogComponent', () => {
  it('toma el período de la materia del plan vigente', () => {
    const { component, careers } = build();
    component.selectedCareerId = 1;
    component.onCareerChange();
    expect(careers.getStudyPlanCourses).toHaveBeenCalledWith(2);

    component.courseId = 11;
    component.onCourseChange();
    expect(component.isAnnual).toBe(false);
    expect(component.semester).toBe(2);

    component.courseId = 10;
    component.onCourseChange();
    expect(component.isAnnual).toBe(true);
    expect(component.semester).toBe(1);
  });

  it('al editar muestra el período de la comisión', () => {
    expect(build({ semester: 1, isAnnual: true }).component.isAnnual).toBe(true);
    expect(build({ semester: 2, isAnnual: false }).component.isAnnual).toBe(false);
  });
});
