import { describe, expect, it } from 'vitest';
import { accountReducer, initialAccountState } from './account.reducer';
import { accountInitialize, updateCurrentUser } from './account.actions';

describe('accountReducer · updateCurrentUser', () => {
  it('cambia el nombre del usuario en sesión sin tocar el resto', () => {
    const logged = accountReducer(initialAccountState, accountInitialize({
      isLoggedIn: true, token: 't', user: { email: 'a@a.com', username: 'Alumno', lastName: 'Tercero B', dni: '90000009' }
    }));
    const next = accountReducer(logged, updateCurrentUser({ changes: { username: 'Sergio', lastName: 'Tercero B' } }));
    expect(next.user).toEqual({ email: 'a@a.com', username: 'Sergio', lastName: 'Tercero B', dni: '90000009' });
    expect(next.token).toBe('t');
  });

  it('sin sesión no inventa un usuario', () => {
    expect(accountReducer(initialAccountState, updateCurrentUser({ changes: { username: 'X' } })).user).toBeNull();
  });
});
