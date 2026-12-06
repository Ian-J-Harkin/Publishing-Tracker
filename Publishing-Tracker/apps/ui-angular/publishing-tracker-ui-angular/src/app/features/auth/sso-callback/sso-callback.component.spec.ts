import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { RouterTestingModule } from '@angular/router/testing';
import { of, throwError } from 'rxjs';

import { SsoCallbackComponent } from './sso-callback.component';
import { AuthService } from '../../../core/services/auth.service';

describe('SsoCallbackComponent', () => {
  let component: SsoCallbackComponent;
  let fixture: ComponentFixture<SsoCallbackComponent>;
  let authService: jasmine.SpyObj<AuthService>;
  let router: Router;

  const setUpWithQueryParams = async (params: Record<string, string>) => {
    const authServiceSpy = jasmine.createSpyObj('AuthService', ['exchangeSsoCode']);

    await TestBed.configureTestingModule({
      imports: [RouterTestingModule.withRoutes([]), SsoCallbackComponent],
      providers: [
        { provide: AuthService, useValue: authServiceSpy },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap(params) } }
        }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(SsoCallbackComponent);
    component = fixture.componentInstance;
    authService = TestBed.inject(AuthService) as jasmine.SpyObj<AuthService>;
    router = TestBed.inject(Router);
  };

  it('should create', async () => {
    await setUpWithQueryParams({});
    authService.exchangeSsoCode.and.returnValue(of({}));
    fixture.detectChanges();
    expect(component).toBeTruthy();
  });

  it('should exchange the code and navigate to /dashboard on success', async () => {
    await setUpWithQueryParams({ code: 'the-code' });
    authService.exchangeSsoCode.and.returnValue(of({ token: 'jwt-123' }));
    spyOn(router, 'navigate');

    fixture.detectChanges();

    expect(authService.exchangeSsoCode).toHaveBeenCalledWith('the-code');
    expect(router.navigate).toHaveBeenCalledWith(['/dashboard'], { replaceUrl: true });
    expect(component.error).toBeNull();
  });

  it('should show an error and not exchange when ?error= is present', async () => {
    await setUpWithQueryParams({ error: 'email_in_use' });

    fixture.detectChanges();

    expect(authService.exchangeSsoCode).not.toHaveBeenCalled();
    expect(component.error).toContain('already exists');
  });

  it('should show a generic error for an unknown error code', async () => {
    await setUpWithQueryParams({ error: 'something_unexpected' });

    fixture.detectChanges();

    expect(component.error).toBe('Sign-in failed. Please try again.');
  });

  it('should show an error when there is neither a code nor an error', async () => {
    await setUpWithQueryParams({});

    fixture.detectChanges();

    expect(authService.exchangeSsoCode).not.toHaveBeenCalled();
    expect(component.error).toBe('Sign-in failed. Please try again.');
  });

  it('should show an error if the exchange call fails', async () => {
    await setUpWithQueryParams({ code: 'the-code' });
    authService.exchangeSsoCode.and.returnValue(throwError(() => new Error('boom')));

    fixture.detectChanges();

    expect(component.error).toBe('Sign-in failed. Please try again.');
  });

  it('should show an error if the response has no token', async () => {
    await setUpWithQueryParams({ code: 'the-code' });
    authService.exchangeSsoCode.and.returnValue(of({}));
    spyOn(router, 'navigate');

    fixture.detectChanges();

    expect(component.error).toBe('Sign-in failed. Please try again.');
    expect(router.navigate).not.toHaveBeenCalled();
  });

  it('should not exchange the code twice across repeated ngOnInit calls', async () => {
    await setUpWithQueryParams({ code: 'the-code' });
    authService.exchangeSsoCode.and.returnValue(of({ token: 'jwt-123' }));

    fixture.detectChanges();
    component.ngOnInit();

    expect(authService.exchangeSsoCode).toHaveBeenCalledTimes(1);
  });
});
