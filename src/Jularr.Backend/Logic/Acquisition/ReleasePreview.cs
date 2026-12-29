using System.Globalization;
using Jularr.Backend.Data.Enums.Acquisition;
using Jularr.Backend.Data.Logic.Acquisition;

namespace Jularr.Backend.Logic.Acquisition
{
    // The preview (JULARR_PREVIEW) asks no source: each one answers a manual search with a few made-up releases of the title after a moment, so the window and its filters can be tried. They are known to no grab.
    internal static class ReleasePreview
    {
        private const long Gigabyte = 1_000_000_000;

        // How fast the made-up download client loads when the copy has no downloads of its own.
        public const long BytesPerSecond = 16_000_000;

        // A name that no server can ever have.
        private static readonly Uri Address = new("https://preview.invalid/release.nzb");

        // What a name says after the title, its size for one episode or a quarter of a film, and its age in hours.
        private static readonly (string Words, double Size, int Hours)[] Videos =
        [
            ("German.DL.1080p.WEB.H264-NORD", 1.9, 5), ("German.DL.1080p.WEB.x265-KIEL", 0.9, 9), ("German.DL.2160p.WEB.H265-HANSE", 5.8, 30), ("German.1080p.WEB.H264-DEICH", 2.3, 52),
            ("1080p.WEBRip.x264-WATT", 1.6, 4), ("German.720p.HDTV.x264-FORDE", 0.4, 3), ("German.DL.1080p.BluRay.x264-DUENE", 4.6, 2200), ("2160p.WEB.H265-MOLE", 6.2, 28),
            ("German.DL.720p.WEB.H264-KUTTER", 0.8, 70), ("German.Subbed.1080p.WEB.H264-BOJE", 1.7, 190), ("PROPER.German.DL.1080p.WEB.H264-ANKER", 2.0, 2)
        ];

        private static readonly (string Words, double Size, int Hours)[] Others = [("German.EPUB-NORD", 0.004, 40), ("EPUB-KIEL", 0.003, 900), ("German.Retail.EPUB-HANSE", 0.006, 3000), ("PDF-WATT", 0.03, 5000), ("German.CBZ-DEICH", 0.2, 700)];

        public static async Task<WantedSearchResult> AnswerAsync(WantedTargetData target, UnitScope? scope, AcquisitionConnectionData source, DateTimeOffset now, CancellationToken ct)
        {
            var kind = AcquisitionSelectionLogic.GetKind(target.MediaTypeId, target.MediaSubtypeId, target.IsAudiobook);
            await Task.Delay(TimeSpan.FromMilliseconds(700 + source.Id * 977 % 4200), ct);
            var isVideo = kind is AcquisitionKind.Movie or AcquisitionKind.Tv or AcquisitionKind.Anime;
            var place = scope switch
            {
                { ParentNumber: { } season, UnitNumber: { } episode } => string.Create(CultureInfo.InvariantCulture, $".S{season:00}E{episode:00}"),
                { ParentNumber: { } season } => string.Create(CultureInfo.InvariantCulture, $".S{season:00}"),
                { UnitNumber: { } volume } => string.Create(CultureInfo.InvariantCulture, $".Vol.{volume:00}"),
                _ => kind == AcquisitionKind.Movie && target.ReleaseYear is { } year ? string.Create(CultureInfo.InvariantCulture, $".{year}") : isVideo ? ".S01" : ""
            };
            var title = string.Join('.', target.CanonicalTitle.Split([' ', ':', ',', '\'', '!', '?', '&'], StringSplitOptions.RemoveEmptyEntries)) + place + ".";
            var times = !isVideo ? 1 : scope is { UnitNumber: null } or null ? 8 : 1;
            var offers = (isVideo ? Videos : Others).Where((_, index) => (index + source.Id) % 3 != 0)
                .Select((release, index) => new ReleaseOffer(title + release.Words, source.Id, source.Name, source.Priority, "preview-" + source.Id.ToString(CultureInfo.InvariantCulture) + "-" + index.ToString(CultureInfo.InvariantCulture), Address, null,
                    (long)(release.Size * times * Gigabyte * (1 + source.Id % 5 / 50.0)), now.AddHours(-release.Hours - source.Id % 7), ["preview"])
                    { Transport = index % 4 == 3 ? DownloadTransport.Torrent : DownloadTransport.Usenet })
                .ToDictionary(offer => offer.Identity, StringComparer.Ordinal);
            return new WantedSearchResult(AcquisitionSelectionLogic.Select(AcquisitionSelectionLogic.ReadProfile(target), target, kind, scope, offers.Values, null, automatic: false), offers, false, "preview", null);
        }
    }
}
