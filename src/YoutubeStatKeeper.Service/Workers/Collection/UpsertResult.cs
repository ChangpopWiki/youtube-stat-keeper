namespace YoutubeStatKeeper.Service.Workers.Collection;

public sealed record UpsertResult(int NewCount, int MetadataChangeCount);
