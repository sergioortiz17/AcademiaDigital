import { ChangeDetectorRef, Component, Inject, OnInit } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { forkJoin } from 'rxjs';
import { StudentRecord, StudentService, UpdateStudentRequest } from '../../../core/services/student.service';
import {
  AdmissionDocumentsService, StudentDocument, StudentDocumentStatusChange, documentStatusLabel
} from '../../../core/services/admission-documents.service';

export interface StudentRecordDialogData {
  studentId: number;
  studentName: string;
}

/**
 * Ficha del alumno desde Requisitos de ingreso: datos personales, domicilio y contacto de
 * emergencia (editables por Administración), y sus documentos con el historial de cada uno.
 */
@Component({
  selector: 'app-student-record-dialog',
  templateUrl: './student-record-dialog.component.html',
  styleUrls: ['./student-record-dialog.component.scss'],
  standalone: false
})
export class StudentRecordDialogComponent implements OnInit {
  record: StudentRecord | null = null;
  documents: StudentDocument[] = [];
  history: Record<number, StudentDocumentStatusChange[]> = {};
  form: UpdateStudentRequest | null = null;
  isLoading = true;
  isSaving = false;
  errorMsg = '';
  successMsg = '';
  readonly statusLabel = documentStatusLabel;

  constructor(
    @Inject(MAT_DIALOG_DATA) readonly data: StudentRecordDialogData,
    private readonly dialogRef: MatDialogRef<StudentRecordDialogComponent>,
    private readonly students: StudentService,
    private readonly documentsService: AdmissionDocumentsService,
    private readonly cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    forkJoin({
      record: this.students.getStudentRecord(this.data.studentId),
      documents: this.documentsService.getStudentDocuments(this.data.studentId)
    }).subscribe({
      next: ({ record, documents }) => {
        this.record = record;
        this.documents = documents.filter(d => d.status !== 'Expired');
        this.form = {
          legajoNumber: record.student.legajoNumber,
          addressLine: record.address.addressLine, city: record.address.city,
          province: record.address.province, postalCode: record.address.postalCode,
          emergencyContactName: record.emergencyContact.name,
          emergencyContactRelationship: record.emergencyContact.relationship,
          emergencyContactPhone: record.emergencyContact.phone
        };
        for (const d of this.documents) this.loadHistory(d);
        this.isLoading = false;
        this.cdr.markForCheck();
      },
      error: err => { this.isLoading = false; this.errorMsg = err?.message || 'No se pudo cargar la ficha del alumno.'; this.cdr.markForCheck(); }
    });
  }

  private loadHistory(document: StudentDocument): void {
    this.documentsService.history(this.data.studentId, document.id).subscribe({
      next: changes => { this.history[document.id] = changes; this.cdr.markForCheck(); },
      error: () => { this.history[document.id] = []; }
    });
  }

  save(): void {
    if (!this.form || this.isSaving) return;
    if (!this.form.legajoNumber?.trim()) { this.errorMsg = 'El legajo es obligatorio.'; return; }
    this.isSaving = true;
    this.errorMsg = '';
    this.successMsg = '';
    this.students.updateStudent(this.data.studentId, this.form).subscribe({
      next: () => { this.isSaving = false; this.successMsg = 'Datos guardados.'; this.cdr.markForCheck(); },
      error: err => { this.isSaving = false; this.errorMsg = err?.message || 'No se pudieron guardar los datos.'; this.cdr.markForCheck(); }
    });
  }

  close(): void {
    this.dialogRef.close();
  }
}
