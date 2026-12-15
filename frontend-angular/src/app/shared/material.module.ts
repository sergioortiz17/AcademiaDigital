import { NgModule } from '@angular/core';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatListModule } from '@angular/material/list';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatDividerModule } from '@angular/material/divider';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatSnackBarModule } from '@angular/material/snack-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatChipsModule } from '@angular/material/chips';
import { MatBadgeModule } from '@angular/material/badge';
import { DateAdapter, MAT_DATE_FORMATS, MatRippleModule, MatNativeDateModule } from '@angular/material/core';
import { AR_DATE_FORMATS, ArDateAdapter } from '../core/dates/ar-date-adapter';
import { DateInputDirective } from '../core/dates/date-input.directive';
import { TimeInputDirective } from '../core/dates/time-input.directive';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatTableModule } from '@angular/material/table';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatDialogModule } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatSortModule } from '@angular/material/sort';
import { MatPaginatorModule } from '@angular/material/paginator';
import { MatRadioModule } from '@angular/material/radio';

const MATERIAL_MODULES = [
  MatSidenavModule, MatToolbarModule, MatListModule, MatIconModule,
  MatButtonModule, MatCardModule, MatFormFieldModule, MatInputModule,
  MatMenuModule, MatProgressBarModule, MatProgressSpinnerModule,
  MatDividerModule, MatTooltipModule, MatSnackBarModule, MatSelectModule,
  MatChipsModule, MatBadgeModule, MatRippleModule, MatCheckboxModule,
  MatTableModule, MatDatepickerModule, MatNativeDateModule, MatDialogModule,
  MatExpansionModule, MatSortModule, MatPaginatorModule, MatRadioModule
];

/**
 * Las fechas se escriben y se muestran como DD/MM/AAAA en toda la aplicación (ArDateAdapter).
 * Se declara aquí, y no solo en la raíz, porque los módulos que se cargan aparte importan
 * MatNativeDateModule y volverían a usar el adaptador nativo.
 */
@NgModule({
  imports: [...MATERIAL_MODULES, DateInputDirective, TimeInputDirective],
  exports: [...MATERIAL_MODULES, DateInputDirective, TimeInputDirective],
  providers: [
    { provide: DateAdapter, useClass: ArDateAdapter },
    { provide: MAT_DATE_FORMATS, useValue: AR_DATE_FORMATS }
  ]
})
export class MaterialModule {}
