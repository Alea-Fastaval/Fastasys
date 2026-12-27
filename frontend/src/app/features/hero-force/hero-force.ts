import { Component, OnInit, signal, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HeroForceShift } from './hero-force.types';
import { HeroForceApi } from './hero-force-api';
import { Icon, Badge, Card } from '@shared/components';

@Component({
  selector: 'app-hero-force',
  imports: [Icon, CommonModule, Card, Badge],
  templateUrl: './hero-force.html',
  styleUrl: './hero-force.scss',
})
export class HeroForceComponent implements OnInit {
  private readonly api = inject(HeroForceApi);

  public readonly shifts = signal<HeroForceShift[]>([]);

  public ngOnInit(): void {
    this.api.shifts().subscribe(data => this.shifts.set(data));
  }
}
