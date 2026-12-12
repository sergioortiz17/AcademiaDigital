import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Store } from '@ngrx/store';
import { take } from 'rxjs/operators';
import { logout } from '../../store/account/account.actions';
import { selectToken } from '../../store/account/account.selectors';
import { AuthService } from './auth.service';

/** Cierre de sesión compartido por el menú de perfil (escritorio) y el menú lateral (celular). */
@Injectable({ providedIn: 'root' })
export class SessionLogoutService {
  private readonly store = inject(Store);
  private readonly router = inject(Router);
  private readonly authService = inject(AuthService);

  logout(): void {
    this.store.select(selectToken).pipe(take(1)).subscribe(token => {
      if (token) this.authService.logoutApi(token).subscribe({ error: () => {} });
      this.store.dispatch(logout());
      this.authService.clearSession();
      this.router.navigate(['/auth/signin']);
    });
  }
}
