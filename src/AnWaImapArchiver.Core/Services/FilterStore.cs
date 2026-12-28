using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Services;

/// <summary>Keeps the filters of the mail list in <c>filters.json</c>, apart from the rules but with the same blocks.</summary>
public sealed class FilterStore(ILogger<FilterStore> logger, IUserDataLocation location) : RuleStore(logger, location, FilterFileName, holdsFilters: true)
{
    public const string FilterFileName = "filters.json";
}
