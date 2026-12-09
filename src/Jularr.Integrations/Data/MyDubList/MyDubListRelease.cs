namespace Jularr.Integrations.Data.MyDubList
{
    // One state of MyDubList's German dub list (Joelis57/MyDubList, data CC BY 4.0): the AniList entries it names as dubbed.
    internal sealed class MyDubListRelease(string? listETag, string? mappingETag, IReadOnlyList<int> aniListIds)
    {
        // For the next conditional download of each file.
        public string? ListETag { get; } = listETag;
        public string? MappingETag { get; } = mappingETag;
        public IReadOnlyList<int> AniListIds { get; } = aniListIds;
    }
}
