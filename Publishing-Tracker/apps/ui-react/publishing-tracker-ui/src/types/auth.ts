export interface AuthResponse {
    token: string;
    email: string;
    firstName: string;
    lastName: string;
}

export interface LoginRequest {
    email: string;
    password: string;
}

export interface RegisterRequest {
    email: string;
    password: string;
    firstName: string;
    lastName: string;
}

export interface SsoProvider {
    name: string;
    displayName: string;
}

export interface LinkedProvider {
    id: number;
    provider: string;
    emailAtLink: string | null;
    createdAt: string;
    lastLoginAt: string;
}

export interface LinkedProvidersResponse {
    hasPassword: boolean;
    providers: LinkedProvider[];
}
