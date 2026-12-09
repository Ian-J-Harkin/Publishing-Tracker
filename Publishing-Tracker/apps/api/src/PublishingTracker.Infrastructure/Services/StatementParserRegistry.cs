using PublishingTracker.Application.Common.Interfaces;

namespace PublishingTracker.Infrastructure.Services;

public class StatementParserRegistry : IStatementParserRegistry
{
    private readonly Dictionary<(string Source, string FormatVersion), IStatementParser> _parsers;

    public StatementParserRegistry(IEnumerable<IStatementParser> parsers)
    {
        _parsers = parsers.ToDictionary(
            p => (p.Source.Trim().ToUpperInvariant(), p.FormatVersion.Trim().ToUpperInvariant()),
            p => p);
    }

    public IStatementParser? Resolve(string source, string formatVersion)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(formatVersion))
            return null;

        return _parsers.TryGetValue((source.Trim().ToUpperInvariant(), formatVersion.Trim().ToUpperInvariant()), out var parser)
            ? parser
            : null;
    }
}
