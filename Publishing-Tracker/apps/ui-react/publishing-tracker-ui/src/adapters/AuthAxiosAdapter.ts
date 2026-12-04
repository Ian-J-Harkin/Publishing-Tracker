import axiosClient from '../api/axiosClient';
import { IAuthPort } from '../ports';
import { AuthResponse, LoginRequest, RegisterRequest, SsoProvider } from '../types/auth';

const API_URL = '/api/auth';

export const AuthAxiosAdapter: IAuthPort = {
    register: async (data: RegisterRequest): Promise<AuthResponse> => {
        const response = await axiosClient.post(`${API_URL}/register`, data);
        return response.data;
    },
    login: async (data: LoginRequest): Promise<AuthResponse> => {
        const response = await axiosClient.post(`${API_URL}/login`, data);
        return response.data;
    },
    getSsoProviders: async (): Promise<SsoProvider[]> => {
        const response = await axiosClient.get(`${API_URL}/sso/providers`);
        return Array.isArray(response.data) ? response.data : [];
    },
    getSsoLoginUrl: (providerName: string): string => {
        const base = (axiosClient.defaults.baseURL ?? '').replace(/\/+$/, '');
        return `${base}${API_URL}/sso/${encodeURIComponent(providerName)}/login`;
    },
    exchangeSsoCode: async (code: string): Promise<AuthResponse> => {
        const response = await axiosClient.post(`${API_URL}/sso/exchange`, { code });
        return response.data;
    }
};
