import { Component, HostListener, Input } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService, TattooPortfolioItem } from '../core/api.service';
import { environment } from '../../environments/environment';

@Component({
  standalone: true,
  selector: 'app-tattoo-portfolio',
  imports: [CommonModule, RouterLink],
  templateUrl: './tattoo-portfolio.component.html'
})
export class TattooPortfolioComponent {
  @Input() embedded = false;
  items: TattooPortfolioItem[] = [];
  unavailable = false;
  selected: TattooPortfolioItem | null = null;

  constructor(private api: ApiService) {
    this.api.getTattooPortfolio().subscribe({
      next: items => { this.items = items; },
      error: () => { this.unavailable = true; }
    });
  }

  imageUrl(id: string): string {
    return `${environment.apiBaseUrl}/api/tattoo-portfolio/${id}/image`;
  }

  open(item: TattooPortfolioItem): void { this.selected = item; }
  close(): void { this.selected = null; }

  @HostListener('document:keydown.escape')
  onEscape(): void { this.close(); }
}
