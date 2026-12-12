import { Component, OnDestroy, OnInit } from '@angular/core';
import { Router } from '@angular/router';
import { Store } from '@ngrx/store';
import { Observable, Subscription, timer } from 'rxjs';
import { switchMap } from 'rxjs/operators';
import { logout, UserModel } from '../../../store/account/account.actions';
import { AuthService } from '../../../core/services/auth.service';
import { ThemeService } from '../../../core/services/theme.service';
import { TimeTravelService, TimeTravelStatus } from '../../../core/services/time-travel.service';
import { selectToken, selectUser } from '../../../store/account/account.selectors';
import { GuidedTourService } from '../../../core/tour/guided-tour.service';
import { SessionLogoutService } from '../../../core/services/session-logout.service';
import { BreakpointObserver, Breakpoints } from '@angular/cdk/layout';
import { take } from 'rxjs/operators';

@Component({
  selector: 'app-nav-right',
  templateUrl: './nav-right.component.html',
  styleUrls: ['./nav-right.component.scss'],
  standalone: false
})
export class NavRightComponent implements OnInit, OnDestroy {
  profileOpen = false;
  user$: Observable<UserModel | null>;
  timeEnabled = false;
  effectiveDate: Date | null = null;
  private offsetMs = 0;
  private timeSub?: Subscription;
  private tickSub?: Subscription;
  private mobileSub?: Subscription;

  /** Texto del botón del tour según el rol; null si el rol no tiene tour (no se muestra). */
  get tourLabel$() { return this.guidedTour.label$; }

  constructor(
    private readonly guidedTour: GuidedTourService,
    private readonly sessionLogout: SessionLogoutService,
    private readonly breakpoints: BreakpointObserver,
    private readonly store: Store,
    private readonly router: Router,
    private readonly authService: AuthService,
    private readonly timeTravelService: TimeTravelService,
    readonly themeService: ThemeService
  ) {
    this.user$ = this.store.select(selectUser);
  }

  /** En el celular el tour es un botón redondo con "?" y el perfil pasa al menú lateral. */
  isMobile = false;

  ngOnInit(): void {
    this.mobileSub = this.breakpoints.observe([Breakpoints.Handset, Breakpoints.TabletPortrait])
      .subscribe(result => this.isMobile = result.matches);
    // Resync liviano cada 30s contra el backend (no cada segundo): solo para enterarse si
    // "Volver al futuro" está prendido/apagado o si la fecha simulada cambió desde otro lado
    // (otra pestaña, DevTools, curl). El reloj mostrado en pantalla NO pega al backend: se
    // calcula localmente sumando el tiempo real transcurrido al offset (ver tick()).
    this.timeSub = timer(0, 30000)
      .pipe(switchMap(() => this.timeTravelService.getStatus()))
      .subscribe(status => this.applyStatus(status));

    this.tickSub = timer(0, 15000).subscribe(() => this.tick());
  }

  ngOnDestroy(): void {
    this.timeSub?.unsubscribe();
    this.tickSub?.unsubscribe();
    this.mobileSub?.unsubscribe();
  }

  private applyStatus(status: TimeTravelStatus | null): void {
    this.timeEnabled = !!status?.enabled;
    const effective = status?.effectiveNow ? new Date(status.effectiveNow) : new Date();
    this.offsetMs = effective.getTime() - Date.now();
    this.tick();
  }

  private tick(): void {
    this.effectiveDate = new Date(Date.now() + this.offsetMs);
  }

  handleLogout(): void {
    this.sessionLogout.logout();
  }

  toggleProfile(): void {
    this.profileOpen = !this.profileOpen;
  }

  closeAll(): void {
    this.profileOpen = false;
  }

  startTour(): void {
    this.guidedTour.start();
  }
}
