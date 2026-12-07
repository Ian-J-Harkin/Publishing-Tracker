using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PublishingTracker.Application.Books.Commands;
using PublishingTracker.Application.Books.Queries;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Infrastructure.Persistence;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 tenancy foundation (Epic 1.1, Story C): end-to-end proof that two independently-
/// registered accounts (each its own tenant) cannot see or alter each other's data through the
/// real HTTP API. Covers both the original single-endpoint case and a systematic sweep across
/// every read endpoint that returns Book/Edition/PlatformEditionMetadata/ImportJob/Sale data, plus
/// cross-tenant writes (update, delete, adding an edition to another tenant's book) - a read-only
/// sweep alone would miss the worst leaks. See docs/R-Phase-1-Tenancy-Foundation.md.
/// </summary>
public sealed class TenancyIsolationTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public TenancyIsolationTests(TestWebAppFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, string Email)> RegisterAndLoginAsync()
    {
        var client = _factory.CreateClient();
        var email = $"tenancy-{Guid.NewGuid():N}@example.test";

        var register = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Password = "Password123!",
            FirstName = "Tenant",
            LastName = "Owner"
        });
        register.EnsureSuccessStatusCode();

        var auth = await register.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return (client, email);
    }

    private static async Task<int> CreateBookAsync(HttpClient client, string title, bool withEdition = false)
    {
        var dto = new CreateBookDto
        {
            Title = title,
            Author = "Isolation Test",
            ISBN = withEdition ? $"ISBN-{Guid.NewGuid():N}"[..20] : null,
            PublicationDate = withEdition ? DateTime.UtcNow : null,
            BasePrice = withEdition ? 9.99m : null
        };
        var response = await client.PostAsJsonAsync("/api/books", dto);
        response.EnsureSuccessStatusCode();
        var books = await client.GetFromJsonAsync<List<BookResponseDto>>("/api/books");
        return books!.Single(b => b.Title == title).Id;
    }

    /// <summary>
    /// Platforms are a shared catalog, not tenant-scoped (see ADR 0004's open question on this) -
    /// seeded directly, bypassing the create/approve HTTP flow, since that's not what's under test.
    /// </summary>
    private async Task<int> SeedApprovedPlatformAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PublishingTrackerDbContext>();
        var platform = Platform.Create($"Isolation Test Platform {Guid.NewGuid():N}", "https://example.test", 0.30m);
        platform.Approve();
        db.Platforms.Add(platform);
        await db.SaveChangesAsync();
        return platform.Id;
    }

    private static async Task<int> CreateSaleAsync(HttpClient client, int bookId, int platformId)
    {
        var response = await client.PostAsJsonAsync("/api/sales", new CreateSaleDto
        {
            BookId = bookId,
            PlatformId = platformId,
            SaleDate = DateTime.UtcNow,
            Quantity = 1,
            UnitPrice = 9.99m,
            Royalty = 3.00m,
            Currency = "USD"
        });
        response.EnsureSuccessStatusCode();
        var sale = await response.Content.ReadFromJsonAsync<SaleDto>();
        return sale!.Id;
    }

    private static async Task<int> CreateCompletedImportJobAsync(HttpClient client, string bookTitle)
    {
        var fileName = $"{Guid.NewGuid():N}.csv";
        var csvContent = $"Book Title,Platform,Sale Date,Quantity,Unit Price,Currency,Order ID\n" +
                          $"{bookTitle},Import Platform,2024-01-01,1,10.00,USD,{Guid.NewGuid():N}";

        using var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csvContent));
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
        content.Add(fileContent, "file", fileName);

        var uploadResponse = await client.PostAsync("/api/import/upload", content);
        uploadResponse.EnsureSuccessStatusCode();

        var mapping = new ColumnMappingDto
        {
            BookTitle = "Book Title",
            Platform = "Platform",
            SaleDate = "Sale Date",
            Quantity = "Quantity",
            UnitPrice = "Unit Price",
            Currency = "Currency",
            OrderId = "Order ID"
        };

        var processResponse = await client.PostAsJsonAsync("/api/import/process", new { FileName = fileName, Mapping = mapping });
        Assert.Equal(HttpStatusCode.Accepted, processResponse.StatusCode);
        var queuedJob = (await processResponse.Content.ReadFromJsonAsync<ImportJobDto>())!;

        var maxWait = TimeSpan.FromSeconds(10);
        var started = DateTime.UtcNow;
        ImportJobDto? result = queuedJob;
        while (DateTime.UtcNow - started < maxWait)
        {
            await Task.Delay(200);
            var statusResponse = await client.GetAsync($"/api/import/status/{queuedJob.Id}");
            statusResponse.EnsureSuccessStatusCode();
            result = await statusResponse.Content.ReadFromJsonAsync<ImportJobDto>();
            if (result?.Status == "Completed" || result?.Status == "Failed")
                break;
        }

        Assert.Equal("Completed", result!.Status);
        return queuedJob.Id;
    }

    [Fact]
    public async Task TwoFreshRegistrations_GetSeparateTenants_AndCannotSeeEachOthersBooks()
    {
        var (clientA, _) = await RegisterAndLoginAsync();
        var (clientB, _) = await RegisterAndLoginAsync();

        var bookAId = await CreateBookAsync(clientA, $"Tenant A Book {Guid.NewGuid():N}");
        var bookBId = await CreateBookAsync(clientB, $"Tenant B Book {Guid.NewGuid():N}");

        // Each tenant's list only ever contains its own book.
        var booksSeenByA = await clientA.GetFromJsonAsync<List<BookResponseDto>>("/api/books");
        var booksSeenByB = await clientB.GetFromJsonAsync<List<BookResponseDto>>("/api/books");
        Assert.DoesNotContain(booksSeenByA!, b => b.Id == bookBId);
        Assert.DoesNotContain(booksSeenByB!, b => b.Id == bookAId);
        Assert.Contains(booksSeenByA!, b => b.Id == bookAId);
        Assert.Contains(booksSeenByB!, b => b.Id == bookBId);

        // Direct-by-id access across tenants is blocked by the global query filter
        // (surfaces as "not found", not "forbidden" - the filter hides the row entirely).
        var crossAccessAtoB = await clientA.GetAsync($"/api/books/{bookBId}");
        var crossAccessBtoA = await clientB.GetAsync($"/api/books/{bookAId}");
        Assert.Equal(HttpStatusCode.NotFound, crossAccessAtoB.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, crossAccessBtoA.StatusCode);

        // Each tenant can still read its own book by id.
        var ownAccessA = await clientA.GetAsync($"/api/books/{bookAId}");
        var ownAccessB = await clientB.GetAsync($"/api/books/{bookBId}");
        Assert.Equal(HttpStatusCode.OK, ownAccessA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ownAccessB.StatusCode);
    }

    [Fact]
    public async Task CrossTenantReads_AcrossEveryExistingReadEndpoint_HideTheOtherTenantsData()
    {
        var (clientA, _) = await RegisterAndLoginAsync();
        var (clientB, _) = await RegisterAndLoginAsync();

        // B's data: one book with an edition (for details/performance), one zero-edition book
        // (for missing-metadata), a sale against the first, and a completed import job.
        var bookTitleB = $"Tenant B Book {Guid.NewGuid():N}";
        var bookBId = await CreateBookAsync(clientB, bookTitleB, withEdition: true);
        var missingMetadataTitleB = $"Tenant B Missing Metadata {Guid.NewGuid():N}";
        await CreateBookAsync(clientB, missingMetadataTitleB, withEdition: false);

        var platformId = await SeedApprovedPlatformAsync();
        var saleBId = await CreateSaleAsync(clientB, bookBId, platformId);
        var importJobBId = await CreateCompletedImportJobAsync(clientB, $"Tenant B Import Book {Guid.NewGuid():N}");

        // A has its own book, so dashboard/aggregate counts have something to wrongly include B in.
        await CreateBookAsync(clientA, $"Tenant A Book {Guid.NewGuid():N}", withEdition: true);

        // --- GetTitleDetailsQuery ---
        var detailsResponse = await clientA.GetAsync($"/api/books/{bookBId}/details");
        Assert.Equal(HttpStatusCode.NotFound, detailsResponse.StatusCode);

        // --- GetBookPerformanceQuery ---
        var performanceResponse = await clientA.GetAsync($"/api/books/{bookBId}/performance");
        Assert.Equal(HttpStatusCode.NotFound, performanceResponse.StatusCode);

        // --- FindTitlesMissingMetadataQuery ---
        var missingMetadataResponse = await clientA.GetFromJsonAsync<MissingMetadataPageDto>("/api/books/missing-metadata?pageSize=50");
        Assert.DoesNotContain(missingMetadataResponse!.Items, i => i.Title == missingMetadataTitleB);

        // --- GetSalesQuery (filtered by B's bookId - must come back empty, not someone else's rows) ---
        var salesResponse = await clientA.GetFromJsonAsync<List<SaleDto>>($"/api/sales?bookId={bookBId}");
        Assert.Empty(salesResponse!);
        Assert.DoesNotContain(salesResponse!, s => s.Id == saleBId);

        // --- GetImportJobStatusQuery ---
        var importStatusResponse = await clientA.GetAsync($"/api/import/status/{importJobBId}");
        Assert.Equal(HttpStatusCode.NotFound, importStatusResponse.StatusCode);

        // --- GetImportJobHistoryQuery ---
        var importHistoryResponse = await clientA.GetFromJsonAsync<List<ImportJobDto>>("/api/import/history");
        Assert.DoesNotContain(importHistoryResponse!, j => j.Id == importJobBId);

        // --- Dashboard aggregates (GetDashboardDataQuery / GetDashboardSummaryQuery) ---
        // A has exactly one book of its own; if B's book leaked in, this would be >= 2.
        var dashboardAll = await clientA.GetFromJsonAsync<DashboardDataDto>("/api/dashboard/all");
        Assert.Equal(1, dashboardAll!.Summary.TotalBooksPublished);

        var dashboardSummary = await clientA.GetFromJsonAsync<DashboardSummaryDto>("/api/dashboard/summary");
        Assert.Equal(1, dashboardSummary!.TotalBooksPublished);
    }

    [Fact]
    public async Task CrossTenantWrites_UpdateDeleteAndAddEdition_AreBlockedAndLeaveTheOwningTenantUntouched()
    {
        var (clientA, _) = await RegisterAndLoginAsync();
        var (clientB, _) = await RegisterAndLoginAsync();

        // B's book starts with zero editions, so an attacker "update" that would add one is
        // clearly observable if it ever got through.
        var bookTitleB = $"Tenant B Write Target {Guid.NewGuid():N}";
        var bookBId = await CreateBookAsync(clientB, bookTitleB, withEdition: false);

        // --- Cross-tenant update, including one that would add an edition if it succeeded ---
        var updateResponse = await clientA.PutAsJsonAsync($"/api/books/{bookBId}", new UpdateBookDto
        {
            Title = "Hijacked Title",
            Author = "Hijacked Author",
            ISBN = $"ISBN-{Guid.NewGuid():N}"[..20],
            PublicationDate = DateTime.UtcNow,
            BasePrice = 1.00m
        });
        Assert.Equal(HttpStatusCode.NotFound, updateResponse.StatusCode);

        // --- Cross-tenant sale creation against B's book ---
        var platformId = await SeedApprovedPlatformAsync();
        var hijackSaleResponse = await clientA.PostAsJsonAsync("/api/sales", new CreateSaleDto
        {
            BookId = bookBId,
            PlatformId = platformId,
            SaleDate = DateTime.UtcNow,
            Quantity = 1,
            UnitPrice = 9.99m,
            Royalty = 3.00m,
            Currency = "USD"
        });
        Assert.True(
            hijackSaleResponse.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest,
            $"Expected the cross-tenant sale to be rejected, got {hijackSaleResponse.StatusCode}");

        // --- Cross-tenant delete ---
        var deleteResponse = await clientA.DeleteAsync($"/api/books/{bookBId}");
        Assert.Equal(HttpStatusCode.NotFound, deleteResponse.StatusCode);

        // --- From B's own perspective: untouched by every attempted write above ---
        var ownView = await clientB.GetFromJsonAsync<BookResponseDto>($"/api/books/{bookBId}");
        Assert.Equal(bookTitleB, ownView!.Title);

        var ownDetails = await clientB.GetFromJsonAsync<TitleDetailsDto>($"/api/books/{bookBId}/details");
        Assert.Empty(ownDetails!.Editions); // no edition was smuggled in by the cross-tenant update

        var ownSales = await clientB.GetFromJsonAsync<List<SaleDto>>($"/api/sales?bookId={bookBId}");
        Assert.Empty(ownSales!); // no sale was smuggled in by the cross-tenant create
    }
}
