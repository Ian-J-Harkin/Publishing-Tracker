using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Infrastructure.Persistence;
using Xunit;

namespace PublishingTracker.Api.Tests
{
    // R-Phase 0 Epic 0.2: the original uploaded statement file is retained, unaltered, before
    // any parse attempt - so a failed or disputed import can still be re-inspected or replayed
    // from the exact bytes the publisher uploaded.
    public class Phase0RawFileRetentionTests : IClassFixture<TestWebAppFactory>
    {
        private readonly TestWebAppFactory _factory;

        public Phase0RawFileRetentionTests(TestWebAppFactory factory)
        {
            _factory = factory;
        }

        private async Task<HttpClient> RegisterAndLoginAsync()
        {
            var client = _factory.CreateClient();
            var email = $"raw-retention-{Guid.NewGuid():N}@example.test";

            var register = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
            {
                Email = email,
                Password = "Password123!",
                FirstName = "Raw",
                LastName = "Retention"
            });
            register.EnsureSuccessStatusCode();

            var auth = await register.Content.ReadFromJsonAsync<AuthResponse>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
            return client;
        }

        private static ColumnMappingDto DefaultMapping() => new()
        {
            BookTitle = "Book Title",
            Platform = "Platform",
            SaleDate = "Sale Date",
            Quantity = "Quantity",
            UnitPrice = "Unit Price",
            Currency = "Currency",
            OrderId = "Order ID"
        };

        private static byte[] ReadStoredBytes(string storageKey)
        {
            var baseDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "raw_statements"));
            var path = Path.Combine(baseDir, storageKey.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllBytes(path);
        }

        [Fact]
        public async Task Process_RetainsTheOriginalFile_BeforeTheBackgroundWorkerHasRunAtAll()
        {
            var client = await RegisterAndLoginAsync();
            var csvFileName = $"{Guid.NewGuid():N}.csv";
            var csvBytes = Encoding.UTF8.GetBytes(
                "Book Title,Platform,Sale Date,Quantity,Unit Price,Currency,Order ID\n" +
                $"Retention Test Book,Shared Platform,2024-01-01,1,10.00,USD,{Guid.NewGuid():N}");

            using var content = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(csvBytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
            content.Add(fileContent, "file", csvFileName);

            var uploadResponse = await client.PostAsync("/api/import/upload", content);
            uploadResponse.EnsureSuccessStatusCode();

            var processResponse = await client.PostAsJsonAsync("/api/import/process", new { FileName = csvFileName, Mapping = DefaultMapping() });
            Assert.Equal(HttpStatusCode.Accepted, processResponse.StatusCode);
            var queuedJob = (await processResponse.Content.ReadFromJsonAsync<ImportJobDto>())!;

            // /process only returns once CreateImportJobCommand has already retained the file -
            // enqueueing for background parsing happens after, so this must already exist here,
            // regardless of whether the background worker has run yet.
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PublishingTrackerDbContext>();
            var raw = await db.RawStatementFiles.SingleAsync(f => f.ImportJobId == queuedJob.Id);

            Assert.Equal(csvFileName, raw.FileName);
            Assert.Equal(csvBytes.Length, raw.SizeBytes);

            var expectedHash = Convert.ToHexStringLower(SHA256.HashData(csvBytes));
            Assert.Equal(expectedHash, raw.ContentHash);

            var storedBytes = ReadStoredBytes(raw.StorageKey);
            Assert.Equal(csvBytes, storedBytes);
        }

        [Fact]
        public async Task Process_RetainsTheOriginalFile_EvenWhenSomeRowsFailToParse()
        {
            var client = await RegisterAndLoginAsync();
            var csvFileName = $"{Guid.NewGuid():N}.csv";
            // Second row has an empty Book Title, which ImportCsvCommand rejects per-row
            // (job.IncrementFailed) rather than crediting it as a successful sale.
            var csvBytes = Encoding.UTF8.GetBytes(
                "Book Title,Platform,Sale Date,Quantity,Unit Price,Currency,Order ID\n" +
                $"Good Row Book,Shared Platform,2024-01-01,1,10.00,USD,{Guid.NewGuid():N}\n" +
                $",Shared Platform,2024-01-02,1,10.00,USD,{Guid.NewGuid():N}");

            using var content = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(csvBytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
            content.Add(fileContent, "file", csvFileName);

            var uploadResponse = await client.PostAsync("/api/import/upload", content);
            uploadResponse.EnsureSuccessStatusCode();

            var processResponse = await client.PostAsJsonAsync("/api/import/process", new { FileName = csvFileName, Mapping = DefaultMapping() });
            Assert.Equal(HttpStatusCode.Accepted, processResponse.StatusCode);
            var queuedJob = (await processResponse.Content.ReadFromJsonAsync<ImportJobDto>())!;

            ImportJobDto? result = queuedJob;
            var started = DateTime.UtcNow;
            while (DateTime.UtcNow - started < TimeSpan.FromSeconds(10))
            {
                await Task.Delay(200);
                var statusResponse = await client.GetAsync($"/api/import/status/{queuedJob.Id}");
                statusResponse.EnsureSuccessStatusCode();
                result = await statusResponse.Content.ReadFromJsonAsync<ImportJobDto>();
                if (result?.Status is "Completed" or "Failed")
                    break;
            }

            Assert.Equal("Completed", result!.Status);
            Assert.Equal(1, result.RecordsFailed); // the bad row really did fail to parse

            // The retained copy must survive regardless - it was written before the worker
            // ever opened the file to parse it.
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PublishingTrackerDbContext>();
            var raw = await db.RawStatementFiles.SingleAsync(f => f.ImportJobId == queuedJob.Id);

            var expectedHash = Convert.ToHexStringLower(SHA256.HashData(csvBytes));
            Assert.Equal(expectedHash, raw.ContentHash);
            Assert.Equal(csvBytes, ReadStoredBytes(raw.StorageKey));
        }

        [Fact]
        public async Task TwoTenants_UploadingFilesWithTheSameName_RetainSeparateRowsUnderSeparateTenants()
        {
            var clientA = await RegisterAndLoginAsync();
            var clientB = await RegisterAndLoginAsync();
            var sharedFileName = $"{Guid.NewGuid():N}.csv";

            async Task<ImportJobDto> UploadAndProcess(HttpClient client, string bookTitle)
            {
                var csvBytes = Encoding.UTF8.GetBytes(
                    "Book Title,Platform,Sale Date,Quantity,Unit Price,Currency,Order ID\n" +
                    $"{bookTitle},Shared Platform,2024-01-01,1,10.00,USD,{Guid.NewGuid():N}");

                using var content = new MultipartFormDataContent();
                var fileContent = new ByteArrayContent(csvBytes);
                fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
                content.Add(fileContent, "file", sharedFileName);

                var uploadResponse = await client.PostAsync("/api/import/upload", content);
                uploadResponse.EnsureSuccessStatusCode();

                var processResponse = await client.PostAsJsonAsync("/api/import/process", new { FileName = sharedFileName, Mapping = DefaultMapping() });
                Assert.Equal(HttpStatusCode.Accepted, processResponse.StatusCode);
                return (await processResponse.Content.ReadFromJsonAsync<ImportJobDto>())!;
            }

            var jobA = await UploadAndProcess(clientA, "Tenant A Book");
            var jobB = await UploadAndProcess(clientB, "Tenant B Book");

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PublishingTrackerDbContext>();
            var rawA = await db.RawStatementFiles.SingleAsync(f => f.ImportJobId == jobA.Id);
            var rawB = await db.RawStatementFiles.SingleAsync(f => f.ImportJobId == jobB.Id);

            Assert.NotEqual(rawA.TenantId, rawB.TenantId);
            Assert.NotEqual(0, rawA.TenantId);
            Assert.NotEqual(0, rawB.TenantId);
            Assert.NotEqual(rawA.StorageKey, rawB.StorageKey); // same original file name, distinct storage keys
        }
    }
}
