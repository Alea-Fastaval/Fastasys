import { Component, OnInit, signal, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { HeroForceShift } from '@shared/types';
import { IconControl, Badge, Card, Button } from '@shared/components';

@Component({
  selector: 'app-hero-force',
  imports: [IconControl, Button, CommonModule, Card, Badge],
  templateUrl: './hero-force.html',
  styleUrl: './hero-force.scss',
})
export class HeroForceComponent implements OnInit {
  private readonly http = inject(HttpClient);

  public shifts = signal<HeroForceShift[]>([]);

  public ngOnInit(): void {
    this.http.get<HeroForceShift[]>('/api/hero-force/shifts').subscribe(data => this.shifts.set(data));
  }
}
