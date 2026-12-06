import { TestBed } from '@angular/core/testing';
import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { RouterTestingModule } from '@angular/router/testing';
import { Router } from '@angular/router';

import { AuthService } from './auth.service';

describe('AuthService', () => {
  let service: AuthService;
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [HttpClientTestingModule, RouterTestingModule.withRoutes([])],
      providers: [AuthService]
    });
    service = TestBed.inject(AuthService);
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  describe('register', () => {
    it('should send a POST request to the register endpoint', () => {
      const mockUser = { username: 'test', password: 'password' };
      service.register(mockUser).subscribe();

      const req = httpMock.expectOne('/api/auth/register');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(mockUser);
      req.flush({});
    });
  });

  describe('login', () => {
    it('should send a POST request to the login endpoint and store the token', () => {
      const mockUser = { username: 'test', password: 'password' };
      const mockResponse = { token: 'test-token' };
      spyOn(localStorage, 'setItem');

      service.login(mockUser).subscribe();

      const req = httpMock.expectOne('/api/auth/login');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual(mockUser);
      req.flush(mockResponse);

      expect(localStorage.setItem).toHaveBeenCalledWith('token', 'test-token');
    });
  });

  describe('logout', () => {
    it('should remove the token from localStorage and navigate to /login', () => {
      spyOn(localStorage, 'removeItem');
      spyOn(router, 'navigate');

      service.logout();

      expect(localStorage.removeItem).toHaveBeenCalledWith('token');
      expect(router.navigate).toHaveBeenCalledWith(['/login']);
    });
  });

  describe('getSsoProviders', () => {
    it('should send a GET request to the sso providers endpoint', () => {
      const mockProviders = [{ name: 'google', displayName: 'Google' }];
      service.getSsoProviders().subscribe((providers) => {
        expect(providers).toEqual(mockProviders);
      });

      const req = httpMock.expectOne('/api/auth/sso/providers');
      expect(req.request.method).toBe('GET');
      req.flush(mockProviders);
    });
  });

  describe('getSsoLoginUrl', () => {
    it('should build the relative login URL for a provider', () => {
      expect(service.getSsoLoginUrl('google')).toBe('/api/auth/sso/google/login');
    });

    it('should URL-encode the provider name', () => {
      expect(service.getSsoLoginUrl('a b')).toBe('/api/auth/sso/a%20b/login');
    });
  });

  describe('exchangeSsoCode', () => {
    it('should send a POST request to the exchange endpoint and store the token', () => {
      const mockResponse = { token: 'sso-token' };
      spyOn(localStorage, 'setItem');

      service.exchangeSsoCode('the-code').subscribe();

      const req = httpMock.expectOne('/api/auth/sso/exchange');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toEqual({ code: 'the-code' });
      req.flush(mockResponse);

      expect(localStorage.setItem).toHaveBeenCalledWith('token', 'sso-token');
    });
  });
});