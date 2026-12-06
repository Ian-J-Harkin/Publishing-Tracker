import { StrictMode } from 'react';
import { render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { AuthProvider } from '../../context/AuthContext';
import { DependencyProvider } from '../../context/DependencyContext';
import { IAuthPort, IDependencies } from '../../ports';
import SsoCallbackPage from '../SsoCallbackPage';
import LoginPage from '../LoginPage';

const makeAuthPort = (overrides: Partial<IAuthPort> = {}): IAuthPort => ({
    register: jest.fn(),
    login: jest.fn(),
    getSsoProviders: jest.fn().mockResolvedValue([]),
    getSsoLoginUrl: jest.fn((name: string) => `http://api.test/api/auth/sso/${name}/login`),
    exchangeSsoCode: jest.fn().mockResolvedValue({ token: 'jwt-123', email: 'a@b.c', firstName: 'A', lastName: 'B' }),
    getLinkedProviders: jest.fn().mockResolvedValue({ hasPassword: true, providers: [] }),
    getLinkIntentCode: jest.fn().mockResolvedValue('intent-code'),
    getSsoLinkUrl: jest.fn((name: string, code: string) => `http://api.test/api/auth/sso/${name}/login?linkCode=${code}`),
    unlinkProvider: jest.fn(),
    ...overrides,
});

const renderAt = (url: string, auth: IAuthPort, element: React.ReactElement) => {
    window.history.pushState(null, '', url);
    const deps = { auth } as unknown as IDependencies;
    return render(
        <StrictMode>
            <DependencyProvider dependencies={deps}>
                <AuthProvider>
                    <MemoryRouter initialEntries={[url]}>
                        <Routes>
                            <Route path="/auth/sso/callback" element={element} />
                            <Route path="/login" element={element} />
                            <Route path="/dashboard" element={<div>dashboard page</div>} />
                        </Routes>
                    </MemoryRouter>
                </AuthProvider>
            </DependencyProvider>
        </StrictMode>
    );
};

beforeEach(() => localStorage.clear());

describe('SsoCallbackPage', () => {
    it('exchanges the code exactly once (even under StrictMode), stores the token and navigates', async () => {
        const auth = makeAuthPort();
        renderAt('/auth/sso/callback?code=abc', auth, <SsoCallbackPage />);

        expect(await screen.findByText('dashboard page')).toBeInTheDocument();
        expect(auth.exchangeSsoCode).toHaveBeenCalledTimes(1);
        expect(auth.exchangeSsoCode).toHaveBeenCalledWith('abc');
        expect(localStorage.getItem('token')).toBe('jwt-123');
        expect(window.location.search).toBe('');
    });

    it('shows a specific message for a known error code without calling the API', async () => {
        const auth = makeAuthPort();
        renderAt('/auth/sso/callback?error=email_in_use', auth, <SsoCallbackPage />);

        expect(await screen.findByText(/already exists/i)).toBeInTheDocument();
        expect(auth.exchangeSsoCode).not.toHaveBeenCalled();
    });

    it('shows a generic error when the exchange fails', async () => {
        const auth = makeAuthPort({ exchangeSsoCode: jest.fn().mockRejectedValue(new Error('400')) });
        renderAt('/auth/sso/callback?code=expired', auth, <SsoCallbackPage />);

        expect(await screen.findByText(/sign-in failed\. please try again/i)).toBeInTheDocument();
        expect(localStorage.getItem('token')).toBeNull();
    });
});

describe('LoginPage SSO buttons', () => {
    it('renders a button per enabled provider pointing at the API login URL', async () => {
        const auth = makeAuthPort({ getSsoProviders: jest.fn().mockResolvedValue([{ name: 'google', displayName: 'Google' }]) });
        renderAt('/login', auth, <LoginPage />);

        const button = await screen.findByText('Continue with Google');
        expect(button.closest('a')).toHaveAttribute('href', 'http://api.test/api/auth/sso/google/login');
    });

    it('renders no SSO section when the provider call fails', async () => {
        const auth = makeAuthPort({ getSsoProviders: jest.fn().mockRejectedValue(new Error('down')) });
        renderAt('/login', auth, <LoginPage />);

        await waitFor(() => expect(auth.getSsoProviders).toHaveBeenCalled());
        expect(screen.queryByText(/continue with/i)).not.toBeInTheDocument();
    });
});
