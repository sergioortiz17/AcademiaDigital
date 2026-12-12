import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { Store } from '@ngrx/store';
import { Observable } from 'rxjs';
import { selectUser, selectUserRole } from '../../../store/account/account.selectors';
import { UserModel, UserRole } from '../../../store/account/account.actions';
import { CalendarService, CalendarEvent } from '../../../core/services/calendar.service';
import { isStaff } from '../../../core/auth/permissions';

@Component({
  selector: 'app-dashboard',
  templateUrl: './dashboard.component.html',
  styleUrls: ['./dashboard.component.scss'],
  standalone: false
})
export class DashboardComponent implements OnInit, OnDestroy {
  today: Date = new Date();
  user$: Observable<UserModel | null>;
  userRole$: Observable<UserRole | null>;
  UserRole = UserRole;

  /**
   * Anuncios del carrusel. Cada uno puede tener fecha de vencimiento (validUntil, AAAA-MM-DD,
   * inclusive): los vencidos no se muestran y, si no queda ninguno vigente, el carrusel se oculta.
   */
  private readonly allCarouselItems: { title: string; description: string; validUntil?: string }[] = [
    { title: 'Nueva convocatoria a becas', description: 'Postúlese antes del 15 de noviembre para acceder a las becas académicas 2025.', validUntil: '2025-11-15' },
    { title: 'Jornadas de Innovación Educativa', description: 'Participe de los talleres de tecnología aplicada a la enseñanza.' },
    { title: 'Inscripciones abiertas 2025', description: 'Ya puede registrarse para el ciclo lectivo 2025 desde el portal de alumnos.', validUntil: '2025-12-31' }
  ];

  readonly carouselItems = this.allCarouselItems.filter(item => {
    if (!item.validUntil) return true;
    const today = new Date();
    const todayIso = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
    return todayIso <= item.validUntil;
  });

  activeSlide = 0;
  private slideInterval: any;

  upcomingEvents: CalendarEvent[] = [];
  loadingEvents = false;

  constructor(
    private readonly store: Store,
    private readonly calendarService: CalendarService,
    // La app no usa Zone.js: hay que avisar a Angular cuando llegan datos o avanza el carrusel.
    private readonly cdr: ChangeDetectorRef
  ) {
    this.user$ = this.store.select(selectUser);
    this.userRole$ = this.store.select(selectUserRole) as Observable<UserRole | null>;
  }

  /** Admin y personal de gestión ven los accesos de Administración. */
  readonly isStaffRole = isStaff;

  ngOnInit(): void {
    this.startCarousel();
    this.loadUpcomingEvents();
  }

  ngOnDestroy(): void {
    clearInterval(this.slideInterval);
  }

  startCarousel(): void {
    if (this.carouselItems.length < 2) return; // sin anuncios o con uno solo no hace falta rotar
    this.slideInterval = setInterval(() => {
      this.activeSlide = (this.activeSlide + 1) % this.carouselItems.length;
      this.cdr.markForCheck();
    }, 4000);
  }

  goToSlide(index: number): void {
    this.activeSlide = index;
    clearInterval(this.slideInterval);
    this.startCarousel();
  }

  eventTypeClass(type: string): string {
    const map: Record<string, string> = {
      Examen: 'type-examen', EntregaTP: 'type-entrega', Clase: 'type-clase', Feriado: 'type-feriado', Otro: 'type-otro'
    };
    return map[type] ?? 'type-otro';
  }

  eventTypeLabel(type: string): string {
    const map: Record<string, string> = {
      Examen: 'Examen', EntregaTP: 'Entrega TP', Clase: 'Clase', Feriado: 'Feriado', Otro: 'Evento'
    };
    return map[type] ?? type;
  }

  formatEventDate(dateStr: string): string {
    const [y, m, d] = dateStr.split('-').map(Number);
    const date = new Date(y, m - 1, d);
    const dayNames = ['Dom', 'Lun', 'Mar', 'Mie', 'Jue', 'Vie', 'Sab'];
    return `${dayNames[date.getDay()]} ${d}/${m}`;
  }

  private loadUpcomingEvents(): void {
    this.loadingEvents = true;
    this.calendarService.getUpcoming().subscribe({
      next: res => {
        this.upcomingEvents = res?.data ?? [];
        this.loadingEvents = false;
        this.cdr.markForCheck();
      },
      error: () => {
        this.loadingEvents = false;
        this.cdr.markForCheck();
      }
    });
  }
}
