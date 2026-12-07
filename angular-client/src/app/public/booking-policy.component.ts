import { AfterViewInit, Component, OnDestroy } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Meta, Title } from '@angular/platform-browser';
import { ActivatedRoute, RouterLink } from '@angular/router';

@Component({
  standalone: true,
  selector: 'app-booking-policy',
  imports: [CommonModule, RouterLink],
  templateUrl: './booking-policy.component.html'
})
export class BookingPolicyComponent implements AfterViewInit, OnDestroy {
  constructor(
    private title: Title,
    private meta: Meta,
    private route: ActivatedRoute
  ) {
    this.title.setTitle('Wo Hu Tattoo — Booking Policy & FAQ');
    this.meta.updateTag({
      name: 'description',
      content: 'Booking policy and FAQ for Wo Hu Tattoo, a private appointment-only studio in Emporia, Kansas. Consultations, deposits, scheduling, and aftercare.'
    });
  }

  ngAfterViewInit(): void {
    const onFaq = this.route.snapshot.routeConfig?.path === 'faq' || this.route.snapshot.fragment === 'faq';
    if (!onFaq) return;
    setTimeout(() => document.getElementById('faq')?.scrollIntoView({ block: 'start' }));
  }

  ngOnDestroy(): void {
    this.title.setTitle('Wo Hu Tattoo');
    this.meta.removeTag('name="description"');
  }
}
