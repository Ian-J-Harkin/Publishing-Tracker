import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { AuthService } from '../../../core/services/auth.service';

const ERROR_MESSAGES: Record<string, string> = {
  email_in_use: 'An account with this email already exists. Sign in with your password instead.',
  email_missing: 'Your sign-in provider did not share an email address.',
  signup_disabled: 'New accounts cannot be created with this provider.',
};

const DEFAULT_ERROR = 'Sign-in failed. Please try again.';

/**
 * Landing route for the API's SSO redirect. Receives either ?code= (single-use, ~60 s)
 * or ?error=, exchanges the code for the normal JWT. Mirrors the React SsoCallbackPage.
 */
@Component({
  selector: 'app-sso-callback',
  standalone: true,
  imports: [CommonModule, RouterModule],
  templateUrl: './sso-callback.component.html',
  styleUrls: ['./sso-callback.component.css']
})
export class SsoCallbackComponent implements OnInit {
  error: string | null = null;
  private started = false;

  constructor(
    private route: ActivatedRoute,
    private authService: AuthService,
    private router: Router
  ) { }

  ngOnInit(): void {
    // The code is single-use: guard against a duplicate exchange on re-entry.
    if (this.started) return;
    this.started = true;

    const params = this.route.snapshot.queryParamMap;
    const code = params.get('code');
    const errorCode = params.get('error');

    if (errorCode || !code) {
      this.error = (errorCode && ERROR_MESSAGES[errorCode]) || DEFAULT_ERROR;
      return;
    }

    this.authService.exchangeSsoCode(code).subscribe({
      next: (response: any) => {
        if (!response || !response.token) {
          this.error = DEFAULT_ERROR;
          return;
        }
        this.router.navigate(['/dashboard'], { replaceUrl: true });
      },
      error: () => this.error = DEFAULT_ERROR
    });
  }
}
