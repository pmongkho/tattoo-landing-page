import { Routes } from '@angular/router';
import { LandingPageComponent } from './public/landing-page.component';
import { AdminLoginComponent } from './admin/admin-login.component';
import { AdminDashboardComponent } from './admin/admin-dashboard.component';
import { AdminConsultationsComponent } from './admin/admin-consultations.component';
import { AdminMediaManagerComponent } from './admin/admin-media-manager.component';
import { PhoneFormComponent } from './public/phone-form.component';
import { TattooPortfolioComponent } from './public/tattoo-portfolio.component';
import { BookingPolicyComponent } from './public/booking-policy.component';
import { AdminTattooPortfolioComponent } from './admin/admin-tattoo-portfolio.component';
import { adminGuard } from './core/auth.guard';

export const appRoutes: Routes = [
  { path: '', component: LandingPageComponent },
  { path: 'phone', component: PhoneFormComponent },
  { path: 'portfolio', component: TattooPortfolioComponent },
  { path: 'policy', component: BookingPolicyComponent },
  { path: 'faq', component: BookingPolicyComponent },
  { path: 'admin/login', component: AdminLoginComponent },
  { path: 'admin/dashboard', component: AdminDashboardComponent, canActivate: [adminGuard] },
  { path: 'admin/consultations', component: AdminConsultationsComponent, canActivate: [adminGuard] },
  { path: 'admin/media', component: AdminMediaManagerComponent, canActivate: [adminGuard] },
  { path: 'admin/portfolio', component: AdminTattooPortfolioComponent, canActivate: [adminGuard] }
];
