import { DragDropModule } from '@angular/cdk/drag-drop';
import { NgModule } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { MaterialModule } from '../../shared/material.module';
import { AdminRoutingModule } from './admin-routing.module';
import { UsersManagementComponent } from './users-management/users-management.component';
import { ApplicantsManagementComponent } from './applicants-management/applicants-management.component';
import { ConfirmDialogComponent } from '../../shared/confirm-dialog/confirm-dialog.component';
import { UserDetailsDialogComponent } from '../../shared/user-details-dialog/user-details-dialog.component';
import { EnrollmentManagementComponent } from './enrollment-management/enrollment-management.component';
import { EnrolledStudentsComponent } from './enrolled-students/enrolled-students.component';
import { EnrollmentReportsComponent } from './enrollment-reports/enrollment-reports.component';
import { AttendanceManagementComponent } from './attendance-management/attendance-management.component';
import { ClassScheduleBarComponent } from '../attendance/class-schedule/class-schedule-bar.component';
import { ReopenSessionDialogComponent } from './attendance-management/reopen-session-dialog/reopen-session-dialog.component';
import { JustifyAttendanceDialogComponent } from './attendance-management/justify-attendance-dialog/justify-attendance-dialog.component';
import { TeacherManagementComponent } from './teacher-management/teacher-management.component';
import { TeacherFormDialogComponent } from './teacher-management/teacher-form-dialog/teacher-form-dialog.component';
import { TeacherDetailComponent } from './teacher-detail/teacher-detail.component';
import { AssignCoursesFormComponent } from './assign-courses-form/assign-courses-form.component';
import { TeacherCourseAssignmentComponent } from './teacher-course-assignment/teacher-course-assignment.component';
import { StudentDocumentsReviewComponent } from './student-documents-review/student-documents-review.component';
import { ReportsComponent } from './reports/reports.component';
import { BulkActionsComponent } from './bulk-actions/bulk-actions.component';
import { TranscriptsComponent } from './transcripts/transcripts.component';
import { ExamScheduleComponent } from './exam-schedule/exam-schedule.component';
import { AssignPositionDialogComponent } from './teacher-detail/assign-position-dialog/assign-position-dialog.component';
import { EndAssignmentDialogComponent } from './teacher-detail/end-assignment-dialog/end-assignment-dialog.component';
import { TeachingPositionManagementComponent } from './teaching-position-management/teaching-position-management.component';
import { TeachingPositionFormDialogComponent } from './teaching-position-management/teaching-position-form-dialog/teaching-position-form-dialog.component';
import { GradebookManagementComponent } from './gradebook-management/gradebook-management.component';
import { ReopenGradebookDialogComponent } from './gradebook-management/reopen-gradebook-dialog/reopen-gradebook-dialog.component';
import { AdminApproveDialogComponent } from './gradebook-management/admin-approve-dialog/admin-approve-dialog.component';
import { StudentsConditionComponent } from './students-condition/students-condition.component';
import { StudentRecordDialogComponent } from './student-record-dialog/student-record-dialog.component';
import { ApproveReasonDialogComponent } from './students-condition/approve-reason-dialog/approve-reason-dialog.component';
import { ApprovalRulesComponent } from './approval-rules/approval-rules.component';import { StudyPlanImportComponent } from './study-plan-import/study-plan-import.component';
import { CareerCreateComponent } from './career-create/career-create.component';
import { StudyPlanDiffComponent } from './study-plan-diff/study-plan-diff.component';
import { CareerManagementComponent } from './career-management/career-management.component';
import { CampusManagementComponent } from './campus-management/campus-management.component';
import { StudentCommissionAssignmentComponent } from './student-commission-assignment/student-commission-assignment.component';
import { CommissionManagementComponent } from './commission-management/commission-management.component';
import { CommissionFormDialogComponent } from './commission-management/commission-form-dialog/commission-form-dialog.component';
import { SumCountPipe } from '../../shared/pipes/sum-count.pipe';
import { NgxMatSelectSearchModule } from 'ngx-mat-select-search';
import { TourAnchorMatMenuDirective } from 'ngx-ui-tour-md-menu';

@NgModule({
  declarations: [
    UsersManagementComponent,
    ApplicantsManagementComponent,
    ConfirmDialogComponent,
    UserDetailsDialogComponent,
    EnrollmentManagementComponent,
    EnrolledStudentsComponent,
    EnrollmentReportsComponent,
    SumCountPipe,
    AttendanceManagementComponent,
    ReopenSessionDialogComponent,
    TeacherManagementComponent,
    TeacherFormDialogComponent,
    TeacherDetailComponent,
    AssignPositionDialogComponent,
    AssignCoursesFormComponent,
    TeacherCourseAssignmentComponent,
    StudentDocumentsReviewComponent,
    ReportsComponent,
    BulkActionsComponent,
    TranscriptsComponent,
    ExamScheduleComponent,
    EndAssignmentDialogComponent,
    TeachingPositionManagementComponent,
    TeachingPositionFormDialogComponent,
    GradebookManagementComponent,
    ReopenGradebookDialogComponent,
    AdminApproveDialogComponent,
    ApproveReasonDialogComponent,
    StudentRecordDialogComponent,
    ApprovalRulesComponent,
    StudyPlanImportComponent,
    CareerCreateComponent,
    StudyPlanDiffComponent,
    CareerManagementComponent,
    CampusManagementComponent,
    StudentCommissionAssignmentComponent,
    CommissionManagementComponent,
    CommissionFormDialogComponent
  ],
  imports: [ClassScheduleBarComponent, StudentsConditionComponent, JustifyAttendanceDialogComponent, TourAnchorMatMenuDirective, CommonModule, FormsModule, MaterialModule, AdminRoutingModule, ReactiveFormsModule, NgxMatSelectSearchModule, DragDropModule],
})
export class AdminModule {}
