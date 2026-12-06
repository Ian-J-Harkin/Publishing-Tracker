import { Book, CreateBook, UpdateBook, BookPerformance } from '../types/book';
import { ImportJob, ColumnMapping, PreviewData } from '../types/import';
import { Platform, PlatformRequest } from '../types/platform';
import { Sale, CreateSale, SalesSummary, SalesFilter } from '../types/sale';
import { DashboardSummary, YoYComparison, SeasonalPerformance, DashboardData } from '../types/dashboard';
import { AuthResponse, LoginRequest, RegisterRequest, SsoProvider, LinkedProvidersResponse } from '../types/auth';
import { User } from '../types/user';

export interface IAuthPort {
    register(data: RegisterRequest): Promise<AuthResponse>;
    login(data: LoginRequest): Promise<AuthResponse>;
    /** Enabled external identity providers; empty when SSO is not configured. */
    getSsoProviders(): Promise<SsoProvider[]>;
    /** Absolute URL that starts the provider's sign-in (full-page navigation, not XHR). */
    getSsoLoginUrl(providerName: string): string;
    /** Redeems the single-use code from the SSO callback for a JWT. */
    exchangeSsoCode(code: string): Promise<AuthResponse>;
    /** Providers linked to the signed-in user's own account, and whether they also have a password. */
    getLinkedProviders(): Promise<LinkedProvidersResponse>;
    /** Mints a short-lived code identifying the signed-in user, to carry across the full-page SSO redirect. */
    getLinkIntentCode(): Promise<string>;
    /** Absolute URL that starts linking a provider to the signed-in account (full-page navigation). */
    getSsoLinkUrl(providerName: string, linkCode: string): string;
    /** Removes a linked provider from the signed-in user's account. */
    unlinkProvider(id: number): Promise<void>;
}

export interface IBookPort {
    getBooks(search?: string): Promise<Book[]>;
    getBookById(id: number): Promise<Book>;
    createBook(book: CreateBook): Promise<Book>;
    updateBook(id: number, book: UpdateBook): Promise<Book>;
    deleteBook(id: number): Promise<void>;
    getBookPerformance(id: number): Promise<BookPerformance[]>;
}

export interface IImportPort {
    uploadFile(file: File): Promise<PreviewData>;
    processFile(fileName: string, mapping: ColumnMapping): Promise<ImportJob>;
    getHistory(): Promise<ImportJob[]>;
}

export interface IPlatformPort {
    getPlatforms(search?: string): Promise<Platform[]>;
    getAdminPlatforms(search?: string): Promise<Platform[]>;
    requestPlatform(platformRequest: PlatformRequest): Promise<void>;
    approvePlatform(id: number): Promise<void>;
}

export interface ISalePort {
    getSales(filters?: SalesFilter): Promise<Sale[]>;
    getSummary(filters?: { startDate?: string; endDate?: string }): Promise<SalesSummary>;
    createSale(sale: CreateSale): Promise<Sale>;
}

export interface IDashboardPort {
    getDashboardData(): Promise<DashboardData>;
    getDashboardSummary(): Promise<DashboardSummary>;
    getYoYComparison(): Promise<YoYComparison>;
    getSeasonalPerformance(): Promise<SeasonalPerformance[]>;
}

export interface IUserPort {
    getUsers(): Promise<User[]>;
    promoteUser(id: number): Promise<void>;
    demoteUser(id: number): Promise<void>;
    getProfile(): Promise<User>;
    updateProfile(firstName: string, lastName: string): Promise<void>;
    changePassword(oldPassword: string, newPassword: string): Promise<void>;
    /** For an SSO-only user with no password yet (Step 7.3). */
    setPassword(newPassword: string): Promise<void>;
}

export interface IDependencies {
    auth: IAuthPort;
    books: IBookPort;
    imports: IImportPort;
    platforms: IPlatformPort;
    sales: ISalePort;
    dashboard: IDashboardPort;
    users: IUserPort;
}
