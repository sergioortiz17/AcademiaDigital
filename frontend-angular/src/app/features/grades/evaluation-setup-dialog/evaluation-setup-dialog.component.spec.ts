import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { EvaluationSetupDialogComponent, distributeWeights } from './evaluation-setup-dialog.component';

describe('distributeWeights', () => {
  it('splits 100% evenly and always adds up to exactly 100', () => {
    expect(distributeWeights(4)).toEqual([25, 25, 25, 25]);
    expect(distributeWeights(3)).toEqual([33.34, 33.33, 33.33]);
    for (let n = 1; n <= 20; n++) {
      const cents = distributeWeights(n).reduce((sum, w) => sum + Math.round(w * 100), 0);
      expect(cents).toBe(10000);
    }
  });
});

describe('Evaluation setup without manual weights', () => {
  let component: EvaluationSetupDialogComponent;
  let close: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    // Hoy fijo: las fechas de los casos no dependen del día en que se corren.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 0, 15, 10, 0, 0));
    close = vi.fn();
    type Args = ConstructorParameters<typeof EvaluationSetupDialogComponent>;
    component = new EvaluationSetupDialogComponent(
      { close } as unknown as Args[0],
      { detectChanges: vi.fn() } as unknown as Args[1]
    );
  });

  it('gives recoveries no weight and splits the rest evenly', () => {
    component.confirm();
    const sent = close.mock.calls[0][0] as { name: string; weightPercentage: number; isRecovery: boolean }[];
    expect(sent.filter(e => e.isRecovery).every(e => e.weightPercentage === 0)).toBe(true);
    expect(sent.filter(e => !e.isRecovery).map(e => e.weightPercentage)).toEqual([25, 25, 25, 25]);
  });

  it('redistributes when an instance becomes a recovery', () => {
    component.evaluations[0].isRecovery = true;
    component.onRecoveryToggle();
    expect(component.weights.filter(w => w > 0)).toEqual([33.34, 33.33, 33.33]);
  });

  it('rejects duplicated names with a clear message', () => {
    component.evaluations[1].name = '1era instancia';
    expect(component.isValid).toBe(false);
    expect(component.validationMessage).toContain('mismo nombre');
    component.confirm();
    expect(close).not.toHaveBeenCalled();
  });

  it('requires four instances for annual courses', () => {
    component.evaluations = component.evaluations.filter(e => e.name !== 'IEFI');
    expect(component.validationMessage).toContain('al menos 4');
  });

  it('does not allow a date before the previous instances', () => {
    component.evaluations[0].evaluationDate = new Date(2026, 4, 10);
    expect(component.minDateFor(1)).toEqual(new Date(2026, 4, 10));
    component.evaluations[1].evaluationDate = new Date(2026, 4, 1);
    expect(component.validationMessage).toContain('anterior');
    component.evaluations[1].evaluationDate = new Date(2026, 5, 1);
    expect(component.minDateFor(2)).toEqual(new Date(2026, 5, 1));
    expect(component.validationMessage).toBeNull();
  });

  afterEach(() => vi.useRealTimers());

  it('does not allow a new date before today', () => {
    component.evaluations[3].evaluationDate = new Date(2026, 0, 14);
    expect(component.validationMessage).toContain('anterior a hoy');
    expect(component.minDateForPicker(3)).toEqual(new Date(2026, 0, 15));
    component.evaluations[3].evaluationDate = new Date(2026, 0, 15);
    expect(component.validationMessage).toBeNull();
  });

  it('keeps a stored past date when editing the layout', () => {
    type Args = ConstructorParameters<typeof EvaluationSetupDialogComponent>;
    const edit = new EvaluationSetupDialogComponent(
      { close } as unknown as Args[0],
      { detectChanges: vi.fn() } as unknown as Args[1],
      {
        isAnnual: false,
        academicYear: 2025,
        evaluations: [
          { id: 1, name: '1er Parcial', weightPercentage: 50, maximumScore: 10, displayOrder: 1, isRecovery: false, evaluationDate: '2025-05-10' },
          { id: 2, name: '2do Parcial', weightPercentage: 50, maximumScore: 10, displayOrder: 2, isRecovery: false, evaluationDate: null }
        ]
      } as unknown as Args[2]
    );
    expect(edit.validationMessage).toBeNull();
    edit.evaluations[0].evaluationDate = new Date(2025, 4, 11);
    expect(edit.validationMessage).toContain('anterior a hoy');
  });

  it('requires at least one regular instance', () => {
    component.evaluations.forEach(e => (e.isRecovery = true));
    expect(component.validationMessage).toContain('al menos una instancia');
  });
});
