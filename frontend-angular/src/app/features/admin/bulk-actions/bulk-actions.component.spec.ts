import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { provideUiTour } from 'ngx-ui-tour-md-menu';
import { describe, expect, it } from 'vitest';
import { AdminModule } from '../admin.module';
import { BulkActionsComponent } from './bulk-actions.component';

const wait = (ms: number) => new Promise<void>(resolve => setTimeout(resolve, ms));

// jsdom no trae ResizeObserver (lo usa Angular Material).
(globalThis as { ResizeObserver?: unknown }).ResizeObserver ??= class {
  observe() {}
  unobserve() {}
  disconnect() {}
};

/** Lecturas del getter a partir de las cuales se corta: una pantalla sana lee unas pocas decenas. */
const RUNAWAY_READS = 500;

/**
 * Regresión: Acciones masivas dejaba toda la pestaña colgada al abrirla. El getter graduatedOnDate
 * armaba un Date nuevo en cada lectura; enlazado con [(ngModel)] a un datepicker, ngModel veía un
 * valor distinto en cada ciclo de detección de cambios, lo reasignaba y reprogramaba otro ciclo,
 * sin fin (la app es zoneless, así que nada lo frena).
 *
 * Si el bucle vuelve, el getter se corta con un error en vez de colgar el runner de tests.
 */
describe('BulkActionsComponent', () => {
  it('la detección de cambios se estabiliza al abrir la pantalla (sin bucle por ngModel)', async () => {
    const original = Object.getOwnPropertyDescriptor(BulkActionsComponent.prototype, 'graduatedOnDate')!;
    let reads = 0;
    Object.defineProperty(BulkActionsComponent.prototype, 'graduatedOnDate', {
      ...original,
      get(this: BulkActionsComponent) {
        reads++;
        if (reads > RUNAWAY_READS) throw new Error(`graduatedOnDate se leyó más de ${RUNAWAY_READS} veces: bucle de detección de cambios`);
        return original.get!.call(this);
      }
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

      const fixture = TestBed.createComponent(BulkActionsComponent);
      fixture.detectChanges();

      await wait(500); // deja que se asiente la renderización inicial
      const before = reads;
      await wait(1000);
      const growth = reads - before;

      expect(reads, 'lecturas totales').toBeLessThanOrEqual(RUNAWAY_READS);
      expect(growth, 'lecturas en el último segundo').toBeLessThan(10);
    } finally {
      Object.defineProperty(BulkActionsComponent.prototype, 'graduatedOnDate', original);
    }
  });
});
