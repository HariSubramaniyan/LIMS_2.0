import { Routes } from '@angular/router';
import { RegistrationPage } from './registration/registration-page';

export const routes: Routes = [
  { path: '', pathMatch: 'full', component: RegistrationPage, title: 'New registration' },
  { path: '**', redirectTo: '' },
];
