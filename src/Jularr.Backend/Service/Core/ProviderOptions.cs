namespace Jularr.Backend.Service.Core
{
    // Metadata provider addresses; a mirror may replace them.
    public sealed class ProviderOptions
    {
        public Uri Tmdb { get; set; } = new("https://api.themoviedb.org/3/");
        public Uri Tvdb { get; set; } = new("https://api4.thetvdb.com/v4/");
        public Uri MusicBrainz { get; set; } = new("https://musicbrainz.org/ws/2/");
        public Uri AniList { get; set; } = new("https://graphql.anilist.co/");

        // Where a profile signs in to its own AniList account (the authorization page, its PIN page and the token exchange).
        public Uri AniListAccount { get; set; } = new("https://anilist.co/");
        public Uri OpenLibrary { get; set; } = new("https://openlibrary.org/");
        public Uri Hardcover { get; set; } = new("https://api.hardcover.app/v1/");
        public Uri AcoustId { get; set; } = new("https://api.acoustid.org/v2/");

        public Uri Fanart { get; set; } = new("https://webservice.fanart.tv/v3.2/");

        // The AniBridge mappings release (AniList to TheTVDB) of the current schema version.
        public Uri AnimeMappings { get; set; } = new("https://github.com/anibridge/anibridge-mappings/releases/download/v3/");

        // MyDubList's dub lists and mappings (which anime have a German dub).
        public Uri AnimeDubs { get; set; } = new("https://raw.githubusercontent.com/Joelis57/MyDubList/main/dubs/");

        // The libretro-database's No-Intro DATs, which name verified game dumps.
        public Uri Libretro { get; set; } = new("https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/no-intro/");

        // RapidOCR's model files; every one is checked against its pinned hash.
        public Uri OcrModels { get; set; } = new("https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/master/");

        // An image host (such as image.tmdb.org) a mirror serves in its place, for the covers Jularr keeps.
        public Dictionary<string, Uri> Images { get; set; } = [];

        // Keys travel along, so plain HTTP only stays on this machine.
        internal ProviderOptions Validated()
        {
            Uri[] addresses = [Tmdb, Tvdb, MusicBrainz, AniList, AniListAccount, OpenLibrary, Hardcover, AcoustId, Fanart, AnimeMappings, AnimeDubs, OcrModels, Libretro, .. Images.Values];
            return addresses.All(address => address.IsAbsoluteUri && (address.Scheme == "https" || address.Scheme == "http" && address.IsLoopback)
                && address.AbsolutePath.EndsWith('/') && address.UserInfo.Length == 0 && address.Query.Length == 0)
                ? this
                : throw new InvalidOperationException("Provider addresses must be HTTPS addresses ending in a slash; plain HTTP only on loopback.");
        }
    }
}
