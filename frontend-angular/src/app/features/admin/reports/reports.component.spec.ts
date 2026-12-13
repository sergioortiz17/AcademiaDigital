import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { provideUiTour } from 'ngx-ui-tour-md-menu';
import { describe, expect, it } from 'vitest';
import { AdminModule } from '../admin.module';
import { ReportsComponent } from './reports.component';

const wait = (ms: number) => new Promise<void>(resolve => setTimeout(resolve, ms));

// jsdom no trae ResizeObserver (lo usa Angular Material).
(globalThis as { ResizeObserver?: unknown }).ResizeObserver ??= class {
  observe() {}
  unobserve() {}
  disconnect() {}
};

/** Lecturas de los getters a partir de las cuales se corta: una pantalla sana lee unas pocas decenas. */
const RUNAWAY_READS = 500;

/**
 * Regresión: al elegir una fecha en Reportes la pestaña quedaba colgada. Los getters fromDate/toDate
 * armaban un Date nuevo en cada lectura; con [(ngModel)] y [min] enlazados a un datepicker, Angular
 * veía un valor distinto en cada ciclo de detección de cambios y reprogramaba otro, sin fin.
 * (Sin fecha elegida el getter devuelve null, que es estable: el bucle aparece al elegir una.)
 *
 * Si el bucle vuelve, el getter se corta con un error en vez de colgar el runner de tests.
 */
describe('ReportsComponent', () => {
  it('la detección de cambios se estabiliza después de elegir fechas (sin bucle por ngModel)', async () => {
    const names = ['fromDate', 'toDate'] as const;
    const originals = names.map(name => Object.getOwnPropertyDescriptor(ReportsComponent.prototype, name)!);
    let reads = 0;
    names.forEach((name, i) => {
      Object.defineProperty(ReportsComponent.prototype, name, {
        ...originals[i],
        get(this: ReportsComponent) {
          reads++;
          if (reads > RUNAWAY_READS) throw new Error(`fromDate/toDate se leyeron más de ${RUNAWAY_READS} veces: bucle de detección de cambios`);
          return originals[i].get!.call(this);
        }
      });
    });

    try {
      await TestBed.configureTestingModule({
        imports: [AdminModule],
        providers: [
          provideHttpClient(),
          provideHttpClientTesting(),
          provideRouter([]),
          provideUiTour(),
          { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({}) } } }
        ]
      }).compileComponents();

      const fixture = TestBed.createComponent(ReportsComponent);
      fixture.detectChanges();
      await wait(200);

      // El usuario escribe "desde" y "hasta" en los campos de fecha (DD/MM/AAAA).
      const inputs = (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLInputElement>('input.mat-datepicker-input');
      expect(inputs.length, 'campos de fecha').toBe(2);
      for (const [input, text] of [[inputs[0], '15/01/2026'], [inputs[1], '30/06/2026']] as const) {
        input.value = text;
        input.dispatchEvent(new Event('input'));
        await wait(50);
      }
      expect(fixture.componentInstance.filter.from, 'desde').toBe('2026-01-15');

      await wait(500); // deja que se asiente
      const before = reads;
      await wait(1000);
      const growth = reads - before;

      expect(reads, 'lecturas totales').toBeLessThanOrEqual(RUNAWAY_READS);
      expect(growth, 'lecturas en el último segundo').toBeLessThan(10);
    } finally {
      names.forEach((name, i) => Object.defineProperty(ReportsComponent.prototype, name, originals[i]));
    }
  });
});
