import { Component, OnDestroy, OnInit } from '@angular/core';
import { Router } from '@angular/router';
import { Store } from '@ngrx/store';
import { Observable, Subscription } from 'rxjs';
import { logout, UserModel } from '../../../store/account/account.actions';
import { AuthService } from '../../../core/services/auth.service';
import { ThemeService } from '../../../core/services/theme.service';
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
  private mobileSub?: Subscription;

  /** Texto del botón del tour según el rol; null si el rol no tiene tour (no se muestra). */
  get tourLabel$() { return this.guidedTour.label$; }
  /** true mientras el recorrido está abierto (el botón se ilumina). */
  get tourActive$() { return this.guidedTour.active$; }

  constructor(
    private readonly guidedTour: GuidedTourService,
    private readonly sessionLogout: SessionLogoutService,
    private readonly breakpoints: BreakpointObserver,
    private readonly store: Store,
    private readonly router: Router,
    private readonly authService: AuthService,
    readonly themeService: ThemeService
  ) {
    this.user$ = this.store.select(selectUser);
  }

  /** En el celular el tour es un botón redondo con "?" y el perfil pasa al menú lateral. */
  isMobile = false;

  ngOnInit(): void {
    this.mobileSub = this.breakpoints.observe([Breakpoints.Handset, Breakpoints.TabletPortrait])
      .subscribe(result => this.isMobile = result.matches);
  }

  ngOnDestroy(): void {
    this.mobileSub?.unsubscribe();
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
