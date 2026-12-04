import { useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import { useDependencies } from '../context/DependencyContext';
import '../pages/LoginPage.css';

const ERROR_MESSAGES: Record<string, string> = {
    email_in_use: 'An account with this email already exists. Sign in with your password instead.',
    email_missing: 'Your sign-in provider did not share an email address.',
    signup_disabled: 'New accounts cannot be created with this provider.',
};

const DEFAULT_ERROR = 'Sign-in failed. Please try again.';

const ssoErrorMessage = (code: string | null): string =>
    (code && ERROR_MESSAGES[code]) || DEFAULT_ERROR;

/**
 * Landing route for the API's SSO redirect. Receives either ?code= (single-use, ~60 s)
 * or ?error=, exchanges the code for the normal JWT and hands it to AuthContext.
 */
const SsoCallbackPage = () => {
    const { auth: authPort } = useDependencies();
    const { login } = useAuth();
    const navigate = useNavigate();
    const [error, setError] = useState<string | null>(null);
    // The code is single-use: StrictMode's double effect run must not redeem it twice.
    const started = useRef(false);

    useEffect(() => {
        if (started.current) return;
        started.current = true;

        const params = new URLSearchParams(window.location.search);
        const code = params.get('code');
        const errorCode = params.get('error');

        // Remove the code from the address bar and history before using it.
        window.history.replaceState(null, '', window.location.pathname);

        if (errorCode || !code) {
            setError(ssoErrorMessage(errorCode));
            return;
        }

        authPort.exchangeSsoCode(code)
            .then((response) => {
                if (!response.token) throw new Error('No token received from server');
                login(response.token);
                navigate('/dashboard', { replace: true });
            })
            .catch(() => setError(DEFAULT_ERROR));
    }, [authPort, login, navigate]);

    return (
        <div className="login-container">
            <div className="login-card">
                {error ? (
                    <>
                        <h2 className="login-title">Sign-in failed</h2>
                        <div style={{ color: 'red', marginBottom: '1rem' }} data-cy="sso-error">{error}</div>
                        <Link to="/login" className="login-button sso-back-link">Back to login</Link>
                    </>
                ) : (
                    <h2 className="login-title">Signing you in…</h2>
                )}
            </div>
        </div>
    );
};

export default SsoCallbackPage;
