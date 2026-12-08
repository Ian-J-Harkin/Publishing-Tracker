namespace PublishingTracker.Domain.Exceptions;

public class OverlappingStatementPeriodException : Exception
{
    public OverlappingStatementPeriodException(string message) : base(message)
    {
    }
}
