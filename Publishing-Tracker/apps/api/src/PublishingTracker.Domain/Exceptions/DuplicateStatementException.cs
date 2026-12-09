namespace PublishingTracker.Domain.Exceptions;

public class DuplicateStatementException : Exception
{
    public DuplicateStatementException(string message) : base(message)
    {
    }
}
