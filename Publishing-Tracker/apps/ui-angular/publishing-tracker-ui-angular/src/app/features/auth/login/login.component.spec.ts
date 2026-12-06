import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ReactiveFormsModule } from '@angular/forms';
import { RouterTestingModule } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { Router } from '@angular/router';

import { LoginComponent } from './login.component';
import { AuthService } from '../../../core/services/auth.service';

describe('LoginComponent', () => {
  let component: LoginComponent;
  let fixture: ComponentFixture<LoginComponent>;
  let authService: jasmine.SpyObj<AuthService>;
  let router: Router;

  beforeEach(async () => {
    const authServiceSpy = jasmine.createSpyObj('AuthService', ['login', 'getSsoProviders', 'getSsoLoginUrl']);
    authServiceSpy.getSsoProviders.and.returnValue(of([]));
    authServiceSpy.getSsoLoginUrl.and.callFake((name: string) => `/api/auth/sso/${name}/login`);

    await TestBed.configureTestingModule({
      imports: [
        ReactiveFormsModule,
        RouterTestingModule.withRoutes([]),
        LoginComponent
      ],
      providers: [
        { provide: AuthService, useValue: authServiceSpy }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(LoginComponent);
    component = fixture.componentInstance;
    authService = TestBed.inject(AuthService) as jasmine.SpyObj<AuthService>;
    router = TestBed.inject(Router);
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('should have an invalid form when empty', () => {
    expect(component.loginForm.valid).toBeFalsy();
  });

  it('should call authService.login on submit with valid form', () => {
    component.loginForm.controls['email'].setValue('test@example.com');
    component.loginForm.controls['password'].setValue('password');
    authService.login.and.returnValue(of({}));
    component.onSubmit();
    expect(authService.login).toHaveBeenCalledWith({ email: 'test@example.com', password: 'password' });
  });

  it('should navigate to /dashboard on successful login', () => {
    component.loginForm.controls['email'].setValue('test@example.com');
    component.loginForm.controls['password'].setValue('password');
    authService.login.and.returnValue(of({}));
    spyOn(router, 'navigate');
    component.onSubmit();
    expect(router.navigate).toHaveBeenCalledWith(['/dashboard']);
  });

  it('should set error message on failed login', () => {
    component.loginForm.controls['email'].setValue('test@example.com');
    component.loginForm.controls['password'].setValue('password');
    authService.login.and.returnValue(throwError(() => new Error('Failed login')));
    component.onSubmit();
    expect(component.error).toBe('Failed to login.');
  });

  describe('SSO providers', () => {
    it('should have no providers when none are configured', () => {
      expect(component.ssoProviders).toEqual([]);
    });

    it('should render a login link per enabled provider', async () => {
      authService.getSsoProviders.and.returnValue(of([
        { name: 'google', displayName: 'Google' },
        { name: 'microsoft', displayName: 'Microsoft' }
      ]));
      component.ngOnInit();
      fixture.detectChanges();

      const links = fixture.nativeElement.querySelectorAll('[data-cy^="sso-login-"]');
      expect(links.length).toBe(2);
      expect(links[0].getAttribute('href')).toBe('/api/auth/sso/google/login');
    });

    it('should render no SSO section when the provider list is empty', () => {
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('[data-cy="sso-providers"]')).toBeNull();
    });

    it('should fall back to an empty list if the providers call fails', () => {
      authService.getSsoProviders.and.returnValue(throwError(() => new Error('boom')));
      component.ngOnInit();
      expect(component.ssoProviders).toEqual([]);
    });
  });
});