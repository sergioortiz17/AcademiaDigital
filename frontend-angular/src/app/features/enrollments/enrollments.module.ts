import { NgModule } from '@angular/core';
import { CommonModule } from '@angular/common';
import { TranslateModule } from '@ngx-translate/core';
import { MaterialModule } from '../../shared/material.module';
import { EnrollmentsRoutingModule } from './enrollments-routing.module';
import { EnrollmentsComponent } from './enrollments.component';
import { EnrollmentFormComponent } from './enrollment-form/enrollment-form.component';
import { EnrollmentSuccessDialogComponent } from './enrollment-form/enrollment-success-dialog.component';
import { TourAnchorMatMenuDirective } from 'ngx-ui-tour-md-menu';
import { StudyPlanDiagramComponent } from '../../shared/study-plan-diagram/study-plan-diagram.component';

@NgModule({
  declarations: [EnrollmentsComponent, EnrollmentFormComponent, EnrollmentSuccessDialogComponent],
  imports: [TourAnchorMatMenuDirective, 
    CommonModule,
    TranslateModule,
    MaterialModule,
    EnrollmentsRoutingModule,
    StudyPlanDiagramComponent
  ]
})
export class EnrollmentsModule {}
