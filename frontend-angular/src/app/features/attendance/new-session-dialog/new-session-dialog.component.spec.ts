import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { of } from 'rxjs';
import { NewSessionDialogComponent } from './new-session-dialog.component';

describe('NewSessionDialogComponent', () => {
  type Args = ConstructorParameters<typeof NewSessionDialogComponent>;
  const create = (data: Args[1]) => {
    const close = vi.fn();
    const holidays = [{ date: '2026-11-11', isHoliday: true, eventType: 'Feriado', scope: 'Global' }];
    const calendar = { getEvents: () => of({ success: true, data: holidays }) } as unknown as Args[2];
    const cdr = { markForCheck: vi.fn() } as unknown as Args[3];
    return { dialog: new NewSessionDialogComponent({ close } as unknown as Args[0], data, calendar, cdr), close };
  };

  beforeEach(() => { vi.useFakeTimers(); vi.setSystemTime(new Date(2026, 10, 21, 10, 0)); });
  afterEach(() => vi.useRealTimers());

  it('starts with today picked for the teacher and nothing for Administration', () => {
    expect(create({ courseSectionId: 1 }).dialog.selectedDates).toEqual(['2026-11-21']);
    expect(create({ courseSectionId: 1, administration: true }).dialog.selectedDates).toEqual([]);
  });

  it('limits the teacher to the last 48 hours and blocks future dates', () => {
    const { dialog } = create({ courseSectionId: 1 });
    expect(dialog.dateFilter(new Date(2026, 10, 19))).toBe(true);
    expect(dialog.dateFilter(new Date(2026, 10, 15))).toBe(false);
    expect(dialog.dateFilter(new Date(2026, 10, 22))).toBe(false);
  });

  it('lets Administration pick any past day of the cycle', () => {
    const { dialog } = create({ courseSectionId: 1, administration: true, academicYear: 2026 });
    expect(dialog.dateFilter(new Date(2026, 2, 10))).toBe(true);
    expect(dialog.dateFilter(new Date(2025, 11, 10))).toBe(false);
  });

  it('blocks days before the assignment and days with a full-day class', () => {
    const { dialog } = create({
      courseSectionId: 1, administration: true, assignmentStartedOn: '2026-11-10', existingFullDays: ['2026-11-12']
    });
    expect(dialog.dateFilter(new Date(2026, 10, 9))).toBe(false);
    expect(dialog.dateFilter(new Date(2026, 10, 12))).toBe(false);
    expect(dialog.dateFilter(new Date(2026, 10, 13))).toBe(true);
  });

  it('explains why the days cannot be created yet', () => {
    const { dialog } = create({ courseSectionId: 1 });
    expect(dialog.timeHint).toContain('24 horas');
    dialog.startTime = '09:00';
    expect(dialog.timeHint).toContain('la hora de fin');
    dialog.endTime = '09:00';
    expect(dialog.timeHint).toContain('posterior');
    expect(dialog.isValid).toBe(false);
    dialog.endTime = '10:20';
    expect(dialog.timeHint).toBeNull();
    expect(dialog.isValid).toBe(true);
  });

  it('fills dates and times from the fixed schedule, skipping classes already created', () => {
    const { dialog, close } = create({
      courseSectionId: 7, administration: true, academicYear: 2026, defaultDate: new Date(2026, 10, 21),
      existingClasses: ['2026-11-02 18:00'],
      schedule: {
        courseSectionId: 7, startsOn: '2026-11-01', endsOn: '2026-11-30',
        blocks: [
          { dayOfWeek: 1, startTime: '18:00:00', endTime: '19:20:00', units: 2 },
          { dayOfWeek: 3, startTime: '20:00:00', endTime: '21:20:00', units: 1 }
        ]
      }
    });
    dialog.pickScheduledMonth();
    // El lunes 2 ya existe, el miércoles 11 es feriado (en esta prueba) y después del 21 es futuro.
    expect(dialog.monthNote).toContain('11/11');
    expect(dialog.selectedDates).toEqual(['2026-11-04', '2026-11-09', '2026-11-16', '2026-11-18']);
    expect(dialog.isValid).toBe(true);
    dialog.toggleDate(new Date(2026, 10, 10));
    expect(dialog.needsTimes).toBe(true);
    expect(dialog.isValid).toBe(false);
    dialog.removeDate('2026-11-10');
    dialog.confirm();
    expect(close.mock.calls[0][0][1]).toEqual({
      courseSectionId: 7, sessionDate: '2026-11-09', scope: 'ClassHour', units: 2, startTime: '18:00:00', endTime: '19:20:00'
    });
    expect(close.mock.calls[0][0]).toHaveLength(4);
  });

  it('returns one class-hour request per picked date', () => {
    const { dialog, close } = create({ courseSectionId: 7, administration: true });
    dialog.toggleDate(new Date(2026, 10, 18));
    dialog.toggleDate(new Date(2026, 10, 12));
    expect(dialog.isValid).toBe(false);
    dialog.startTime = '08:00';
    dialog.endTime = '09:20';
    dialog.units = 2;
    dialog.confirm();
    expect(close).toHaveBeenCalledWith([
      { courseSectionId: 7, sessionDate: '2026-11-12', scope: 'ClassHour', units: 2, startTime: '08:00:00', endTime: '09:20:00' },
      { courseSectionId: 7, sessionDate: '2026-11-18', scope: 'ClassHour', units: 2, startTime: '08:00:00', endTime: '09:20:00' }
    ]);
  });
});
