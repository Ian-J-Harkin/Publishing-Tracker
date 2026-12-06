using PublishingTracker.Domain;
using PublishingTracker.Domain.Exceptions;
using System;

namespace PublishingTracker.Domain.Entities
{
    public class ImportJob : IEntity
    {
        public int Id { get; private set; }
        public int UserId { get; private set; }
        public int TenantId { get; private set; }
        public Tenant? Tenant { get; private set; }
        public string FileName { get; private set; } = string.Empty;
        public string Status { get; private set; } = string.Empty;
        public DateTime StartedAt { get; private set; }
        public DateTime? CompletedAt { get; private set; }
        public int RecordsProcessed { get; private set; }
        public int RecordsSuccessful { get; private set; }
        public int RecordsFailed { get; private set; }
        public string? ErrorLog { get; private set; }

        public User User { get; private set; } = null!;

        public static ImportJob Create(int userId, string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("File name cannot be empty.", nameof(fileName));

            return new ImportJob
            {
                UserId = userId,
                FileName = fileName,
                Status = "Queued",
                StartedAt = DateTime.UtcNow,
                RecordsProcessed = 0,
                RecordsSuccessful = 0,
                RecordsFailed = 0,
                ErrorLog = string.Empty
            };
        }

        public void MarkProcessing()
        {
            Status = "Processing";
        }

        public void MarkCompleted()
        {
            Status = "Completed";
            CompletedAt = DateTime.UtcNow;
        }

        public void MarkCancelled()
        {
            Status = "Cancelled";
        }

        public void MarkFailed(string errorMessage)
        {
            Status = "Failed";
            AppendError(errorMessage);
            CompletedAt = DateTime.UtcNow;
        }

        /// <summary>Assigns this import job to a tenant (R-Phase 1). Set once, right after creation.</summary>
        public void AssignTenant(Tenant tenant)
        {
            if (Tenant is not null || TenantId != 0)
                throw new InvalidDomainStateException("ImportJob is already assigned to a tenant.");
            Tenant = tenant ?? throw new ArgumentNullException(nameof(tenant));
        }

        /// <summary>Assigns this import job to an already-persisted tenant, by id.</summary>
        public void AssignTenant(int tenantId)
        {
            if (Tenant is not null || TenantId != 0)
                throw new InvalidDomainStateException("ImportJob is already assigned to a tenant.");
            TenantId = tenantId;
        }

        public void IncrementProcessed() => RecordsProcessed++;
        public void IncrementSuccessful() => RecordsSuccessful++;
        public void IncrementFailed(string message)
        {
            RecordsFailed++;
            AppendError(message);
        }

        private void AppendError(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;

            ErrorLog = string.IsNullOrEmpty(ErrorLog) ? message : $"{ErrorLog}\n{message}";
        }

        private ImportJob() { }
    }
}
