using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using PublishingTracker.Application.Common.Dtos;
using Xunit;
using PublishingTracker.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace PublishingTracker.Api.Tests
{
    public class ImportIntegrationTests : IClassFixture<TestWebAppFactory>
    {
        private readonly TestWebAppFactory _factory;

        public ImportIntegrationTests(TestWebAppFactory factory)
        {
            _factory = factory;
        }

        private async Task<HttpClient> RegisterAndLoginAsync()
        {
            var client = _factory.CreateClient();
            var email = $"import-tenancy-{Guid.NewGuid():N}@example.test";

            var register = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
            {
                Email = email,
                Password = "Password123!",
                FirstName = "Import",
                LastName = "Owner"
            });
            register.EnsureSuccessStatusCode();

            var auth = await register.Content.ReadFromJsonAsync<AuthResponse>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
            return client;
        }

        private static async Task<ImportJobDto> UploadAndProcessAsync(HttpClient client, string bookTitle, string csvFileName)
        {
            var csvContent = $"Book Title,Platform,Sale Date,Quantity,Unit Price,Currency,Order ID\n" +
                              $"{bookTitle},Shared Platform,2024-01-01,1,10.00,USD,{Guid.NewGuid():N}";

            using var content = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csvContent));
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
            content.Add(fileContent, "file", csvFileName);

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

            var processResponse = await client.PostAsJsonAsync("/api/import/process", new { FileName = csvFileName, Mapping = mapping });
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
            return result;
        }

        [Fact]
        public async Task ImportCsvCommand_TwoTenantsImportingTheSameBookTitle_EachGetsItsOwnTenantStampedBook()
        {
            // R-Phase 1, Epic 1.1 Story E: ImportCsvCommand pre-fetches/matches books by TenantId,
            // not UserId, and stamps TenantId on any book it creates - proven here against the
            // real HTTP + background-worker pipeline, with two tenants importing a colliding title
            // so a bug that merged them into one book would be caught, not just hidden by luck.
            var clientA = await RegisterAndLoginAsync();
            var clientB = await RegisterAndLoginAsync();
            const string sharedTitle = "Shared Title Book";

            await UploadAndProcessAsync(clientA, sharedTitle, $"{Guid.NewGuid():N}_a.csv");
            await UploadAndProcessAsync(clientB, sharedTitle, $"{Guid.NewGuid():N}_b.csv");

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PublishingTrackerDbContext>();

            var booksWithSharedTitle = await db.Books.Where(b => b.Title == sharedTitle).ToListAsync();
            Assert.Equal(2, booksWithSharedTitle.Count);

            var tenantIds = booksWithSharedTitle.Select(b => b.TenantId).Distinct().ToList();
            Assert.Equal(2, tenantIds.Count); // two separate tenants, not merged into one book
            Assert.DoesNotContain(0, tenantIds); // neither book was left unstamped
        }

        [Fact]
        public async Task Upload_ValidCsv_ReturnsPreview()
        {
            var client = await _factory.GetAuthenticatedClientAsync();

            var csvContent = "Book Title,Platform,Sale Date,Quantity,Unit Price,Currency,Order ID\n" +
                             "Test Book,Test Platform,2024-01-01,1,10.00,USD,ORD-PREVIEW";

            using var content = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csvContent));
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
            content.Add(fileContent, "file", "preview_test.csv");

            var uploadResponse = await client.PostAsync("/api/import/upload", content);
            uploadResponse.EnsureSuccessStatusCode();

            var previewData = await uploadResponse.Content.ReadFromJsonAsync<PreviewDataDto>();
            Assert.NotNull(previewData);
            Assert.Equal("preview_test.csv", previewData.FileName);
            Assert.Contains("Book Title", previewData.Headers);
        }

        [Fact]
        public async Task ImportFlow_UploadAndProcess_CreatesRecords()
        {
            var client = await _factory.GetAuthenticatedClientAsync();

            // 1. UPLOAD
            var csvContent = "Book Title,Platform,Sale Date,Quantity,Unit Price,Currency,Order ID\n" +
                             "Test Book,Test Platform,2024-01-01,1,10.00,USD,ORD-001\n" +
                             "Another Book,New Platform,2024-01-02,2,5.50,EUR,ORD-002";

            using var content = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csvContent));
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
            content.Add(fileContent, "file", "test_import.csv");

            var uploadResponse = await client.PostAsync("/api/import/upload", content);
            uploadResponse.EnsureSuccessStatusCode();

            var previewData = await uploadResponse.Content.ReadFromJsonAsync<PreviewDataDto>();
            Assert.NotNull(previewData);
            Assert.Equal("test_import.csv", previewData.FileName);
            Assert.Contains("Book Title", previewData.Headers);

            // 2. PROCESS — now returns 202 Accepted and processes in background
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

            var processRequest = new
            {
                FileName = "test_import.csv",
                Mapping = mapping
            };

            var processResponse = await client.PostAsJsonAsync("/api/import/process", processRequest);
            Assert.Equal(HttpStatusCode.Accepted, processResponse.StatusCode);

            var queuedJob = await processResponse.Content.ReadFromJsonAsync<ImportJobDto>();
            Assert.NotNull(queuedJob);
            Assert.Equal("Queued", queuedJob.Status);

            // 3. POLL for completion — background service should process quickly in tests
            ImportJobDto? importResult = null;
            var maxWait = TimeSpan.FromSeconds(10);
            var started = DateTime.UtcNow;

            while (DateTime.UtcNow - started < maxWait)
            {
                await Task.Delay(200);
                var statusResponse = await client.GetAsync($"/api/import/status/{queuedJob.Id}");
                statusResponse.EnsureSuccessStatusCode();
                importResult = await statusResponse.Content.ReadFromJsonAsync<ImportJobDto>();
                if (importResult?.Status == "Completed" || importResult?.Status == "Failed")
                    break;
            }

            Assert.NotNull(importResult);
            Assert.Equal("Completed", importResult.Status);
            Assert.Equal(2, importResult.RecordsProcessed);
            Assert.Equal(2, importResult.RecordsSuccessful);
            Assert.Equal(0, importResult.RecordsFailed);

            var historyResponse = await client.GetAsync("/api/import/history");
            historyResponse.EnsureSuccessStatusCode();

            var history = await historyResponse.Content.ReadFromJsonAsync<System.Collections.Generic.List<ImportJobDto>>();
            Assert.NotNull(history);
            Assert.Contains(history, item => item.Id == queuedJob.Id);

            // 4. VERIFY DB State
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PublishingTrackerDbContext>();
                
                var sales = await db.Sales.ToListAsync();
                Assert.True(sales.Count >= 2, $"Expected at least 2 sales, but found {sales.Count}");

                var book = await db.Books.FirstOrDefaultAsync(b => b.Title == "Test Book");
                Assert.NotNull(book);

                var platform = await db.Platforms.FirstOrDefaultAsync(p => p.Name == "New Platform");
                Assert.NotNull(platform);

                var eurSale = sales.FirstOrDefault(s => s.Currency == "EUR");
                Assert.NotNull(eurSale);
                Assert.Equal(11.00m, eurSale.Revenue); // 2 * 5.50
            }
        }

        [Theory]
        [InlineData("../../appsettings.json")]
        [InlineData("../secret.csv")]
        [InlineData("sub/file.csv")]
        [InlineData(@"..\appsettings.json")]
        public async Task Process_WithPathTraversalFileName_Returns400BadRequest(string maliciousFileName)
        {
            var client = await _factory.GetAuthenticatedClientAsync();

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

            var processResponse = await client.PostAsJsonAsync("/api/import/process", new
            {
                FileName = maliciousFileName,
                Mapping = mapping
            });

            Assert.Equal(HttpStatusCode.BadRequest, processResponse.StatusCode);
        }
    }
}
