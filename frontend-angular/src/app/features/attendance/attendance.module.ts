import { NgModule } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MaterialModule } from '../../shared/material.module';
import { AttendanceRoutingModule } from './attendance-routing.module';
import { AttendanceComponent } from './attendance.component';
import { NewSessionDialogComponent } from './new-session-dialog/new-session-dialog.component';
import { ClassScheduleBarComponent } from './class-schedule/class-schedule-bar.component';
import { MyAttendanceComponent } from './my-attendance/my-attendance.component';
import { TourAnchorMatMenuDirective } from 'ngx-ui-tour-md-menu';

@NgModule({
  declarations: [AttendanceComponent, MyAttendanceComponent],
  imports: [NewSessionDialogComponent, ClassScheduleBarComponent, TourAnchorMatMenuDirective, CommonModule, FormsModule, MaterialModule, AttendanceRoutingModule]
})
export class AttendanceModule {}
