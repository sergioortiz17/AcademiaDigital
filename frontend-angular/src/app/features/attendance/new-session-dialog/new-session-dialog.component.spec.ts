import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { NewSessionDialogComponent } from './new-session-dialog.component';

describe('NewSessionDialogComponent', () => {
  type Args = ConstructorParameters<typeof NewSessionDialogComponent>;
  const create = (data: Args[1]) => {
    const close = vi.fn();
    return { dialog: new NewSessionDialogComponent({ close } as unknown as Args[0], data), close };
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
