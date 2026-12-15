import { Component, OnInit, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MaterialModule } from '../../../../shared/material.module';
import { treasuryErrorMessage } from '../../../../core/services/treasury.service';
import {
  InstitutionPaymentAccount, PaymentReportsService, SaveAccountRequest
} from '../../../../core/services/payment-reports.service';

const EMPTY: SaveAccountRequest = { label: '', holder: '', bank: '', alias: '', cbu: '', notes: '', isActive: true };

/** Cuentas oficiales de la institución (alias, CBU/CVU) que los alumnos ven en Mis pagos para transferir. */
@Component({
  selector: 'app-payment-accounts',
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule],
  templateUrl: './payment-accounts.component.html',
  styleUrls: ['./payment-accounts.component.scss']
})
export class PaymentAccountsComponent implements OnInit {
  accounts = signal<InstitutionPaymentAccount[]>([]);
  loading = signal(true);
  error = signal<string | null>(null);
  saving = signal(false);
  /** null: sin formulario; 0: alta; otro: edición de esa cuenta. */
  editingId = signal<number | null>(null);
  form: SaveAccountRequest = { ...EMPTY };

  constructor(private readonly payments: PaymentReportsService) {}

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading.set(true);
    this.payments.accounts().subscribe({
      next: list => { this.accounts.set(list); this.loading.set(false); },
      error: e => { this.error.set(treasuryErrorMessage(e)); this.loading.set(false); }
    });
  }

  startNew(): void { this.form = { ...EMPTY }; this.error.set(null); this.editingId.set(0); }

  edit(account: InstitutionPaymentAccount): void {
    const { id, ...rest } = account;
    this.form = { ...rest, bank: rest.bank ?? '', alias: rest.alias ?? '', cbu: rest.cbu ?? '', notes: rest.notes ?? '' };
    this.error.set(null);
    this.editingId.set(id);
  }

  cancel(): void { this.editingId.set(null); }

  get cbuDigits(): number { return (this.form.cbu ?? '').replace(/\D/g, '').length; }

  get valid(): boolean {
    const alias = (this.form.alias ?? '').trim();
    const cbu = (this.form.cbu ?? '').trim();
    return !!this.form.label.trim() && !!this.form.holder.trim() && (!!alias || !!cbu)
      && (!cbu || this.cbuDigits === 22);
  }

  save(): void {
    if (!this.valid) return;
    const clean = (v: string | null) => (v ?? '').trim() || null;
    const body: SaveAccountRequest = {
      label: this.form.label.trim(), holder: this.form.holder.trim(), bank: clean(this.form.bank),
      alias: clean(this.form.alias), cbu: clean(this.form.cbu), notes: clean(this.form.notes), isActive: this.form.isActive
    };
    const id = this.editingId();
    this.saving.set(true);
    this.error.set(null);
    (id ? this.payments.updateAccount(id, body) : this.payments.createAccount(body)).subscribe({
      next: () => { this.saving.set(false); this.editingId.set(null); this.load(); },
      error: e => { this.saving.set(false); this.error.set(treasuryErrorMessage(e)); }
    });
  }

  toggleActive(account: InstitutionPaymentAccount): void {
    const { id, ...rest } = account;
    this.payments.updateAccount(id, { ...rest, isActive: !account.isActive }).subscribe({
      next: () => this.load(),
      error: e => this.error.set(treasuryErrorMessage(e))
    });
  }
}
