import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./pages/login/login').then(m => m.LoginPage),
    title: 'Ingresar · MonitorApp',
  },
  {
    path: '',
    canActivate: [authGuard],
    children: [
      {
        path: '',
        loadComponent: () => import('./pages/dashboard/dashboard').then(m => m.DashboardPage),
        title: 'Monitores · MonitorApp',
      },
      {
        path: 'monitors/:id',
        loadComponent: () => import('./pages/monitor-detail/monitor-detail').then(m => m.MonitorDetailPage),
        title: 'Detalle · MonitorApp',
      },
      {
        path: 'clients',
        loadComponent: () => import('./pages/clients/clients').then(m => m.ClientsPage),
        title: 'Clientes · MonitorApp',
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
