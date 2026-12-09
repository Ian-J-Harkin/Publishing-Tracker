using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using PublishingTracker.Application.Books.Commands;
using PublishingTracker.Application.Books.Queries;
using PublishingTracker.Application.Common.Dtos;
using Xunit;

namespace PublishingTracker.Api.Tests;

/// <summary>
/// R-Phase 1 Epic 1.2: attaching structured contributors (author, co-author, translator,
/// illustrator, narrator) to a work with roles, additive alongside the existing free-text
/// Book.Author field.
/// </summary>
public sealed class Phase1ContributorTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public Phase1ContributorTests(TestWebAppFactory factory) => _factory = factory;

    private async Task<HttpClient> RegisterAndLoginAsync()
    {
        var client = _factory.CreateClient();
        var email = $"contributor-{Guid.NewGuid():N}@example.test";

        var register = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Password = "Password123!",
            FirstName = "Contributor",
            LastName = "Owner"
        });
        register.EnsureSuccessStatusCode();

        var auth = await register.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }

    private static async Task<int> CreateBookAsync(HttpClient client, string title)
    {
        var response = await client.PostAsJsonAsync("/api/books", new CreateBookDto { Title = title, Author = "Free Text Author" });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<int>();
    }

    [Fact]
    public async Task AttachContributor_ThenGetTitleDetails_ReturnsContributorAlongsideFreeTextAuthor()
    {
        var client = await RegisterAndLoginAsync();
        var bookId = await CreateBookAsync(client, "A Book With Contributors");

        var attachResponse = await client.PostAsJsonAsync($"/api/books/{bookId}/contributors",
            new { ContributorName = "Jane Translator", Role = "Translator" });
        Assert.Equal(HttpStatusCode.OK, attachResponse.StatusCode);
        var attached = await attachResponse.Content.ReadFromJsonAsync<ContributorAttachedDto>();
        Assert.Equal("Jane Translator", attached!.ContributorName);
        Assert.Equal("Translator", attached.Role);

        var details = await client.GetFromJsonAsync<TitleDetailsDto>($"/api/books/{bookId}/details");
        Assert.Equal("Free Text Author", details!.Author); // existing free-text field untouched
        var contributor = Assert.Single(details.Contributors);
        Assert.Equal("Jane Translator", contributor.Name);
        Assert.Equal("Translator", contributor.Role);
    }

    [Fact]
    public async Task AttachContributor_SameNameTwice_ReusesTheSameContributorInsteadOfDuplicating()
    {
        var client = await RegisterAndLoginAsync();
        var bookOneId = await CreateBookAsync(client, "First Book");
        var bookTwoId = await CreateBookAsync(client, "Second Book");

        var firstAttach = await client.PostAsJsonAsync($"/api/books/{bookOneId}/contributors",
            new { ContributorName = "Shared Narrator", Role = "Narrator" });
        var secondAttach = await client.PostAsJsonAsync($"/api/books/{bookTwoId}/contributors",
            new { ContributorName = "Shared Narrator", Role = "Narrator" });

        var first = await firstAttach.Content.ReadFromJsonAsync<ContributorAttachedDto>();
        var second = await secondAttach.Content.ReadFromJsonAsync<ContributorAttachedDto>();

        Assert.Equal(first!.ContributorId, second!.ContributorId); // same person, not re-created
    }

    [Fact]
    public async Task AttachContributor_SamePersonSameRoleTwiceOnSameBook_IsRejected()
    {
        var client = await RegisterAndLoginAsync();
        var bookId = await CreateBookAsync(client, "Duplicate Attach Book");

        var first = await client.PostAsJsonAsync($"/api/books/{bookId}/contributors",
            new { ContributorName = "Same Person", Role = "Illustrator" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var duplicate = await client.PostAsJsonAsync($"/api/books/{bookId}/contributors",
            new { ContributorName = "Same Person", Role = "Illustrator" });
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task AttachContributor_UnsupportedRole_ReturnsBadRequest()
    {
        var client = await RegisterAndLoginAsync();
        var bookId = await CreateBookAsync(client, "Bad Role Book");

        var response = await client.PostAsJsonAsync($"/api/books/{bookId}/contributors",
            new { ContributorName = "Someone", Role = "Ghostwriter" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("INVALID_ARGUMENT", text);
    }

    [Fact]
    public async Task AttachContributor_OnAnotherTenantsBook_ReturnsNotFound_AndDoesNotLeakOrCreateCrossTenantData()
    {
        var clientA = await RegisterAndLoginAsync();
        var clientB = await RegisterAndLoginAsync();
        var bookBId = await CreateBookAsync(clientB, "Tenant B's Book");

        var response = await clientA.PostAsJsonAsync($"/api/books/{bookBId}/contributors",
            new { ContributorName = "Cross Tenant Attempt", Role = "Author" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        // Tenant B's own view must show no contributor was attached by the attempt.
        var detailsAsB = await clientB.GetFromJsonAsync<TitleDetailsDto>($"/api/books/{bookBId}/details");
        Assert.Empty(detailsAsB!.Contributors);
    }
}
