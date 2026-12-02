//todo: init ts and HTML
//todo: set the routings and menu buttons
//todo: Decide on a format as shown below. Perhaps implement both?
//todo: Make a table to show all game rooms
//todo: Make several tables, such that each table
//todo: Upgrade table to link to the Run that happens there
//todo: Upgrade table to be able to "free" a room
//todo: Upgrade table to be able to "book" a room

import { CommonModule, DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { TranslatePipe } from '@shared/pipes';
import { Activity, ActivitySchedule, Room, Run } from '@shared/types';
import { CdkAriaLive } from '../../../../../node_modules/@angular/cdk/types/_a11y-module-chunk';

// *** one gui ***

// All Rooms:
// D113
// D114
// D115

//Schedule for wednesday
//          09  10  11  12  13
// D113:    X    X  X
// D114     X       X   X   X
// D115:

@Component({
  selector: 'app-room-usage',
  imports: [CommonModule, TranslatePipe, DatePipe],
  templateUrl: './room-usage.html',
  styleUrl: './room-usage.scss',
})
export class RoomUsageComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly rooms = signal<Room[]>([]);
  private readonly dates = signal<Date[]>([]);
  private readonly displayHours = signal<number[]>([...Array(23).keys()]);

  ngOnInit(): void {
    this.loadData();
  }

  private loadData() {
    this.http.get<Room[]>('/api/rooms').subscribe(data => this.rooms.set(data.filter(r => !r.isSleepingRoom)));
    this.http.get<Date[]>('/api/ConventionOptions/allDates').subscribe(data => this.dates.set(data));
  }

  private timeOverlapsSchedule(schedule: ActivitySchedule, month: number, day: number, hour: number): boolean {
    const start: number = Date.parse(schedule.startTime);
    const end: number = Date.parse(schedule.endTime);
    const year = this.dates().at(0)?.getFullYear() ?? 0;
    const timeStamp = new Date(year, month, day, hour).getTime();

    return start <= timeStamp && timeStamp < end;
  }

  private activityInRoomAtTime(room: Room, month: number, day: number, hour: number): Run | undefined {
    return room.schedules
      .filter(schedule => this.timeOverlapsSchedule(schedule, month, day, hour))
      .flatMap(activity => activity.runs)
      .at(0);
  }
}
