using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using PublishingTracker.Application.Books.Commands;
using PublishingTracker.Application.Books.Queries;
using PublishingTracker.Application.Common.Dtos;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 tenancy foundation: end-to-end proof that two independently-registered accounts
/// (each its own tenant) cannot see each other's books through the real HTTP API, driven by
/// the EF global query filter rescoped from UserId to TenantId - see
/// docs/R-Phase-1-Tenancy-Foundation.md.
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

    private static async Task<int> CreateBookAsync(HttpClient client, string title)
    {
        var response = await client.PostAsJsonAsync("/api/books", new CreateBookDto { Title = title, Author = "Isolation Test" });
        response.EnsureSuccessStatusCode();
        var books = await client.GetFromJsonAsync<List<BookResponseDto>>("/api/books");
        return books!.Single(b => b.Title == title).Id;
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
}
