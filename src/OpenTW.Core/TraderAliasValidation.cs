namespace OpenTW.Core;

public enum TraderAliasValidationResult
{
    Valid = 0,
    GoodRankWord = 1,
    EvilOrReservedWord = 2,
    ExistingTraderName = 3,
    Empty = 4,
    StructuredIdentity = 5,
    Rejected = 6
}

public readonly record struct TraderAliasValidation(
    string Alias,
    string Core,
    TraderAliasValidationResult Result);
