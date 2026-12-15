import { Component, Inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';

export interface UserDetailsDialogData {
  studentId: number | null;
  username: string;
  lastName?: string | null;
  email: string;
  dni?: string | null;
  carrera: string;
  legajo: string;
  birthDate: string | null;
  phone: string | null;
  fechaIngreso: string;
  estado: string;
  plan: string;
  addressLine: string | null;
  city: string | null;
  province: string | null;
  postalCode: string | null;
  emergencyContactName: string | null;
  emergencyContactRelationship: string | null;
  emergencyContactPhone: string | null;
}

/** Datos del alumno, de solo lectura (el legajo no se muestra). */
@Component({
  selector: 'app-user-details-dialog',
  templateUrl: './user-details-dialog.component.html',
  styleUrls: ['./user-details-dialog.component.scss'],
  standalone: false
})
export class UserDetailsDialogComponent {
  constructor(
    public dialogRef: MatDialogRef<UserDetailsDialogComponent>,
    @Inject(MAT_DIALOG_DATA) public data: UserDetailsDialogData
  ) {}

  close(): void {
    this.dialogRef.close();
  }
}
