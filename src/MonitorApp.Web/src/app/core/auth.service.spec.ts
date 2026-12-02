import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { firstValueFrom } from 'rxjs';
import { AuthService } from './auth.service';

describe('AuthService', () => {
  let service: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  it('me() returns null and clears user on 401', async () => {
    const result = firstValueFrom(service.me());
    http.expectOne('/api/auth/me').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(await result).toBeNull();
    expect(service.user()).toBeNull();
  });

  it('me() stores the user on success', async () => {
    const result = firstValueFrom(service.me());
    http.expectOne('/api/auth/me').flush({ email: 'a@b.c' });
    expect(await result).toEqual({ email: 'a@b.c' });
    expect(service.user()).toEqual({ email: 'a@b.c' });
  });

  it('login() posts credentials and stores the user', async () => {
    const result = firstValueFrom(service.login('a@b.c', 'x'));
    const req = http.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: 'a@b.c', password: 'x' });
    req.flush({ email: 'a@b.c' });
    await result;
    expect(service.user()).toEqual({ email: 'a@b.c' });
  });
});
